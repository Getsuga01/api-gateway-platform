using System.Diagnostics;
using System.Text.Json;
using ApiGateway.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace ApiGateway.Middleware;

/// <summary>
/// Rate limiting middleware using sliding window algorithm with Redis.
/// Limits requests per client_id + endpoint combination.
/// </summary>
public sealed class RateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RateLimitingMiddleware> _logger;
    private readonly IConnectionMultiplexer _redis;
    private readonly RateLimitingOptions _options;

    public RateLimitingMiddleware(
        RequestDelegate next,
        ILogger<RateLimitingMiddleware> logger,
        IConnectionMultiplexer redis,
        IConfiguration configuration)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _redis = redis ?? throw new ArgumentNullException(nameof(redis));
        _options = configuration.GetSection("RateLimiting").Get<RateLimitingOptions>() 
            ?? new RateLimitingOptions();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Skip rate limiting for health endpoints
        if (IsHealthEndpoint(context.Request.Path))
        {
            await _next(context);
            return;
        }

        // Get client_id from authenticated principal
        var clientId = context.User.FindFirst("client_id")?.Value;
        if (string.IsNullOrEmpty(clientId))
        {
            // No client_id - let authorization middleware handle it (will return 401)
            await _next(context);
            return;
        }

        var endpoint = context.Request.Path.Value?.ToLowerInvariant() ?? "/";
        var key = $"ratelimit:{clientId}:{endpoint}";
        var windowStart = DateTimeOffset.UtcNow.AddSeconds(-_options.WindowSeconds).ToUnixTimeSeconds();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var db = _redis.GetDatabase();
        var redisKey = new RedisKey(key);

        try
        {
            // Use sorted set for sliding window - score = timestamp, member = unique request ID
            var requestId = $"{now}:{Guid.NewGuid():N}";
            
            // Remove expired entries outside the window
            await db.SortedSetRemoveRangeByScoreAsync(redisKey, 0, windowStart);

            // Count current requests in window
            var currentCount = await db.SortedSetLengthAsync(redisKey);

            if (currentCount >= _options.DefaultLimit)
            {
                // Rate limit exceeded
                _logger.LogWarning("Rate limit exceeded for client {ClientId} on endpoint {Endpoint}", clientId, endpoint);
                
                // Get oldest entry to calculate retry-after
                var oldestEntry = await db.SortedSetRangeByRankAsync(redisKey, 0, 0, Order.Ascending);
                var retryAfter = _options.WindowSeconds;
                
                if (oldestEntry.Length > 0)
                {
                    var oldestTimestamp = long.Parse(oldestEntry[0]!.ToString().Split(':')[0]);
                    retryAfter = Math.Max(1, (int)(oldestTimestamp + _options.WindowSeconds - now));
                }

                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers["Retry-After"] = retryAfter.ToString();
                context.Response.Headers["X-RateLimit-Limit"] = _options.DefaultLimit.ToString();
                context.Response.Headers["X-RateLimit-Remaining"] = "0";
                context.Response.Headers["X-RateLimit-Reset"] = DateTimeOffset.UtcNow.AddSeconds(retryAfter).ToUnixTimeSeconds().ToString();
                
                var errorResponse = new
                {
                    error = "Too Many Requests",
                    message = $"Rate limit exceeded. Try again in {retryAfter} seconds.",
                    retryAfter
                };
                
                await context.Response.WriteAsJsonAsync(errorResponse);
                return;
            }

            // Add current request to sorted set
            await db.SortedSetAddAsync(redisKey, requestId, now);
            
            // Set expiry on the key to clean up automatically
            await db.KeyExpireAsync(redisKey, TimeSpan.FromSeconds(_options.WindowSeconds + 10));

            // Add rate limit headers to successful responses
            var remaining = _options.DefaultLimit - currentCount - 1;
            context.Response.Headers["X-RateLimit-Limit"] = _options.DefaultLimit.ToString();
            context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, remaining).ToString();
            context.Response.Headers["X-RateLimit-Reset"] = DateTimeOffset.UtcNow.AddSeconds(_options.WindowSeconds).ToUnixTimeSeconds().ToString();

            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in rate limiting middleware for client {ClientId}", clientId);
            // Fail open - don't block requests if Redis is unavailable
            await _next(context);
        }
    }

    private static bool IsHealthEndpoint(PathString path)
    {
        var pathValue = path.Value?.ToLowerInvariant() ?? "";
        return pathValue.StartsWith("/health") || pathValue == "/" || pathValue.StartsWith("/swagger");
    }
}

/// <summary>
/// Configuration options for rate limiting.
/// </summary>
public sealed class RateLimitingOptions
{
    /// <summary>
    /// Maximum number of requests allowed per window. Default: 100
    /// </summary>
    public int DefaultLimit { get; set; } = 100;

    /// <summary>
    /// Time window in seconds. Default: 60
    /// </summary>
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// Extension method for registering rate limiting middleware.
/// </summary>
public static class RateLimitingMiddlewareExtensions
{
    public static IApplicationBuilder UseRateLimiting(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<RateLimitingMiddleware>();
    }
}
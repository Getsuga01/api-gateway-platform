using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ApiGateway.Health;

/// <summary>
/// Configuration options for the GatewayHealthCheck.
/// </summary>
public class GatewayHealthCheckOptions
{
    /// <summary>
    /// The downstream service base address to check.
    /// </summary>
    public string DownstreamBaseAddress { get; set; } = "http://localhost:5001/";

    /// <summary>
    /// Timeout for downstream health check in seconds.
    /// </summary>
    public int DownstreamTimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// Health check for the API Gateway that verifies Redis connectivity and downstream service availability.
/// </summary>
public class GatewayHealthCheck : IHealthCheck
{
    private readonly IConnectionMultiplexer _redis;
    private readonly HttpClient _httpClient;
    private readonly GatewayHealthCheckOptions _options;
    private readonly ILogger<GatewayHealthCheck> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="GatewayHealthCheck"/> class.
    /// </summary>
    /// <param name="redis">The Redis connection multiplexer.</param>
    /// <param name="httpClient">The HTTP client for downstream checks.</param>
    /// <param name="options">The health check options.</param>
    /// <param name="logger">The logger.</param>
    public GatewayHealthCheck(
        IConnectionMultiplexer redis,
        HttpClient httpClient,
        IOptions<GatewayHealthCheckOptions> options,
        ILogger<GatewayHealthCheck> logger)
    {
        _redis = redis;
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Checks the health of Redis and downstream services.
    /// </summary>
    /// <param name="context">The health check context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A health check result.</returns>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();

        // Check Redis connectivity
        var redisResult = await CheckRedisAsync(cancellationToken);
        if (redisResult.Status == HealthStatus.Unhealthy)
        {
            errors.Add($"Redis: {redisResult.Description}");
        }

        // Check downstream service (optional - only if configured)
        if (!string.IsNullOrWhiteSpace(_options.DownstreamBaseAddress))
        {
            var downstreamResult = await CheckDownstreamAsync(cancellationToken);
            if (downstreamResult.Status == HealthStatus.Unhealthy)
            {
                errors.Add($"Downstream: {downstreamResult.Description}");
            }
        }

        if (errors.Count > 0)
        {
            _logger.LogWarning("Gateway health check failed: {Errors}", string.Join("; ", errors));
            return HealthCheckResult.Unhealthy(string.Join("; ", errors));
        }

        _logger.LogDebug("Gateway health check passed");
        return HealthCheckResult.Healthy("Gateway and dependencies are healthy");
    }

    private async Task<HealthCheckResult> CheckRedisAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!_redis.IsConnected)
            {
                return HealthCheckResult.Unhealthy("Redis connection is not established");
            }

            var db = _redis.GetDatabase();
            var pingResult = await db.PingAsync(CommandFlags.None);
            
            return HealthCheckResult.Healthy($"Redis ping: {pingResult.TotalMilliseconds:F2}ms");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis health check failed");
            return HealthCheckResult.Unhealthy($"Redis check failed: {ex.Message}");
        }
    }

    private async Task<HealthCheckResult> CheckDownstreamAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(_options.DownstreamTimeoutSeconds));

            var baseAddress = _options.DownstreamBaseAddress.TrimEnd('/');
            var healthUrl = new Uri($"{baseAddress}/health");
            var request = new HttpRequestMessage(HttpMethod.Get, healthUrl);
            var response = await _httpClient.SendAsync(request, cts.Token);

            if (response.IsSuccessStatusCode)
            {
                return HealthCheckResult.Healthy($"Downstream responded: {(int)response.StatusCode}");
            }

            return HealthCheckResult.Degraded($"Downstream returned: {(int)response.StatusCode}");
        }
        catch (OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Downstream health check timed out");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Downstream health check failed");
            return HealthCheckResult.Unhealthy($"Downstream check failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Extension methods for registering the GatewayHealthCheck.
/// </summary>
public static class GatewayHealthCheckExtensions
{
    /// <summary>
    /// Adds the GatewayHealthCheck to the health checks builder.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The health check name.</param>
    /// <param name="tags">The tags for the health check.</param>
    /// <returns>The health checks builder for chaining.</returns>
    public static IHealthChecksBuilder AddGatewayHealthCheck(
        this IHealthChecksBuilder builder,
        string name = "gateway",
        params string[] tags)
    {
        return builder.AddCheck<GatewayHealthCheck>(name, tags: tags);
    }
}
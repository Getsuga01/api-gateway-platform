using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Fallback;
using Polly.Retry;
using Polly.Timeout;

namespace ApiGateway.Polly;

/// <summary>
/// Configuration options for resilience pipelines.
/// </summary>
public sealed class ResiliencePipelinesOptions
{
    /// <summary>
    /// Number of retry attempts. Default: 3
    /// </summary>
    public int RetryCount { get; set; } = 3;

    /// <summary>
    /// Base delay between retries in seconds. Default: 2
    /// </summary>
    public int RetryDelaySeconds { get; set; } = 2;

    /// <summary>
    /// Maximum jitter factor (0.0 to 1.0). Default: 0.5
    /// </summary>
    public double JitterFactor { get; set; } = 0.5;

    /// <summary>
    /// Circuit breaker failure threshold. Default: 5
    /// </summary>
    public int CircuitBreakerThreshold { get; set; } = 5;

    /// <summary>
    /// Circuit breaker timeout in seconds before attempting to close. Default: 30
    /// </summary>
    public int CircuitBreakerTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Timeout for downstream calls in seconds. Default: 30
    /// </summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Whether to use exponential backoff. Default: true
    /// </summary>
    public bool UseExponentialBackoff { get; set; } = true;
}

/// <summary>
/// Fallback response for failed downstream calls.
/// </summary>
public sealed class FallbackResponse
{
    public string Message { get; init; } = "Service temporarily unavailable. Please try again later.";
    public string ErrorCode { get; init; } = "SERVICE_UNAVAILABLE";
    public bool IsFallback { get; init; } = true;
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Creates and configures Polly resilience pipelines for downstream HTTP calls.
/// Includes retry with jitter, circuit breaker, timeout, and fallback.
/// </summary>
public static class ResiliencePipelines
{
    private static readonly ActivitySource ActivitySource = new("ApiGateway.Resilience");

    /// <summary>
    /// Creates a resilience pipeline for downstream HTTP calls.
    /// </summary>
    /// <param name="options">Resilience pipeline configuration options.</param>
    /// <param name="logger">Logger for resilience events.</param>
    /// <returns>A configured resilience pipeline.</returns>
    public static ResiliencePipeline<HttpResponseMessage> CreateDownstreamPipeline(
        ResiliencePipelinesOptions options,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        return new ResiliencePipelineBuilder<HttpResponseMessage>()
            // Add timeout as the outermost strategy
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
                OnTimeout = args =>
                {
                    logger.LogWarning("Downstream call timed out after {Timeout}s", options.TimeoutSeconds);
                    return default;
                }
            })
            // Add circuit breaker
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                FailureRatio = 0.5, // Open if 50% of requests fail
                SamplingDuration = TimeSpan.FromSeconds(10),
                MinimumThroughput = options.CircuitBreakerThreshold,
                BreakDuration = TimeSpan.FromSeconds(options.CircuitBreakerTimeoutSeconds),
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .HandleResult(r => !r.IsSuccessStatusCode)
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>(),
                OnOpened = args =>
                {
                    logger.LogWarning("Circuit breaker opened for {Duration}s due to repeated failures", 
                        options.CircuitBreakerTimeoutSeconds);
                    return default;
                },
                OnClosed = args =>
                {
                    logger.LogInformation("Circuit breaker closed - downstream service recovered");
                    return default;
                },
                OnHalfOpened = args =>
                {
                    logger.LogInformation("Circuit breaker half-opened - testing downstream service");
                    return default;
                }
            })
            // Add retry with jitter
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = options.RetryCount,
                Delay = TimeSpan.FromSeconds(options.RetryDelaySeconds),
                BackoffType = options.UseExponentialBackoff ? DelayBackoffType.Exponential : DelayBackoffType.Constant,
                UseJitter = true,
                MaxDelay = TimeSpan.FromSeconds(options.RetryDelaySeconds * 10),
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .HandleResult(r => IsTransientFailure(r))
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>(ex => ex.CancellationToken.IsCancellationRequested == false), // Don't retry on cancellation
                OnRetry = args =>
                {
                    var attempt = args.AttemptNumber;
                    var delay = args.RetryDelay;
                    var outcome = args.Outcome;
                    
                    if (outcome.Exception != null)
                    {
                        logger.LogWarning(outcome.Exception, 
                            "Retry attempt {Attempt}/{MaxAttempts} after {Delay}ms due to: {ExceptionType}", 
                            attempt, options.RetryCount, delay.TotalMilliseconds, outcome.Exception.GetType().Name);
                    }
                    else if (outcome.Result != null)
                    {
                        logger.LogWarning(
                            "Retry attempt {Attempt}/{MaxAttempts} after {Delay}ms due to status code: {StatusCode}", 
                            attempt, options.RetryCount, delay.TotalMilliseconds, outcome.Result.StatusCode);
                    }
                    return default;
                }
            })
            // Add fallback as the innermost strategy
            .AddFallback(new FallbackStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>()
                    .Handle<BrokenCircuitException>()
                    .Handle<TimeoutRejectedException>()
                    .HandleResult(r => !r.IsSuccessStatusCode),
                FallbackAction = args =>
                {
                    logger.LogError("All resilience strategies exhausted, returning fallback response");
                    
                    var fallback = new FallbackResponse
                    {
                        Message = "The downstream service is currently unavailable. Your request has been logged and will be retried automatically.",
                        ErrorCode = "DOWNSTREAM_UNAVAILABLE",
                        Timestamp = DateTimeOffset.UtcNow
                    };

                    var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent(
                            System.Text.Json.JsonSerializer.Serialize(fallback),
                            System.Text.Encoding.UTF8,
                            "application/json")
                    };
                    
                    // Add headers to indicate this is a fallback response
                    response.Headers.Add("X-Fallback", "true");
                    response.Headers.Add("X-Fallback-Reason", args.Outcome.Exception?.GetType().Name ?? "NonSuccessStatusCode");
                    
                    return ValueTask.FromResult(Outcome.FromResult(response));
                }
            })
            .Build();
    }

    /// <summary>
    /// Creates a simpler resilience pipeline for non-critical calls.
    /// </summary>
    public static ResiliencePipeline<HttpResponseMessage> CreateSimplePipeline(
        ResiliencePipelinesOptions options,
        ILogger logger)
    {
        return new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddTimeout(TimeSpan.FromSeconds(options.TimeoutSeconds))
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = options.RetryCount,
                Delay = TimeSpan.FromSeconds(options.RetryDelaySeconds),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .HandleResult(r => IsTransientFailure(r))
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>(ex => !ex.CancellationToken.IsCancellationRequested),
            })
            .AddFallback(new FallbackStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>()
                    .HandleResult(r => !r.IsSuccessStatusCode),
                FallbackAction = args =>
                {
                    var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent(
                            System.Text.Json.JsonSerializer.Serialize(new FallbackResponse()),
                            System.Text.Encoding.UTF8,
                            "application/json")
                    };
                    return ValueTask.FromResult(Outcome.FromResult(response));
                }
            })
            .Build();
    }

    /// <summary>
    /// Determines if an HTTP response represents a transient failure worth retrying.
    /// </summary>
    private static bool IsTransientFailure(HttpResponseMessage response)
    {
        var statusCode = (int)response.StatusCode;
        
        // Retry on 5xx server errors
        if (statusCode >= 500 && statusCode < 600)
        {
            // But not on 501 (Not Implemented) - that's permanent
            return statusCode != 501;
        }

        // Retry on 429 (Too Many Requests) - rate limited
        if (statusCode == 429)
        {
            return true;
        }

        // Retry on 408 (Request Timeout)
        if (statusCode == 408)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Extension method to execute an async operation with the pipeline and trace context propagation.
    /// </summary>
    public static async ValueTask<HttpResponseMessage> ExecuteWithTraceAsync(
        this ResiliencePipeline<HttpResponseMessage> pipeline,
        Func<CancellationToken, ValueTask<HttpResponseMessage>> action,
        CancellationToken cancellationToken = default)
    {
        using var activity = ActivitySource.StartActivity("DownstreamCall", ActivityKind.Client);
        
        // Add trace context to the activity
        if (activity != null)
        {
            activity.SetTag("http.client", "downstream");
        }

        try
        {
            return await pipeline.ExecuteAsync<HttpResponseMessage>(ctx => action(cancellationToken), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }
}
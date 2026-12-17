using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiGateway.Polly;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;

namespace ApiGateway.Services;

/// <summary>
/// Typed HttpClient for downstream service calls with resilience pipeline and trace propagation.
/// </summary>
public sealed class DownstreamClient : IDownstreamClient
{
    private readonly HttpClient _httpClient;
    private readonly ResiliencePipeline<HttpResponseMessage> _pipeline;
    private readonly ILogger<DownstreamClient> _logger;
    private readonly DownstreamClientOptions _options;

    public DownstreamClient(
        HttpClient httpClient,
        ResiliencePipeline<HttpResponseMessage> pipeline,
        ILogger<DownstreamClient> logger,
        IOptions<DownstreamClientOptions> options)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? new DownstreamClientOptions();
    }

    /// <inheritdoc />
    public async Task<TResponse?> GetAsync<TResponse>(string requestUri, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<object>(HttpMethod.Get, requestUri, null, cancellationToken);
        return await HandleResponseAsync<TResponse>(response, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TResponse?> PostAsync<TRequest, TResponse>(string requestUri, TRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<TRequest>(HttpMethod.Post, requestUri, request, cancellationToken);
        return await HandleResponseAsync<TResponse>(response, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TResponse?> PutAsync<TRequest, TResponse>(string requestUri, TRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<TRequest>(HttpMethod.Put, requestUri, request, cancellationToken);
        return await HandleResponseAsync<TResponse>(response, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default)
    {
        return await SendAsync<object>(HttpMethod.Delete, requestUri, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        return await _pipeline.ExecuteAsync(async ct =>
        {
            // Propagate trace context
            PropagateTraceContext(request);
            
            _logger.LogDebug("Sending {Method} request to {Uri}", request.Method, request.RequestUri);
            return await _httpClient.SendAsync(request, ct);
        }, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync<TRequest>(
        HttpMethod method,
        string requestUri,
        TRequest? request,
        CancellationToken cancellationToken)
    {
        var httpRequest = new HttpRequestMessage(method, requestUri);

        if (request != null)
        {
            httpRequest.Content = JsonContent.Create(request, options: _options.JsonSerializerOptions);
        }

        // Add trace headers
        PropagateTraceContext(httpRequest);

        return await _pipeline.ExecuteAsync(async ct =>
        {
            _logger.LogDebug("Sending {Method} request to {Uri}", method, requestUri);
            return await _httpClient.SendAsync(httpRequest, ct);
        }, cancellationToken);
    }

    private static async Task<TResponse?> HandleResponseAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            if (typeof(TResponse) == typeof(HttpResponseMessage))
            {
                return (TResponse)(object)response;
            }

            if (response.Content.Headers.ContentLength == 0)
            {
                return default;
            }

            return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken);
        }

        // For non-success status codes, still try to read content for error details
        if (typeof(TResponse) == typeof(HttpResponseMessage))
        {
            return (TResponse)(object)response;
        }

        return default;
    }

    private void PropagateTraceContext(HttpRequestMessage request)
    {
        var activity = Activity.Current;
        if (activity != null)
        {
            // W3C TraceContext propagation
            var traceParent = activity.Id ?? activity.TraceId.ToString();
            if (!string.IsNullOrEmpty(traceParent))
            {
                request.Headers.TryAddWithoutValidation("traceparent", 
                    $"00-{activity.TraceId}-{activity.SpanId}-01");
            }

            // Also add as custom header for systems that don't support traceparent
            request.Headers.TryAddWithoutValidation("X-Trace-Id", activity.TraceId.ToString());
            request.Headers.TryAddWithoutValidation("X-Span-Id", activity.SpanId.ToString());
        }

        // Add correlation ID if available
        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
    }
}

/// <summary>
/// Interface for downstream HTTP client with resilience.
/// </summary>
public interface IDownstreamClient
{
    Task<TResponse?> GetAsync<TResponse>(string requestUri, CancellationToken cancellationToken = default);
    Task<TResponse?> PostAsync<TRequest, TResponse>(string requestUri, TRequest request, CancellationToken cancellationToken = default);
    Task<TResponse?> PutAsync<TRequest, TResponse>(string requestUri, TRequest request, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Configuration options for the downstream client.
/// </summary>
public sealed class DownstreamClientOptions
{
    /// <summary>
    /// Base address for downstream services.
    /// </summary>
    public string BaseAddress { get; set; } = "http://localhost:5001/";

    /// <summary>
    /// Default timeout for requests.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// JSON serializer options for request/response serialization.
    /// </summary>
    public System.Text.Json.JsonSerializerOptions JsonSerializerOptions { get; set; } = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}

/// <summary>
/// Extension methods for registering DownstreamClient.
/// </summary>
public static class DownstreamClientExtensions
{
    public static IHttpClientBuilder AddDownstreamClient(
        this IServiceCollection services,
        Action<DownstreamClientOptions>? configureOptions = null)
    {
        if (configureOptions != null)
        {
            services.Configure(configureOptions);
        }

        return services.AddHttpClient<IDownstreamClient, DownstreamClient>("downstream", (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<DownstreamClientOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseAddress);
            client.Timeout = options.Timeout;
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        });
    }
}
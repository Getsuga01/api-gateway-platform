using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace ApiGateway.Observability;

/// <summary>
/// Serilog enricher that adds TraceId, SpanId, and ClientId to log events.
/// This enricher is designed to work with DI and requires IHttpContextAccessor to be registered.
/// </summary>
public class RequestEnricher : ILogEventEnricher
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="RequestEnricher"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">The HTTP context accessor.</param>
    public RequestEnricher(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Enriches the log event with trace and client information.
    /// </summary>
    /// <param name="logEvent">The log event to enrich.</param>
    /// <param name="propertyFactory">The property factory.</param>
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var activity = Activity.Current;
        if (activity != null)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", activity.TraceId.ToString()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", activity.SpanId.ToString()));
        }

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext != null)
        {
            var clientId = httpContext.User?.FindFirst("client_id")?.Value 
                ?? httpContext.Request.Headers["X-Client-Id"].FirstOrDefault()
                ?? "anonymous";
            
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("ClientId", clientId));
        }
    }
}

/// <summary>
/// Extension methods for registering the RequestEnricher with Serilog.
/// </summary>
public static class RequestEnricherExtensions
{
    /// <summary>
    /// Adds the RequestEnricher to Serilog configuration using a factory.
    /// </summary>
    /// <param name="loggerConfiguration">The logger configuration.</param>
    /// <param name="httpContextAccessor">The HTTP context accessor.</param>
    /// <returns>The logger configuration for chaining.</returns>
    public static LoggerConfiguration WithRequestEnricher(
        this LoggerConfiguration loggerConfiguration,
        IHttpContextAccessor httpContextAccessor)
    {
        return loggerConfiguration.Enrich.With(new RequestEnricher(httpContextAccessor));
    }
}
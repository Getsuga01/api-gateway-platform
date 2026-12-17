using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ApiGateway.Observability;

/// <summary>
/// Configures OpenTelemetry for the API Gateway.
/// Sets up tracing, metrics, and exporters (Jaeger/OTLP).
/// </summary>
public static class TelemetryConfig
{
    /// <summary>
    /// The service name used for telemetry.
    /// </summary>
    public const string ServiceName = "api-gateway";

    /// <summary>
    /// The ActivitySource name used for custom instrumentation.
    /// </summary>
    public const string ActivitySourceName = "ApiGateway";

    /// <summary>
    /// Adds OpenTelemetry services to the DI container.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddApiGatewayTelemetry(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version?.ToString() ?? "1.0.0";

        // Detect test environment by checking entry assembly (test runner assembly)
        // This runs at registration time, before test configuration is applied
        var entryAssembly = Assembly.GetEntryAssembly();
        var isTestEnvironment = entryAssembly?.GetName().Name?.Contains("Test", StringComparison.OrdinalIgnoreCase) == true
            || entryAssembly?.GetName().Name?.Contains("Tests", StringComparison.OrdinalIgnoreCase) == true
            || entryAssembly?.GetName().Name?.Contains("xunit", StringComparison.OrdinalIgnoreCase) == true;

        // Also check configuration for explicit Jaeger enablement
        var jaegerEnabled = configuration.GetValue<bool>("Jaeger:Enabled");
        var jaegerHost = configuration["Jaeger:AgentHost"];
        var environment = configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";

        // Register the core OpenTelemetry services
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(ServiceName, serviceVersion: version)
                .AddAttributes(new[]
                {
                    new KeyValuePair<string, object>("deployment.environment", environment)
                }))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.RecordException = true;
                    options.Filter = httpContext => 
                        !httpContext.Request.Path.StartsWithSegments("/health") &&
                        !httpContext.Request.Path.StartsWithSegments("/swagger") &&
                        !httpContext.Request.Path.StartsWithSegments("/openapi");
                })
                .AddHttpClientInstrumentation(options =>
                {
                    options.RecordException = true;
                })
                .AddSource(ActivitySourceName));

        // Add Jaeger exporter only when explicitly enabled and not in test environment
        // This check runs at registration time, using the initial configuration
        // Test configuration overrides are applied later but Jaeger is already disabled
        if (jaegerEnabled && !isTestEnvironment && !string.IsNullOrWhiteSpace(jaegerHost))
        {
            services.AddOpenTelemetry()
                .WithTracing(tracing => tracing
                    .AddJaegerExporter(options =>
                    {
                        options.AgentHost = jaegerHost;
                        options.AgentPort = int.Parse(configuration["Jaeger:AgentPort"] ?? "6831");
                    }));
        }

        // Also support OTLP exporter for flexibility
        var otlpEndpoint = configuration["Otlp:Endpoint"];
        if (!string.IsNullOrEmpty(otlpEndpoint) && !isTestEnvironment)
        {
            var protocol = configuration["Otlp:Protocol"] ?? "grpc";
            services.AddOpenTelemetry()
                .WithTracing(tracing => tracing
                    .AddOtlpExporter(otlpOptions =>
                    {
                        otlpOptions.Endpoint = new Uri(otlpEndpoint);
                        otlpOptions.Protocol = protocol.Equals("http", StringComparison.OrdinalIgnoreCase) 
                            ? OpenTelemetry.Exporter.OtlpExportProtocol.HttpProtobuf 
                            : OpenTelemetry.Exporter.OtlpExportProtocol.Grpc;
                    }));
        }

        services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation());

        return services;
    }
}
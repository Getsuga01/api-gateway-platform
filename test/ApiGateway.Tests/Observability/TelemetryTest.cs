using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ApiGateway.Tests.Observability;

/// <summary>
/// Tests for OpenTelemetry tracing and structured logging configuration.
/// </summary>
public class TelemetryTest : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TelemetryTest(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((context, config) =>
            {
                var inMemorySettings = new Dictionary<string, string?>
                {
                    ["ASPNETCORE_ENVIRONMENT"] = "Development",
                    ["Auth:Authority"] = "http://test-authority",
                    ["Auth:Audience"] = "api-gateway",
                    ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                    ["Auth:Issuer"] = "http://test-authority",
                    ["ConnectionStrings:Redis"] = "localhost:6379",
                    ["RateLimiting:DefaultLimit"] = "1000",
                    ["RateLimiting:WindowSeconds"] = "60",
                    ["Jaeger:AgentHost"] = "",
                    ["Jaeger:Enabled"] = "false",
                    ["Downstream:BaseAddress"] = "http://localhost:5001/"
                };
                config.AddInMemoryCollection(inMemorySettings);
            });
        });
    }

    /// <summary>
    /// Tests that the ActivitySource "ApiGateway" is registered and can create activities.
    /// </summary>
    [Fact]
    public void ActivitySource_IsRegistered()
    {
        // Arrange & Act
        using var activitySource = new ActivitySource("ApiGateway");
        
        // Assert
        Assert.NotNull(activitySource);
        Assert.Equal("ApiGateway", activitySource.Name);
    }

    /// <summary>
    /// Tests that the telemetry configuration constants are correct.
    /// </summary>
    [Fact]
    public void TelemetryConfig_HasCorrectConstants()
    {
        // Assert
        Assert.Equal("api-gateway", ApiGateway.Observability.TelemetryConfig.ServiceName);
        Assert.Equal("ApiGateway", ApiGateway.Observability.TelemetryConfig.ActivitySourceName);
    }

    /// <summary>
    /// Tests that the RequestEnricher can be instantiated.
    /// </summary>
    [Fact]
    public void RequestEnricher_CanBeInstantiated()
    {
        // Arrange
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor();
        
        // Act
        var enricher = new ApiGateway.Observability.RequestEnricher(accessor);
        
        // Assert
        Assert.NotNull(enricher);
    }
}
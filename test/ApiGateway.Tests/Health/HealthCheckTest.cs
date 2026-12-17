using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace ApiGateway.Tests.Health;

/// <summary>
/// Tests for health check endpoints (/health, /health/live, /health/ready).
/// </summary>
public class HealthCheckTest : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthCheckTest(WebApplicationFactory<Program> factory)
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
                    ["ConnectionStrings:Redis"] = "localhost:6379,abortConnect=false",
                    ["RateLimiting:DefaultLimit"] = "1000",
                    ["RateLimiting:WindowSeconds"] = "60",
                    ["Downstream:BaseAddress"] = "http://localhost:5001/",
                    ["GatewayHealthCheck:DownstreamBaseAddress"] = "",  // Empty to skip downstream check
                    ["GatewayHealthCheck:DownstreamTimeoutSeconds"] = "5",
                    ["Jaeger:AgentHost"] = "",
                    ["Jaeger:Enabled"] = "false"
                };
                config.AddInMemoryCollection(inMemorySettings);
            });

            builder.ConfigureServices(services =>
            {
                // Remove the Redis health check registration to avoid connection issues in tests
                var redisDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck) && 
                    d.ImplementationType?.Name == "RedisHealthCheck");
                if (redisDescriptor != null)
                {
                    services.Remove(redisDescriptor);
                }

                // Register a mock IConnectionMultiplexer that returns healthy for GatewayHealthCheck
                // Using Moq to avoid implementing all interface members
                var mockMux = new Mock<IConnectionMultiplexer>();
                mockMux.Setup(m => m.IsConnected).Returns(true);
                
                var mockDb = new Mock<IDatabase>();
                mockDb.Setup(d => d.PingAsync(It.IsAny<CommandFlags>())).ReturnsAsync(TimeSpan.FromMilliseconds(1));
                mockDb.Setup(d => d.Ping(It.IsAny<CommandFlags>())).Returns(TimeSpan.FromMilliseconds(1));
                
                mockMux.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(mockDb.Object);
                
                services.AddSingleton(mockMux.Object);
            });
        });
    }

    /// <summary>
    /// Tests that /health returns 200 OK with basic health status.
    /// </summary>
    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        // Arrange
        var client = _factory.CreateClient();

        // Act
        var response = await client.GetAsync("/health");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        
        var content = await response.Content.ReadAsStringAsync();
        var health = JsonSerializer.Deserialize<JsonElement>(content);
        
        Assert.Equal("Healthy", health.GetProperty("status").GetString());
        Assert.True(health.TryGetProperty("timestamp", out _));
    }

    /// <summary>
    /// Tests that /health/live returns 200 OK for liveness probe.
    /// </summary>
    [Fact]
    public async Task Health_Live_ReturnsHealthy()
    {
        // Arrange
        var client = _factory.CreateClient();

        // Act
        var response = await client.GetAsync("/health/live");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        
        var content = await response.Content.ReadAsStringAsync();
        var health = JsonSerializer.Deserialize<JsonElement>(content);
        
        Assert.Equal("Healthy", health.GetProperty("status").GetString());
    }

    /// <summary>
    /// Tests that health endpoints are accessible without authentication.
    /// </summary>
    [Fact]
    public async Task HealthEndpoints_AreAnonymous()
    {
        // Arrange
        var client = _factory.CreateClient();

        // Act & Assert - All health endpoints should be accessible without auth
        var healthResponse = await client.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, healthResponse.StatusCode);

        var liveResponse = await client.GetAsync("/health/live");
        Assert.Equal(System.Net.HttpStatusCode.OK, liveResponse.StatusCode);
    }

    /// <summary>
    /// Tests that GatewayHealthCheckOptions has correct defaults.
    /// </summary>
    [Fact]
    public void GatewayHealthCheckOptions_HasCorrectDefaults()
    {
        // Arrange
        var options = new ApiGateway.Health.GatewayHealthCheckOptions();
        
        // Assert
        Assert.Equal("http://localhost:5001/", options.DownstreamBaseAddress);
        Assert.Equal(5, options.DownstreamTimeoutSeconds);
    }
}
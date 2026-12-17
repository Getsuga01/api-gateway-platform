using System.Net;
using System.Net.Http.Headers;
using ApiGateway.Middleware;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;

namespace ApiGateway.Tests.Middleware;

public class RateLimitingMiddlewareTest : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _db;

    public RateLimitingMiddlewareTest(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((context, config) =>
            {
                var inMemorySettings = new Dictionary<string, string?>
                {
                    ["Auth:Authority"] = "http://test-authority",
                    ["Auth:Audience"] = "api-gateway",
                    ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                    ["Auth:Issuer"] = "http://test-authority",
                    ["ConnectionStrings:Redis"] = "localhost:6379",
                    ["RateLimiting:DefaultLimit"] = "5",
                    ["RateLimiting:WindowSeconds"] = "60"
                };
                config.AddInMemoryCollection(inMemorySettings);
            });
            builder.ConfigureServices(services =>
            {
                // Remove existing Redis registration and add test one
                var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IConnectionMultiplexer));
                if (descriptor != null) services.Remove(descriptor);
                
                services.AddSingleton<IConnectionMultiplexer>(sp =>
                {
                    var config = ConfigurationOptions.Parse("localhost:6379", true);
                    config.AbortOnConnectFail = false;
                    return ConnectionMultiplexer.Connect(config);
                });
            });
        });

        var config = ConfigurationOptions.Parse("localhost:6379", true);
        config.AbortOnConnectFail = false;
        _redis = ConnectionMultiplexer.Connect(config);
        _db = _redis.GetDatabase();
    }

    public async Task InitializeAsync()
    {
        // Clear Redis before each test
        var endpoints = _redis.GetEndPoints();
        foreach (var endpoint in endpoints)
        {
            var server = _redis.GetServer(endpoint);
            await server.FlushDatabaseAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await _redis.CloseAsync();
        await _redis.DisposeAsync();
    }

    [Fact]
    public async Task RateLimit_isPerClient()
    {
        // Arrange - Client A makes requests up to limit
        var clientA = CreateAuthenticatedClient("client-a", "valid-api-key-123");
        var clientB = CreateAuthenticatedClient("client-b", "another-valid-key-456");

        // Act - Client A makes 5 requests (at limit)
        for (int i = 0; i < 5; i++)
        {
            var response = await clientA.GetAsync("/api/v1/products");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // Client A's 6th request should be rate limited (429)
        var rateLimitedResponse = await clientA.GetAsync("/api/v1/products");
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimitedResponse.StatusCode);
        Assert.True(rateLimitedResponse.Headers.TryGetValues("Retry-After", out var retryAfterValues));
        Assert.True(int.TryParse(retryAfterValues.First(), out var retryAfter));
        Assert.True(retryAfter > 0);

        // Client B should still be allowed (different client, independent limit)
        var clientBResponse = await clientB.GetAsync("/api/v1/products");
        Assert.Equal(HttpStatusCode.OK, clientBResponse.StatusCode);
    }

    [Fact]
    public async Task RateLimit_includesRetryAfterHeader()
    {
        // Arrange
        var client = CreateAuthenticatedClient("client-retry-test", "valid-api-key-123");

        // Act - Exhaust the limit
        for (int i = 0; i < 5; i++)
        {
            await client.GetAsync("/api/v1/products");
        }
        var response = await client.GetAsync("/api/v1/products");

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task RateLimit_resetsAfterWindow()
    {
        // Arrange
        var client = CreateAuthenticatedClient("client-window-test", "valid-api-key-123");

        // Act - Exhaust the limit
        for (int i = 0; i < 5; i++)
        {
            await client.GetAsync("/api/v1/products");
        }
        var rateLimitedResponse = await client.GetAsync("/api/v1/products");
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimitedResponse.StatusCode);

        // Wait for window to reset (in test we can manipulate Redis directly)
        var key = "ratelimit:client-window-test:/api/v1/products";
        await _db.KeyDeleteAsync(key);

        // Should be allowed again
        var responseAfterReset = await client.GetAsync("/api/v1/products");
        Assert.Equal(HttpStatusCode.OK, responseAfterReset.StatusCode);
    }

    [Fact]
    public async Task RateLimit_isPerEndpoint()
    {
        // Arrange
        var client = CreateAuthenticatedClient("client-endpoint-test", "valid-api-key-123");

        // Act - Exhaust limit on /api/v1/products
        for (int i = 0; i < 5; i++)
        {
            await client.GetAsync("/api/v1/products");
        }
        var productsRateLimited = await client.GetAsync("/api/v1/products");
        Assert.Equal(HttpStatusCode.TooManyRequests, productsRateLimited.StatusCode);

        // But /health should still be accessible (different endpoint)
        var healthResponse = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedRequests_areNotRateLimited()
    {
        // Arrange
        var client = _factory.CreateClient();
        // No authentication header

        // Act - Make many unauthenticated requests
        for (int i = 0; i < 10; i++)
        {
            var response = await client.GetAsync("/api/v1/products");
            // Should get 401 Unauthorized, not 429
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    private HttpClient CreateAuthenticatedClient(string clientId, string apiKey)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }
}
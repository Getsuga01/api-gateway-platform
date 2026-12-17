using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace ApiGateway.Tests.Contract.Fixtures;

/// <summary>
/// Test fixture for OpenAPI contract tests.
/// Provides a configured WebApplicationFactory for testing the OpenAPI document.
/// </summary>
public sealed class ContractTestFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly Dictionary<string, string?> _testSettings = new()
    {
        ["Auth:Authority"] = "http://test-authority",
        ["Auth:Audience"] = "api-gateway",
        ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
        ["Auth:Issuer"] = "http://test-authority",
        ["ConnectionStrings:Redis"] = "localhost:6379",
        ["RateLimiting:DefaultLimit"] = "1000", // High limit for testing
        ["RateLimiting:WindowSeconds"] = "60"
    };

    /// <summary>
    /// Gets an HttpClient configured for testing the OpenAPI endpoints.
    /// </summary>
    public HttpClient CreateOpenApiClient()
    {
        return CreateClient();
    }

    /// <summary>
    /// Fetches the OpenAPI JSON document.
    /// </summary>
    public async Task<string> FetchOpenApiJsonAsync(CancellationToken cancellationToken = default)
    {
        var client = CreateOpenApiClient();
        var response = await client.GetAsync("/openapi.json", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    /// <summary>
    /// Fetches and parses the OpenAPI document using Microsoft.OpenApi.Readers.
    /// </summary>
    public async Task<Microsoft.OpenApi.Models.OpenApiDocument> FetchOpenApiDocumentAsync(CancellationToken cancellationToken = default)
    {
        var json = await FetchOpenApiJsonAsync(cancellationToken);
        var reader = new Microsoft.OpenApi.Readers.OpenApiStringReader();
        var document = reader.Read(json, out var diagnostic);
        
        if (diagnostic.Errors.Count > 0)
        {
            var errors = string.Join("; ", diagnostic.Errors.Select(e => e.Message));
            throw new InvalidOperationException($"OpenAPI document parsing failed: {errors}");
        }
        
        return document;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(_testSettings);
        });

        builder.ConfigureServices(services =>
        {
            // Override Redis for testing - use mock
            var redisDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IConnectionMultiplexer));
            if (redisDescriptor != null)
            {
                services.Remove(redisDescriptor);
            }
            
            // Add a fake Redis for testing that always succeeds (no rate limiting in tests)
            services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                var mock = new Mock<IConnectionMultiplexer>();
                var mockDb = new Mock<IDatabaseAsync>();
                
                // Mock SortedSetLengthAsync to return 0 (no rate limiting in tests)
                // New API: (RedisKey key, long min, long max, Exclude exclude = Exclude.None, CommandFlags flags = CommandFlags.None)
                mockDb.Setup(db => db.SortedSetLengthAsync(
                    It.IsAny<RedisKey>(), 
                    It.IsAny<long>(), 
                    It.IsAny<long>(), 
                    It.IsAny<Exclude>(), 
                    It.IsAny<CommandFlags>()))
                    .ReturnsAsync(0);
                
                // Mock SortedSetRemoveRangeByScoreAsync
                // New API: (RedisKey key, double min, double max, Exclude exclude = Exclude.None, CommandFlags flags = CommandFlags.None)
                mockDb.Setup(db => db.SortedSetRemoveRangeByScoreAsync(
                    It.IsAny<RedisKey>(), 
                    It.IsAny<double>(), 
                    It.IsAny<double>(), 
                    It.IsAny<Exclude>(), 
                    It.IsAny<CommandFlags>()))
                    .ReturnsAsync(0);
                
                // Mock SortedSetAddAsync
                // New API: (RedisKey key, RedisValue value, double score, When when = When.Always, CommandFlags flags = CommandFlags.None)
                mockDb.Setup(db => db.SortedSetAddAsync(
                    It.IsAny<RedisKey>(), 
                    It.IsAny<RedisValue>(), 
                    It.IsAny<double>(), 
                    It.IsAny<When>(), 
                    It.IsAny<CommandFlags>()))
                    .ReturnsAsync(true);
                
                // Mock KeyExpireAsync
                // New API: (RedisKey key, TimeSpan expiry, ExpireWhen expireWhen = ExpireWhen.Always, CommandFlags flags = CommandFlags.None)
                mockDb.Setup(db => db.KeyExpireAsync(
                    It.IsAny<RedisKey>(), 
                    It.IsAny<TimeSpan>(), 
                    It.IsAny<ExpireWhen>(), 
                    It.IsAny<CommandFlags>()))
                    .ReturnsAsync(true);
                
                // Mock SortedSetRangeByRankAsync
                // New API: (RedisKey key, long start, long stop, Order order = Order.Ascending, CommandFlags flags = CommandFlags.None)
                mockDb.Setup(db => db.SortedSetRangeByRankAsync(
                    It.IsAny<RedisKey>(), 
                    It.IsAny<long>(), 
                    It.IsAny<long>(), 
                    It.IsAny<Order>(), 
                    It.IsAny<CommandFlags>()))
                    .ReturnsAsync(Array.Empty<RedisValue>());
                
                mock.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(mockDb.As<IDatabase>().Object);
                mock.Setup(m => m.GetEndPoints(It.IsAny<bool>())).Returns(Array.Empty<EndPoint>());
                
                return mock.Object;
            });
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
    }
}
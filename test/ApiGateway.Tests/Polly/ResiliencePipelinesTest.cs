using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ApiGateway.Polly;
using ApiGateway.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using Polly;
using Polly.CircuitBreaker;
using Xunit;

namespace ApiGateway.Tests.Polly;

public class ResiliencePipelinesTest : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly ILogger _testLogger = NullLogger.Instance;

    public ResiliencePipelinesTest(WebApplicationFactory<Program> factory)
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
                    ["Polly:RetryCount"] = "3",
                    ["Polly:RetryDelaySeconds"] = "1",
                    ["Polly:CircuitBreakerThreshold"] = "2",
                    ["Polly:CircuitBreakerTimeoutSeconds"] = "5"
                };
                config.AddInMemoryCollection(inMemorySettings);
            });
        });
    }

    [Fact]
    public async Task ResiliencePipeline_RetriesOnTransientFailure()
    {
        // Arrange
        var callCount = 0;
        var handler = new Mock<HttpMessageHandler>();
        
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() =>
            {
                callCount++;
                if (callCount < 3)
                {
                    // First two calls fail with transient error
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }
                // Third call succeeds
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"success\":true}")
                };
            });

        var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("http://test/")
        };

        var pipeline = ResiliencePipelines.CreateDownstreamPipeline(
            new ResiliencePipelinesOptions
            {
                RetryCount = 3,
                RetryDelaySeconds = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerTimeoutSeconds = 30
            },
            _testLogger);

        // Act
        var response = await pipeline.ExecuteAsync(async ct =>
        {
            return await httpClient.GetAsync("/api/test", ct);
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, callCount); // 2 retries + 1 success
    }

    [Fact]
    public async Task ResiliencePipeline_ReturnsFallbackAfterMaxRetries()
    {
        // Arrange
        var callCount = 0;
        var handler = new Mock<HttpMessageHandler>();
        
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() =>
            {
                callCount++;
                // All calls fail
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            });

        var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("http://test/")
        };

        var pipeline = ResiliencePipelines.CreateDownstreamPipeline(
            new ResiliencePipelinesOptions
            {
                RetryCount = 2,
                RetryDelaySeconds = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerTimeoutSeconds = 30
            },
            _testLogger);

        // Act
        var response = await pipeline.ExecuteAsync(async ct =>
        {
            return await httpClient.GetAsync("/api/test", ct);
        });

        // Assert - Should return fallback response after all retries exhausted
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // Fallback returns 200
        Assert.True(callCount >= 2); // At least the initial + retries
        
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("fallback", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CircuitBreaker_OpensAfterThresholdFailures()
    {
        // Arrange
        var callCount = 0;
        var handler = new Mock<HttpMessageHandler>();
        
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() =>
            {
                callCount++;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            });

        var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("http://test/")
        };

        var pipeline = ResiliencePipelines.CreateDownstreamPipeline(
            new ResiliencePipelinesOptions
            {
                RetryCount = 0, // No retries, fail fast to trigger circuit breaker
                RetryDelaySeconds = 1,
                CircuitBreakerThreshold = 2, // Open after 2 failures
                CircuitBreakerTimeoutSeconds = 5
            },
            _testLogger);

        // Act - Make calls that will trigger circuit breaker
        var response1 = await pipeline.ExecuteAsync(async ct => await httpClient.GetAsync("/api/test", ct));
        var response2 = await pipeline.ExecuteAsync(async ct => await httpClient.GetAsync("/api/test", ct));
        
        // Third call should be rejected by circuit breaker (fast fail)
        var response3 = await pipeline.ExecuteAsync(async ct => await httpClient.GetAsync("/api/test", ct));

        // Assert - Circuit breaker should be open, returning fallback immediately
        Assert.True(callCount <= 2); // Should not have made the 3rd actual HTTP call
        Assert.Equal(HttpStatusCode.OK, response3.StatusCode); // Fallback response
    }

    [Fact]
    public async Task ResiliencePipeline_PropagatesTraceId()
    {
        // Arrange
        var handler = new Mock<HttpMessageHandler>();
        string? capturedTraceId = null;
        
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Callback<HttpRequestMessage, CancellationToken>((req, ct) =>
            {
                if (req.Headers.TryGetValues("X-Trace-Id", out var values))
                {
                    capturedTraceId = values.FirstOrDefault();
                }
            })
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"success\":true}")
            });

        var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("http://test/")
        };

        var pipeline = ResiliencePipelines.CreateDownstreamPipeline(
            new ResiliencePipelinesOptions
            {
                RetryCount = 3,
                RetryDelaySeconds = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerTimeoutSeconds = 30
            },
            _testLogger);

        // Act - Execute with trace context
        using var activity = new System.Diagnostics.Activity("test").Start();
        var traceId = activity.TraceId.ToString();
        
        await pipeline.ExecuteAsync(async ct =>
        {
            return await httpClient.GetAsync("/api/test", ct);
        });

        // Assert
        Assert.NotNull(capturedTraceId);
        Assert.Equal(traceId, capturedTraceId);
    }

    [Fact]
    public async Task ResiliencePipeline_HandlesTimeout()
    {
        // Arrange
        var handler = new Mock<HttpMessageHandler>();
        
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns(async () =>
            {
                await Task.Delay(5000); // Simulate slow response
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

        var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("http://test/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        var pipeline = ResiliencePipelines.CreateDownstreamPipeline(
            new ResiliencePipelinesOptions
            {
                RetryCount = 1,
                RetryDelaySeconds = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerTimeoutSeconds = 30,
                TimeoutSeconds = 1 // 1 second timeout
            },
            _testLogger);

        // Act
        var response = await pipeline.ExecuteAsync(async ct =>
        {
            return await httpClient.GetAsync("/api/test", ct);
        });

        // Assert - Should return fallback due to timeout
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // Fallback
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("fallback", content, StringComparison.OrdinalIgnoreCase);
    }
}
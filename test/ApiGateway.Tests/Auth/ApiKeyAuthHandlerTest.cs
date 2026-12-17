using System.Collections.Generic;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ApiGateway.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ApiGateway.Tests.Auth;

public class ApiKeyAuthHandlerTest
{
    private readonly IServiceProvider _serviceProvider;
    private readonly DefaultHttpContext _httpContext;

    public ApiKeyAuthHandlerTest()
    {
        var services = new ServiceCollection();
        
        services.AddSingleton<IOptionsMonitor<ApiKeyAuthOptions>>(sp =>
        {
            var mock = new Mock<IOptionsMonitor<ApiKeyAuthOptions>>();
            mock.Setup(x => x.Get(It.IsAny<string>())).Returns(new ApiKeyAuthOptions
            {
                HeaderName = "X-Api-Key",
                ValidApiKeys = new Dictionary<string, ClientIdentity>
                {
                    ["valid-api-key-123"] = new ClientIdentity
                    {
                        ClientId = "test-client",
                        Name = "Test Client",
                        Scopes = new[] { "read", "write" }
                    },
                    ["another-valid-key-456"] = new ClientIdentity
                    {
                        ClientId = "another-client",
                        Name = "Another Client",
                        Scopes = new[] { "read" }
                    }
                }
            });
            return mock.Object;
        });

        services.AddSingleton<ILoggerFactory>(sp => new Mock<ILoggerFactory>().Object);
        services.AddSingleton<UrlEncoder>(UrlEncoder.Default);
        services.AddAuthentication("ApiKey")
            .AddScheme<ApiKeyAuthOptions, ApiKeyAuthHandler>("ApiKey", _ => { });

        _serviceProvider = services.BuildServiceProvider();
        _httpContext = new DefaultHttpContext
        {
            RequestServices = _serviceProvider
        };
    }

    [Fact]
    public async Task HandleAuthenticateAsync_ValidApiKey_ReturnsSuccess()
    {
        // Arrange
        _httpContext.Request.Headers["X-Api-Key"] = "valid-api-key-123";

        // Act
        var result = await _httpContext.AuthenticateAsync("ApiKey");

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Succeeded);
        Assert.NotNull(result.Principal);
        Assert.Equal("test-client", result.Principal.FindFirst("client_id")?.Value);
        Assert.Equal("Test Client", result.Principal.FindFirst(ClaimTypes.Name)?.Value);
        Assert.Contains(result.Principal.Claims, c => c.Type == "scope" && c.Value == "read");
        Assert.Contains(result.Principal.Claims, c => c.Type == "scope" && c.Value == "write");
    }

    [Fact]
    public async Task HandleAuthenticateAsync_InvalidApiKey_ReturnsFail()
    {
        // Arrange
        _httpContext.Request.Headers["X-Api-Key"] = "invalid-api-key";

        // Act
        var result = await _httpContext.AuthenticateAsync("ApiKey");

        // Assert
        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task HandleAuthenticateAsync_MissingApiKey_ReturnsNoResult()
    {
        // Arrange - no X-Api-Key header

        // Act
        var result = await _httpContext.AuthenticateAsync("ApiKey");

        // Assert
        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task HandleAuthenticateAsync_ApiKeyWithReadOnlyScope_HasReadScope()
    {
        // Arrange
        _httpContext.Request.Headers["X-Api-Key"] = "another-valid-key-456";

        // Act
        var result = await _httpContext.AuthenticateAsync("ApiKey");

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal("another-client", result.Principal.FindFirst("client_id")?.Value);
        Assert.Contains(result.Principal.Claims, c => c.Type == "scope" && c.Value == "read");
        Assert.DoesNotContain(result.Principal.Claims, c => c.Type == "scope" && c.Value == "write");
    }

    [Fact]
    public void ApiKeyAuthOptions_HeaderNameDefaultsToXApiKey()
    {
        // Arrange
        var options = new ApiKeyAuthOptions();

        // Assert
        Assert.Equal("X-Api-Key", options.HeaderName);
    }
}
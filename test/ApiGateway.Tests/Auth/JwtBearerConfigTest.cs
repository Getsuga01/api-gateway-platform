using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ApiGateway.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ApiGateway.Tests.Auth;

public class JwtBearerConfigTest : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public JwtBearerConfigTest(WebApplicationFactory<Program> factory)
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
                };
                config.AddInMemoryCollection(inMemorySettings);
            });
        });
    }

    [Fact]
    public async Task ExpiredToken_returns401()
    {
        // Arrange
        var client = _factory.CreateClient();
        var expiredToken = CreateExpiredJwtToken();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", expiredToken);

        // Act
        var response = await client.GetAsync("/api/v1/products");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ValidTokenWithApiKey_returns200()
    {
        // Arrange
        var client = _factory.CreateClient();
        var validToken = CreateValidJwtToken();

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", validToken);
        client.DefaultRequestHeaders.Add("X-Api-Key", "valid-api-key-123");

        // Act
        var response = await client.GetAsync("/api/v1/products");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void JwtBearerConfig_ValidatesIssuer()
    {
        // Arrange
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://valid-issuer",
                ["Auth:Audience"] = "api-gateway",
                ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                ["Auth:Issuer"] = "http://valid-issuer",
            })
            .Build();

        // Act
        var jwtConfig = new JwtBearerConfig(config);

        // Assert
        Assert.Equal("http://valid-issuer", jwtConfig.ValidIssuer);
    }

    [Fact]
    public void JwtBearerConfig_ValidatesAudience()
    {
        // Arrange
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://test-authority",
                ["Auth:Audience"] = "api-gateway",
                ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                ["Auth:Issuer"] = "http://test-authority",
            })
            .Build();

        // Act
        var jwtConfig = new JwtBearerConfig(config);

        // Assert
        Assert.Equal("api-gateway", jwtConfig.ValidAudience);
    }

    [Fact]
    public void JwtBearerConfig_ValidatesSigningKey()
    {
        // Arrange
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://test-authority",
                ["Auth:Audience"] = "api-gateway",
                ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                ["Auth:Issuer"] = "http://test-authority",
            })
            .Build();

        // Act
        var jwtConfig = new JwtBearerConfig(config);

        // Assert
        Assert.NotNull(jwtConfig.SigningKey);
        Assert.True(jwtConfig.SigningKey.Length >= 32);
    }

    [Fact]
    public void JwtBearerConfig_ValidatesLifetime()
    {
        // Arrange
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://test-authority",
                ["Auth:Audience"] = "api-gateway",
                ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                ["Auth:Issuer"] = "http://test-authority",
            })
            .Build();

        // Act
        var jwtConfig = new JwtBearerConfig(config);

        // Assert
        Assert.True(jwtConfig.ValidateLifetime);
    }

    [Fact]
    public void JwtBearerConfig_RequiresScopeClaimForWriteEndpoints()
    {
        // Arrange
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://test-authority",
                ["Auth:Audience"] = "api-gateway",
                ["Auth:SigningKey"] = "test-signing-key-that-is-at-least-32-chars-long",
                ["Auth:Issuer"] = "http://test-authority",
            })
            .Build();

        // Act
        var jwtConfig = new JwtBearerConfig(config);

        // Assert
        Assert.True(jwtConfig.RequireScopeForWrite);
    }

    private string CreateValidJwtToken()
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-signing-key-that-is-at-least-32-chars-long"));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim("client_id", "test-client"),
            new Claim("scope", "read write"),
            new Claim(JwtRegisteredClaimNames.Sub, "test-subject"),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        var token = new JwtSecurityToken(
            issuer: "http://test-authority",
            audience: "api-gateway",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private string CreateExpiredJwtToken()
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-signing-key-that-is-at-least-32-chars-long"));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim("client_id", "test-client"),
            new Claim("scope", "read"),
            new Claim(JwtRegisteredClaimNames.Sub, "test-subject"),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        var token = new JwtSecurityToken(
            issuer: "http://test-authority",
            audience: "api-gateway",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(-1), // Expired
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
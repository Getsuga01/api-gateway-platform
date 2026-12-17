using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace ApiGateway.Auth;

/// <summary>
/// Configuration for JWT Bearer token validation.
/// Reads settings from IConfiguration and provides validated options for JWT authentication.
/// </summary>
public sealed class JwtBearerConfig
{
    private readonly IConfiguration _configuration;

    public JwtBearerConfig(IConfiguration configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    /// <summary>
    /// Gets the valid issuer for JWT tokens.
    /// </summary>
    public string ValidIssuer => _configuration["Auth:Issuer"] ?? _configuration["Auth:Authority"] ?? throw new InvalidOperationException("Auth:Issuer or Auth:Authority must be configured");

    /// <summary>
    /// Gets the valid audience for JWT tokens.
    /// </summary>
    public string ValidAudience => _configuration["Auth:Audience"] ?? throw new InvalidOperationException("Auth:Audience must be configured");

    /// <summary>
    /// Gets the signing key for JWT token validation.
    /// </summary>
    public byte[] SigningKey => Encoding.UTF8.GetBytes(GetSigningKeyString());

    /// <summary>
    /// Gets whether token lifetime validation is enabled.
    /// </summary>
    public bool ValidateLifetime => true;

    /// <summary>
    /// Gets whether issuer signing key validation is enabled.
    /// </summary>
    public bool ValidateIssuerSigningKey => true;

    /// <summary>
    /// Gets whether issuer validation is enabled.
    /// </summary>
    public bool ValidateIssuer => true;

    /// <summary>
    /// Gets whether audience validation is enabled.
    /// </summary>
    public bool ValidateAudience => true;

    /// <summary>
    /// Gets the clock skew allowed for token expiration validation.
    /// </summary>
    public TimeSpan ClockSkew => TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets whether the 'scope' claim is required for write endpoints.
    /// </summary>
    public bool RequireScopeForWrite => true;

    /// <summary>
    /// Creates TokenValidationParameters for use with JwtBearer authentication.
    /// </summary>
    public TokenValidationParameters CreateTokenValidationParameters()
    {
        return new TokenValidationParameters
        {
            ValidateIssuer = ValidateIssuer,
            ValidateAudience = ValidateAudience,
            ValidateLifetime = ValidateLifetime,
            ValidateIssuerSigningKey = ValidateIssuerSigningKey,
            ValidIssuer = ValidIssuer,
            ValidAudience = ValidAudience,
            IssuerSigningKey = new SymmetricSecurityKey(SigningKey),
            ClockSkew = ClockSkew,
            RequireExpirationTime = true,
            RequireSignedTokens = true
        };
    }

    /// <summary>
    /// Configures JwtBearerOptions with the validation parameters.
    /// </summary>
    public void ConfigureJwtBearerOptions(JwtBearerOptions options)
    {
        var parameters = CreateTokenValidationParameters();
        options.TokenValidationParameters = parameters;
        options.Authority = ValidIssuer;
        options.Audience = ValidAudience;
        options.RequireHttpsMetadata = false; // Allow HTTP for development
        options.MapInboundClaims = false; // Keep original claim types
    }

    private string GetSigningKeyString()
    {
        var key = _configuration["Auth:SigningKey"];
        if (string.IsNullOrEmpty(key))
        {
            throw new InvalidOperationException("Auth:SigningKey must be configured");
        }
        if (key.Length < 32)
        {
            throw new InvalidOperationException("Auth:SigningKey must be at least 32 characters long for HS256");
        }
        return key;
    }
}
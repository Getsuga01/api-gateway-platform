using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiGateway.Auth;

/// <summary>
/// Authentication handler for API Key authentication scheme.
/// Validates the X-Api-Key header against a configured store of valid API keys.
/// </summary>
public sealed class ApiKeyAuthHandler : AuthenticationHandler<ApiKeyAuthOptions>
{
    public const string SchemeName = "ApiKey";

    public ApiKeyAuthHandler(
        IOptionsMonitor<ApiKeyAuthOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Options.HeaderName, out var apiKeyHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var apiKey = apiKeyHeaderValues.FirstOrDefault();
        if (string.IsNullOrEmpty(apiKey))
        {
            return AuthenticateResult.NoResult();
        }

        if (!Options.ValidApiKeys.TryGetValue(apiKey, out var clientIdentity))
        {
            Logger.LogWarning("Invalid API key attempted: {ApiKeyPrefix}...", apiKey[..Math.Min(8, apiKey.Length)]);
            return AuthenticateResult.Fail("Invalid API key");
        }

        var principal = clientIdentity.CreatePrincipal();
        var ticket = new AuthenticationTicket(principal, SchemeName);

        Logger.LogDebug("API key authenticated for client: {ClientId}", clientIdentity.ClientId);

        return AuthenticateResult.Success(ticket);
    }
}

/// <summary>
/// Options for API Key authentication.
/// </summary>
public sealed class ApiKeyAuthOptions : AuthenticationSchemeOptions
{
    /// <summary>
    /// Gets or sets the header name to read the API key from. Defaults to "X-Api-Key".
    /// </summary>
    public string HeaderName { get; set; } = "X-Api-Key";

    /// <summary>
    /// Gets or sets the dictionary of valid API keys mapped to client identities.
    /// In production, this should be loaded from a secure store (Redis, database, etc.).
    /// </summary>
    public IDictionary<string, ClientIdentity> ValidApiKeys { get; set; } = new Dictionary<string, ClientIdentity>();
}

/// <summary>
/// Extension methods for adding API Key authentication.
/// </summary>
public static class ApiKeyAuthExtensions
{
    /// <summary>
    /// Adds API Key authentication to the authentication builder.
    /// </summary>
    public static AuthenticationBuilder AddApiKeyAuth(
        this AuthenticationBuilder builder,
        Action<ApiKeyAuthOptions>? configureOptions = null)
    {
        return builder.AddScheme<ApiKeyAuthOptions, ApiKeyAuthHandler>(
            ApiKeyAuthHandler.SchemeName,
            configureOptions ?? (_ => { }));
    }
}
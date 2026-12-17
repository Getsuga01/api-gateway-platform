using System.Collections.Generic;
using System.Security.Claims;

namespace ApiGateway.Auth;

/// <summary>
/// Represents a client identity resolved from authentication (JWT or API Key).
/// </summary>
public sealed class ClientIdentity
{
    /// <summary>
    /// Gets or sets the unique client identifier.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name of the client.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the scopes/permissions granted to this client.
    /// </summary>
    public IEnumerable<string> Scopes { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets additional metadata about the client.
    /// </summary>
    public IDictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// Creates a ClaimsPrincipal representing this client identity.
    /// </summary>
    public ClaimsPrincipal CreatePrincipal()
    {
        var claims = new List<Claim>
        {
            new Claim("client_id", ClientId),
            new Claim(ClaimTypes.Name, Name)
        };

        foreach (var scope in Scopes)
        {
            claims.Add(new Claim("scope", scope));
        }

        foreach (var metadata in Metadata)
        {
            claims.Add(new Claim(metadata.Key, metadata.Value));
        }

        var identity = new ClaimsIdentity(claims, "ApiKey");
        return new ClaimsPrincipal(identity);
    }
}
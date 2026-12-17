# ADR-002: Opaque JWT vs Signed JWT for API Gateway Authentication

**Status:** Accepted  
**Date:** 2026-12-12  
**Deciders:** Architecture Team  
**Technical Story:** API Gateway authentication token strategy

## Context

The API Gateway needs to validate authentication tokens for every incoming request. We must choose between two JWT approaches:

1. **Opaque JWT (Reference Tokens)** - Token is a random string that references server-side storage (database/Redis). Validation requires a lookup.
2. **Signed JWT (Self-Contained Tokens)** - Token contains all claims cryptographically signed. Validation is stateless (verify signature + claims).

## Decision

**We choose Signed JWT with short expiry (15 min) + Refresh Token rotation for gateway scale.**

## Rationale

### Signed JWT Advantages (Chosen)
- **Stateless validation** - No database/Redis lookup on every request; critical for high-throughput gateway
- **Horizontal scaling** - Any gateway instance can validate without shared session store
- **Lower latency** - No network round-trip to token store; validation is CPU-bound (fast)
- **Built-in expiry** - `exp` claim enforces automatic expiration without cleanup jobs
- **Standard compliance** - RFC 7519, widely supported by identity providers (Keycloak, Auth0, Azure AD)

### Opaque JWT Disadvantages (Rejected)
- **Stateful** - Requires Redis/database lookup per request → added latency, single point of failure
- **Scaling complexity** - Token store must be highly available and shared across gateway instances
- **Revocation is immediate** - But at cost of every request hitting the store
- **Operational overhead** - Token cleanup, store monitoring, backup/recovery

### Mitigating Signed JWT Concerns
| Concern | Mitigation |
|---------|------------|
| **Long-lived tokens = revocation delay** | Short access token expiry (15 min). Compromise window limited. |
| **No immediate revocation** | Refresh token rotation + blocklist for critical revocations (admin action, password change). Blocklist checked only on refresh, not every request. |
| **Token size** | Keep claims minimal (`client_id`, `scope`, `sub`, `jti`). Avoid embedding permissions/roles in token. |
| **Key rotation** | Use JWKS endpoint from identity provider; gateway caches keys with `kid` lookup. |

## Implementation Details

### Access Token
- **Lifetime:** 15 minutes
- **Algorithm:** RS256 (asymmetric) via Keycloak JWKS
- **Claims:** `iss`, `aud`, `exp`, `iat`, `sub`, `client_id`, `scope`, `jti`

### Refresh Token
- **Lifetime:** 7 days (configurable)
- **Rotation:** New refresh token issued on each use; old one invalidated
- **Storage:** Hashed in Redis/db (not plaintext)
- **Revocation:** Immediate on logout, password change, admin action

### Gateway Validation Logic
```csharp
// Program.cs - JWT Bearer configuration
options.Authority = "https://keycloak/realms/gateway"; // JWKS endpoint
options.Audience = "api-gateway";
options.TokenValidationParameters = new()
{
    ValidateIssuer = true,
    ValidateAudience = true,
    ValidateLifetime = true,
    ValidateIssuerSigningKey = true,
    ClockSkew = TimeSpan.FromSeconds(30)
};
```

### Refresh Endpoint (handled by Keycloak)
```
POST /realms/gateway/protocol/openid-connect/token
grant_type=refresh_token&refresh_token=...
```

## Consequences

### Positive
- Gateway scales horizontally without sticky sessions or shared token store
- Sub-millisecond token validation (JWKS cached)
- Industry standard; works with any OIDC provider
- Refresh token rotation provides audit trail and limits blast radius of token theft

### Negative
- Cannot instantly revoke access tokens (15 min window)
- Requires secure refresh token storage on client side
- Slightly larger request headers (~500-800 bytes vs ~32 bytes for opaque)

## Alternatives Considered

| Alternative | Verdict |
|-------------|---------|
| Opaque tokens with Redis | Rejected - latency, scaling, operational complexity |
| Signed JWT long expiry (1h+) | Rejected - too long revocation window |
| mTLS client certificates | Rejected - operational complexity for external API consumers |
| API Keys only | Rejected - no standard revocation/expiry, no delegation |

## Related

- ADR-001: Technology Stack Selection
- Keycloak realm configuration: `docker/keycloak/realm-export.json`
- Implementation: `src/ApiGateway/Auth/JwtBearerConfig.cs`
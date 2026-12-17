using Microsoft.AspNetCore.Authorization;

namespace ApiGateway.Auth;

/// <summary>
/// Authorization policy that requires a valid client_id claim in the authenticated principal.
/// </summary>
public sealed class RequireClientPolicy : AuthorizationHandler<RequireClientRequirement>, IAuthorizationRequirement
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, RequireClientRequirement requirement)
    {
        var clientIdClaim = context.User.FindFirst("client_id");
        if (clientIdClaim != null && !string.IsNullOrEmpty(clientIdClaim.Value))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(this, "Missing or invalid client_id claim"));
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// Requirement for the RequireClientPolicy.
/// </summary>
public sealed class RequireClientRequirement : IAuthorizationRequirement
{
    /// <summary>
    /// Policy name constant.
    /// </summary>
    public const string PolicyName = "RequireClientId";

    /// <summary>
    /// Creates a new authorization policy that requires a client_id claim.
    /// </summary>
    public static AuthorizationPolicy CreatePolicy()
    {
        return new AuthorizationPolicyBuilder()
            .AddRequirements(new RequireClientRequirement())
            .Build();
    }
}

/// <summary>
/// Extension methods for adding the RequireClientId policy.
/// </summary>
public static class RequireClientPolicyExtensions
{
    /// <summary>
    /// Adds the RequireClientId policy to the authorization options.
    /// </summary>
    public static AuthorizationOptions AddRequireClientIdPolicy(this AuthorizationOptions options)
    {
        options.AddPolicy(RequireClientRequirement.PolicyName, policy =>
            policy.AddRequirements(new RequireClientRequirement()));
        return options;
    }
}
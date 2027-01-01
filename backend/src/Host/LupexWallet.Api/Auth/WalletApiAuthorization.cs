using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.Authorization;

namespace LupexWallet.Api.Auth;

/// <summary>Requirement of the <see cref="AuthPolicies.WalletApi"/> policy (ADR-0034 §2–§3).</summary>
public sealed class WalletApiRequirement : IAuthorizationRequirement;

/// <summary>
/// The owner (a JWT of the <see cref="AuthSchemes.OwnerJwt"/> scheme with the single subject) — every route as before;
/// an integration principal — only an operation of <see cref="IntegrationAllowlist"/> with the matching method and
/// scope. Any other principal, endpoint or method — deny. The decision is taken before the handler runs, so a denied
/// request has no side effects.
/// </summary>
public sealed class WalletApiAuthorizationHandler : AuthorizationHandler<WalletApiRequirement>
{
    public const string OwnerSubject = "lupex-wallet-user";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, WalletApiRequirement requirement)
    {
        if (IsOwner(context.User))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (IntegrationClaims.IsIntegration(context.User) && context.Resource is HttpContext httpContext
            && IsAllowedForIntegration(httpContext))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    /// <summary>The owner's identity: authenticated by the OwnerJwt scheme and carrying the single subject.</summary>
    public static bool IsOwner(System.Security.Claims.ClaimsPrincipal principal) =>
        !IntegrationClaims.IsIntegration(principal)
        && principal.Identities.Any(i =>
            i.IsAuthenticated
            && string.Equals(i.AuthenticationType, AuthSchemes.OwnerJwt, StringComparison.Ordinal)
            && i.Claims.Any(c => (c.Type == "sub" || c.Type == System.Security.Claims.ClaimTypes.NameIdentifier) && c.Value == OwnerSubject));

    /// <summary>Allowlist check of the current endpoint for an integration principal.</summary>
    public static bool IsAllowedForIntegration(HttpContext httpContext)
    {
        var endpoint = httpContext.GetEndpoint();
        var operation = IntegrationAllowlist.Find(endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        if (operation is null || !HttpMethods.Equals(httpContext.Request.Method, operation.Method))
        {
            return false;
        }

        var methods = endpoint!.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        if (methods is null || !methods.Any(m => HttpMethods.Equals(m, operation.Method)))
        {
            return false;
        }

        return IntegrationClaims.HasScope(httpContext.User, operation.Scope);
    }
}

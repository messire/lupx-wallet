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

        // Defense in depth: the route template must be the listed one too, so a second endpoint reusing an allowlisted
        // name (e.g. a future export) is not opened by the name alone.
        if (!RouteMatches(endpoint as RouteEndpoint, operation.Route))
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

    private static readonly System.Text.RegularExpressions.Regex RouteConstraint =
        new(@"\{(?<name>[^}:?=]+)[^}]*\}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Compares the endpoint's route template (constraints and a trailing '/' ignored) with the allowlisted one.</summary>
    public static bool RouteMatches(RouteEndpoint? endpoint, string route)
    {
        var raw = endpoint?.RoutePattern.RawText;
        if (raw is null)
        {
            return false;
        }

        static string Normalize(string template) =>
            "/" + RouteConstraint.Replace(template, m => "{" + m.Groups["name"].Value + "}").Trim('/');

        return string.Equals(Normalize(raw), Normalize(route), StringComparison.OrdinalIgnoreCase);
    }
}

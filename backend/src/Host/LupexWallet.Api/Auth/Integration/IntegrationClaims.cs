using System.Security.Claims;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>Claims of an integration principal (ADR-0034 §2) and helpers to recognise it.</summary>
public static class IntegrationClaims
{
    public const string Subject = "sub";
    public const string IntegrationId = "lw_integration_id";
    public const string IntegrationName = "lw_integration_name";
    public const string Scope = "scope";

    /// <summary>Subject prefix — an integration never carries the owner's subject <c>lupex-wallet-user</c>.</summary>
    public const string SubjectPrefix = "integration:";

    /// <summary>True when the principal was authenticated by the <see cref="AuthSchemes.Integration"/> handler.</summary>
    public static bool IsIntegration(ClaimsPrincipal? principal) => GetIdentity(principal) is not null;

    public static string? GetIntegrationId(ClaimsPrincipal? principal) => GetIdentity(principal)?.FindFirst(IntegrationId)?.Value;

    public static string? GetIntegrationName(ClaimsPrincipal? principal) => GetIdentity(principal)?.FindFirst(IntegrationName)?.Value;

    public static bool HasScope(ClaimsPrincipal principal, string scope) =>
        GetIdentity(principal)?.HasClaim(c => c.Type == Scope && string.Equals(c.Value, scope, StringComparison.Ordinal)) == true;

    private static ClaimsIdentity? GetIdentity(ClaimsPrincipal? principal) =>
        principal?.Identities.FirstOrDefault(i =>
            i.IsAuthenticated
            && string.Equals(i.AuthenticationType, AuthSchemes.Integration, StringComparison.Ordinal)
            && i.HasClaim(c => c.Type == IntegrationId));
}

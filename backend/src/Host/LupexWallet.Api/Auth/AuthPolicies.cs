namespace LupexWallet.Api.Auth;

/// <summary>Authorization policy names of the Host (ADR-0033, ADR-0034).</summary>
public static class AuthPolicies
{
    /// <summary>
    /// Policy of the whole <c>/api/v1</c> group and the default policy: the owner — every route; an integration principal —
    /// only operations of <see cref="Integration.IntegrationAllowlist"/> with the required scope (deny-by-default).
    /// </summary>
    public const string WalletApi = "WalletApi";

    /// <summary>
    /// Only the owner (<see cref="OwnerPrincipal.IsOwner"/>: an <see cref="AuthSchemes.OwnerJwt"/> identity with the owner
    /// subject) — never another credential kind; an integration principal gets 403 (ADR-0033, ADR-0034).
    /// </summary>
    public const string Owner = "Owner";
}

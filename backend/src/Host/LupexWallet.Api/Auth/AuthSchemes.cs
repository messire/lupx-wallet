namespace LupexWallet.Api.Auth;

/// <summary>
/// Authentication scheme names of the Host (high-level-architecture.md §8, ADR-0034). The default scheme
/// <see cref="Default"/> is a policy scheme that forwards every operation (authenticate, challenge, forbid) by the
/// Authorization header: <c>Bearer lwi_…</c> → <see cref="Integration"/>, anything else → <see cref="OwnerJwt"/>.
/// </summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme registered as the default one; keeps the historical name "Bearer".</summary>
    public const string Default = "Bearer";

    /// <summary>The owner's JWT (password login; #166 adds Google sign-in) — the only principal with full access.</summary>
    public const string OwnerJwt = "OwnerJwt";

    /// <summary>Machine credentials of integrations (ADR-0034): allowlisted operations only.</summary>
    public const string Integration = "Integration";
}

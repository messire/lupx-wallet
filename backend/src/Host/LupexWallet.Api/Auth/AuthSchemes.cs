namespace LupexWallet.Api.Auth;

/// <summary>
/// Authentication scheme names of the Host (high-level-architecture.md §8, ADR-0033, ADR-0034). The default scheme
/// <see cref="Default"/> is a policy scheme that forwards every operation (authenticate, challenge, forbid) by the
/// Authorization header: <c>Bearer lwi_…</c> → <see cref="Integration"/>, anything else → <see cref="OwnerJwt"/>.
/// </summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme registered as the default one; keeps the historical name "Bearer".</summary>
    public const string Default = "Bearer";

    /// <summary>
    /// The owner's Wallet JWT (<c>sub</c> = <see cref="OwnerClaims.Subject"/>), issued by /auth/login or Google sign-in
    /// (ADR-0033) — the only principal with full access.
    /// </summary>
    public const string OwnerJwt = "OwnerJwt";

    /// <summary>Read-only machine credentials of integrations (ADR-0034): allowlisted operations only.</summary>
    public const string Integration = "Integration";
}

/// <summary>Claims of the owner JWT (ADR-0033 §3).</summary>
public static class OwnerClaims
{
    /// <summary>The fixed internal subject of the single owner — unchanged by Google sign-in.</summary>
    public const string Subject = "lupex-wallet-user";

    /// <summary>Authentication method reference (RFC 8176): how the owner signed in.</summary>
    public const string AuthenticationMethod = "amr";

    /// <summary><c>amr</c> of a token issued by the password login.</summary>
    public const string Password = "pwd";

    /// <summary><c>amr</c> of a token issued after Google sign-in.</summary>
    public const string Google = "google";
}

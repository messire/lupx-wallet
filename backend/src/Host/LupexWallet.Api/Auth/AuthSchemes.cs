namespace LupexWallet.Api.Auth;

/// <summary>
/// Names of the Host authentication schemes and authorization policies (ADR-0033, shared with #167). The owner JWT is the
/// existing JwtBearer scheme under its own name, so a policy scheme can later pick between it and other schemes.
/// </summary>
public static class AuthSchemes
{
    /// <summary>The owner's Wallet JWT (<c>sub</c> = <see cref="OwnerClaims.Subject"/>), issued by /auth/login or Google sign-in.</summary>
    public const string OwnerJwt = "OwnerJwt";
}

/// <summary>Authorization policies of the Host auth endpoints (ADR-0033).</summary>
public static class AuthPolicies
{
    /// <summary>Only an owner JWT (scheme <see cref="AuthSchemes.OwnerJwt"/>) — never another credential kind.</summary>
    public const string Owner = "Owner";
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

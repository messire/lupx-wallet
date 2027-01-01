namespace LupexWallet.Api.Auth;

/// <summary>
/// How the owner signs in (ADR-0033 §2): <see cref="Password"/> — only the application password (default, local and
/// e2e stands); <see cref="Transition"/> — password and Google (migration/recovery); <see cref="GoogleOnly"/> — only
/// Google, /auth/login issues no tokens and owner JWTs not issued by Google sign-in are rejected.
/// </summary>
public enum AuthMode
{
    Password,
    Transition,
    GoogleOnly,
}

/// <summary>
/// Configuration of the owner's sign-in and JWT (the "Auth" section in appsettings/environment variables). PasswordHash is
/// set by the operator at deployment time via PasswordHasher.Hash(...) — there is no API-based registration (see the
/// "Goal" section of the business requirements). Google sign-in settings — <see cref="Google"/> (ADR-0033).
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public AuthMode Mode { get; init; } = AuthMode.Password;
    public string PasswordHash { get; init; } = string.Empty;
    public string JwtSigningKey { get; init; } = string.Empty;
    public string JwtIssuer { get; init; } = "LupexWallet";
    public string JwtAudience { get; init; } = "LupexWallet";
    public TimeSpan TokenLifetime { get; init; } = TimeSpan.FromHours(12);
    public GoogleAuthOptions Google { get; init; } = new();

    public bool PasswordEnabled => Mode is AuthMode.Password or AuthMode.Transition;
    public bool GoogleEnabled => Mode is AuthMode.Transition or AuthMode.GoogleOnly;
}

/// <summary>
/// Google OpenID Connect settings ("Auth:Google", ADR-0033 §4). Separate OAuth clients for staging and production; the
/// client secret comes only from the environment (Auth__Google__ClientSecret), never from the repository.
/// </summary>
public sealed class GoogleAuthOptions
{
    public const string GoogleAuthority = "https://accounts.google.com";

    /// <summary>OIDC issuer/discovery base. Google by default; tests and the local e2e stand point it at a fake provider.</summary>
    public string Authority { get; init; } = GoogleAuthority;

    /// <summary>Discovery and JWKS must be fetched over HTTPS; false is accepted only in Development (fake provider).</summary>
    public bool RequireHttpsMetadata { get; init; } = true;

    public string ClientId { get; init; } = string.Empty;
    public string ClientSecret { get; init; } = string.Empty;

    /// <summary>The fixed backend callback registered in the Google client, e.g. https://…/api/v1/auth/google/callback.</summary>
    public string CallbackUri { get; init; } = string.Empty;

    /// <summary>Exact allowlist of frontend URLs the callback may return to (no patterns, no open redirect).</summary>
    public string[] FrontendRedirectUris { get; init; } = [];

    /// <summary>The only Google account allowed to sign in: <c>sub</c> of the owner, set by the operator per environment (never bound automatically).</summary>
    public string OwnerSubject { get; init; } = string.Empty;

    /// <summary>Issuer of <see cref="OwnerSubject"/>; empty — the provider's issuer from discovery.</summary>
    public string OwnerIssuer { get; init; } = string.Empty;

    public TimeSpan AttemptLifetime { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan LoginCodeLifetime { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Permits per minute of each Google sign-in endpoint (start, callback, exchange, identify) — whole Host.</summary>
    public int RateLimitPerMinute { get; init; } = 20;
}

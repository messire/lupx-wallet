namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Configuration of integration credentials (section "Integrations", ADR-0034). Only environment variables / a secret
/// manager — no table, no UI, no public endpoint: the operator issues, enables, revokes and rotates a credential by
/// changing the variables of the stand (backend/README.md). Disabled by default.
/// </summary>
public sealed class IntegrationOptions
{
    public const string SectionName = "Integrations";

    /// <summary>Global switch: false (default) — every integration token is rejected with 401.</summary>
    public bool Enabled { get; init; }

    public List<IntegrationClientOptions> Clients { get; init; } = [];

    public IntegrationRateLimitOptions RateLimit { get; init; } = new();
}

/// <summary>One credential: technical identity of a client (e.g. WalletChatGPT), not a user of the application.</summary>
public sealed class IntegrationClientOptions
{
    /// <summary>Public id — part of the token <c>lwi_&lt;Id&gt;_&lt;secret&gt;</c>; letters, digits and '-', up to 64.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Display name for the audit and the logs (e.g. WalletChatGPT).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>SHA-256 of the secret part of the token, hex (64 characters). The secret itself is never stored.</summary>
    public string SecretSha256 { get; init; } = string.Empty;

    /// <summary>Granted scopes: <c>wallet.read</c>, <c>wallet.write</c> (ADR-0034 §3).</summary>
    public List<string> Scopes { get; init; } = [];

    /// <summary>Mandatory expiry (UTC): a credential without it is rejected.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Per-client switch — false revokes the credential without touching the others.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>Fixed-window limit per integration id (ADR-0034 §6).</summary>
public sealed class IntegrationRateLimitOptions
{
    public int PermitLimit { get; init; } = 60;

    public int WindowSeconds { get; init; } = 60;
}

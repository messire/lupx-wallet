namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Integration scope (ADR-0034 §1). Stage 1 (#167) has a single, read-only scope: every integration credential carries it
/// and nothing else. There is no write scope, write credential or write policy — writes are the deferred #168.
/// </summary>
public static class IntegrationScopes
{
    /// <summary>Read-only operations of the allowlist.</summary>
    public const string Read = "wallet.read";
}

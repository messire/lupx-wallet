namespace LupexWallet.Api.Auth.Integration;

/// <summary>Integration scopes (ADR-0034 §3). Independent sets: <see cref="Write"/> does not include <see cref="Read"/>.</summary>
public static class IntegrationScopes
{
    /// <summary>Read-only operations of the allowlist.</summary>
    public const string Read = "wallet.read";

    /// <summary>
    /// Writes through the draft/confirmation flow (#168). Until #168 the allowlist has no operation with this scope:
    /// the scope grants nothing and never grants owner rights.
    /// </summary>
    public const string Write = "wallet.write";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Read, Write };
}

using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>Why a token was rejected — for the access log and tests only; the client always gets the same generic 401.</summary>
public enum IntegrationCredentialFailure
{
    Disabled,
    Malformed,
    UnknownClient,
    InvalidSecret,
    ClientDisabled,
    Expired,
    NoScopes,
}

public sealed record IntegrationCredentialResult(IntegrationClientOptions? Client, IntegrationCredentialFailure? Failure)
{
    public bool Succeeded => Client is not null;
}

/// <summary>
/// Checks an integration token against the configuration (ADR-0034 §2): global switch, format, known client,
/// constant-time secret hash, per-client switch, mandatory expiry, at least one known scope. The expiry is checked
/// against both the system clock and the application clock (ADR-0017 §2): a clock moved on the e2e stand cannot revive an
/// expired credential.
/// </summary>
public sealed class IntegrationCredentialValidator(IOptionsMonitor<IntegrationOptions> options, TimeProvider timeProvider)
{
    /// <summary>Hash compared for unknown clients, so a guessed id takes as long as a known one.</summary>
    private const string DummyHash = "0000000000000000000000000000000000000000000000000000000000000000";

    public IntegrationCredentialResult Validate(string? token)
    {
        var current = options.CurrentValue;
        if (!current.Enabled)
        {
            return Fail(IntegrationCredentialFailure.Disabled);
        }

        if (!IntegrationToken.TryParse(token, out var clientId, out var secret))
        {
            return Fail(IntegrationCredentialFailure.Malformed);
        }

        var matches = current.Clients.Where(c => string.Equals(c.Id, clientId, StringComparison.Ordinal)).ToList();
        var client = matches.Count == 1 ? matches[0] : null;
        var secretMatches = IntegrationToken.SecretMatches(secret, client?.SecretSha256 ?? DummyHash);
        if (client is null)
        {
            // Two entries with the same id are a configuration error — neither is accepted.
            return Fail(IntegrationCredentialFailure.UnknownClient);
        }

        if (!secretMatches)
        {
            return Fail(IntegrationCredentialFailure.InvalidSecret);
        }

        if (!client.Enabled)
        {
            return Fail(IntegrationCredentialFailure.ClientDisabled);
        }

        var systemNow = DateTimeOffset.UtcNow;
        var applicationNow = timeProvider.GetUtcNow();
        if (client.ExpiresAt is not { } expiresAt || expiresAt <= systemNow || expiresAt <= applicationNow)
        {
            return Fail(IntegrationCredentialFailure.Expired);
        }

        if (!client.Scopes.Any(IntegrationScopes.All.Contains))
        {
            return Fail(IntegrationCredentialFailure.NoScopes);
        }

        return new IntegrationCredentialResult(client, null);
    }

    private static IntegrationCredentialResult Fail(IntegrationCredentialFailure failure) => new(null, failure);
}

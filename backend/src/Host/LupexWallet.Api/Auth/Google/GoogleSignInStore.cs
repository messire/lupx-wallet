using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace LupexWallet.Api.Auth.Google;

/// <summary>What the flow was started for (ADR-0033 §4).</summary>
public enum GoogleSignInPurpose
{
    /// <summary>Anonymous sign-in: only the configured owner account gets the Wallet JWT.</summary>
    SignIn,

    /// <summary>
    /// Started by an already signed-in owner: shows the verified issuer/subject of the chosen Google account so the operator
    /// can put it into the configuration. Never binds anything and never issues a token.
    /// </summary>
    Identify,
}

/// <summary>A started Google round trip: nonce, the provider PKCE verifier, the SPA's PKCE challenge and the return URL.</summary>
public sealed record GoogleSignInAttempt(
    string Nonce,
    string ProviderCodeVerifier,
    string ClientCodeChallenge,
    string ReturnUri,
    GoogleSignInPurpose Purpose,
    DateTimeOffset ExpiresAt);

/// <summary>The one-time login code issued by a successful callback, bound to the SPA's PKCE challenge.</summary>
public sealed record GoogleLoginCode(
    string ClientCodeChallenge,
    GoogleSignInPurpose Purpose,
    GoogleIdentity Identity,
    DateTimeOffset ExpiresAt);

/// <summary>
/// In-memory, single-use storage of sign-in attempts and login codes (ADR-0033 §4) — no database tables. Keys are SHA-256
/// hashes of the random state/code, so the raw values exist only in the browser. <see cref="ConcurrentDictionary{TKey,TValue}.TryRemove(TKey, out TValue)"/>
/// makes every entry usable exactly once (replay → not found). The backend runs as one Railway instance; a restart drops
/// the in-flight attempts (≤ 10 min) and codes (≤ 60 s) — the owner simply presses «Войти через Google» again.
/// </summary>
public sealed class GoogleSignInStore(TimeProvider timeProvider)
{
    /// <summary>Upper bound of live entries of each kind, so anonymous start requests cannot exhaust memory.</summary>
    public const int MaxEntries = 1000;

    private readonly ConcurrentDictionary<string, GoogleSignInAttempt> _attempts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, GoogleLoginCode> _codes = new(StringComparer.Ordinal);

    public bool TryAddAttempt(string state, GoogleSignInAttempt attempt) =>
        TryAdd(_attempts, Hash(state), attempt, a => a.ExpiresAt);

    /// <summary>Removes and returns a live attempt; null when unknown, already used or expired.</summary>
    public GoogleSignInAttempt? TakeAttempt(string state) =>
        _attempts.TryRemove(Hash(state), out var attempt) && attempt.ExpiresAt > timeProvider.GetUtcNow() ? attempt : null;

    public bool TryAddCode(string code, GoogleLoginCode loginCode) =>
        TryAdd(_codes, Hash(code), loginCode, c => c.ExpiresAt);

    /// <summary>Removes and returns a live login code; null when unknown, already used or expired.</summary>
    public GoogleLoginCode? TakeCode(string code) =>
        _codes.TryRemove(Hash(code), out var loginCode) && loginCode.ExpiresAt > timeProvider.GetUtcNow() ? loginCode : null;

    private bool TryAdd<T>(ConcurrentDictionary<string, T> entries, string key, T value, Func<T, DateTimeOffset> expiresAt)
    {
        var now = timeProvider.GetUtcNow();
        foreach (var entry in entries)
        {
            if (expiresAt(entry.Value) <= now)
            {
                entries.TryRemove(entry);
            }
        }

        return entries.Count < MaxEntries && entries.TryAdd(key, value);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

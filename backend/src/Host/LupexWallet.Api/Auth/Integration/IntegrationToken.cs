using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Opaque integration token <c>lwi_&lt;clientId&gt;_&lt;secret&gt;</c> (ADR-0034 §1): a public client id and a secret of at
/// least 32 random bytes in base64url. Only the SHA-256 of the secret is configured; the token itself is shown once to
/// the operator (backend/scripts/new-integration-credential.mjs) and never logged.
/// </summary>
public static partial class IntegrationToken
{
    public const string Prefix = "lwi_";
    public const int MinSecretBytes = 32;

    /// <summary>Base64url without padding of <see cref="MinSecretBytes"/> bytes is 43 characters.</summary>
    private const int MinSecretLength = 43;
    private const int MaxSecretLength = 256;

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ClientIdPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    public static bool IsValidClientId(string? clientId) => clientId is not null && ClientIdPattern().IsMatch(clientId);

    /// <summary>True when the bearer value looks like an integration token (routing of the policy scheme only).</summary>
    public static bool HasIntegrationPrefix(string? bearerValue) =>
        bearerValue is not null && bearerValue.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Splits a token into the client id and the secret; false for any malformed value.</summary>
    public static bool TryParse(string? token, [NotNullWhen(true)] out string? clientId, [NotNullWhen(true)] out string? secret)
    {
        clientId = null;
        secret = null;
        if (token is null || !token.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = token.AsSpan(Prefix.Length);
        var separator = rest.IndexOf('_');
        if (separator <= 0)
        {
            return false;
        }

        var id = rest[..separator].ToString();
        var value = rest[(separator + 1)..].ToString();
        if (!IsValidClientId(id) || value.Length < MinSecretLength || value.Length > MaxSecretLength || !SecretPattern().IsMatch(value))
        {
            return false;
        }

        clientId = id;
        secret = value;
        return true;
    }

    /// <summary>SHA-256 of the secret (UTF-8), lower-case hex — the value of <c>Integrations:Clients:n:SecretSha256</c>.</summary>
    public static string HashSecret(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();

    /// <summary>Constant-time comparison of the secret's hash with the configured hex hash; false for a malformed config value.</summary>
    public static bool SecretMatches(string secret, string configuredSha256Hex)
    {
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        byte[] expected;
        try
        {
            expected = configuredSha256Hex.Length == 64 ? Convert.FromHexString(configuredSha256Hex) : new byte[32];
        }
        catch (FormatException)
        {
            expected = new byte[32];
        }

        // The comparison runs even for a malformed configured value, so the timing does not tell one case from the other.
        return CryptographicOperations.FixedTimeEquals(actual, expected) && configuredSha256Hex.Length == 64;
    }

    /// <summary>Creates a new token for the client: 32 random bytes, base64url. Used by tests and the operator script mirrors it.</summary>
    public static (string Token, string SecretSha256) Generate(string clientId)
    {
        if (!IsValidClientId(clientId))
        {
            throw new ArgumentException("Идентификатор интеграции — латинские буквы, цифры и '-', до 64 символов.", nameof(clientId));
        }

        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(MinSecretBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return ($"{Prefix}{clientId}_{secret}", HashSecret(secret));
    }
}

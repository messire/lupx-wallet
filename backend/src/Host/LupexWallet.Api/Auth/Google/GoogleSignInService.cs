using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LupexWallet.Api.Auth.Google;

/// <summary>Outcome of a callback: where to send the browser (always an allowlisted frontend URL) and with what fragment.</summary>
public sealed record GoogleCallbackRedirect(string Location);

/// <summary>
/// Google sign-in of the single owner (ADR-0033 §4): start → provider → callback → one-time login code → exchange for the
/// owner JWT. Only the Google account configured by the operator (<c>Auth:Google:OwnerIssuer</c> + <c>OwnerSubject</c>;
/// the email is never the identifier) may sign in. Nothing is stored in the database: attempts and codes live in
/// <see cref="GoogleSignInStore"/>.
/// </summary>
public sealed partial class GoogleSignInService(
    GoogleSignInStore store,
    GoogleOidcClient oidc,
    IOptions<AuthOptions> authOptions,
    TokenService tokenService,
    TimeProvider timeProvider,
    ILogger<GoogleSignInService> logger)
{
    private GoogleAuthOptions Options => authOptions.Value.Google;

    public bool IsAllowedReturnUri(string? returnUri) =>
        returnUri is not null && Options.FrontendRedirectUris.Contains(returnUri, StringComparer.Ordinal);

    public static bool IsValidCodeChallenge(string? challenge) => challenge is not null && CodeChallengePattern().IsMatch(challenge);

    /// <summary>Creates an attempt and returns the provider's authorization URL; throws <see cref="GoogleSignInException"/>.</summary>
    public async Task<string> StartAsync(
        string returnUri, string clientCodeChallenge, GoogleSignInPurpose purpose, CancellationToken cancellationToken)
    {
        var state = RandomToken();
        var nonce = RandomToken();
        var providerVerifier = RandomToken();
        var authorizationUrl = await oidc.BuildAuthorizationUrlAsync(state, nonce, S256(providerVerifier), cancellationToken);

        var attempt = new GoogleSignInAttempt(
            nonce, providerVerifier, clientCodeChallenge, returnUri, purpose, timeProvider.GetUtcNow().Add(Options.AttemptLifetime));
        if (!store.TryAddAttempt(state, attempt))
        {
            throw new GoogleSignInException("busy", "Too many sign-in attempts in flight.");
        }

        return authorizationUrl;
    }

    /// <summary>
    /// Handles the provider's redirect. The state is consumed exactly once; any failure sends the browser back with an
    /// error code only (no details, no tokens in the URL).
    /// </summary>
    public async Task<GoogleCallbackRedirect> HandleCallbackAsync(
        string? state, string? code, string? providerError, CancellationToken cancellationToken)
    {
        var fallbackUri = Options.FrontendRedirectUris[0];
        var attempt = string.IsNullOrEmpty(state) ? null : store.TakeAttempt(state);
        if (attempt is null)
        {
            return Error(fallbackUri, "invalid_state");
        }

        if (!string.IsNullOrEmpty(providerError))
        {
            return Error(attempt.ReturnUri, providerError == "access_denied" ? "cancelled" : "provider_rejected");
        }

        if (string.IsNullOrEmpty(code))
        {
            return Error(attempt.ReturnUri, "provider_rejected");
        }

        GoogleIdentity identity;
        try
        {
            identity = await oidc.RedeemCodeAsync(code, attempt.ProviderCodeVerifier, attempt.Nonce, cancellationToken);
        }
        catch (GoogleSignInException ex)
        {
            logger.LogWarning(
                "Google sign-in failed at the provider step: {ErrorCode} ({Reason})",
                ex.ErrorCode,
                ex.InnerException?.GetType().Name ?? ex.Message);
            return Error(attempt.ReturnUri, ex.ErrorCode);
        }

        if (attempt.Purpose == GoogleSignInPurpose.SignIn && await MatchOwnerAsync(identity, cancellationToken) is { } refusal)
        {
            return Error(attempt.ReturnUri, refusal);
        }

        var loginCode = RandomToken();
        var stored = store.TryAddCode(loginCode, new GoogleLoginCode(
            attempt.ClientCodeChallenge, attempt.Purpose, identity, timeProvider.GetUtcNow().Add(Options.LoginCodeLifetime)));
        if (!stored)
        {
            return Error(attempt.ReturnUri, "busy");
        }

        logger.LogInformation("Google round trip of the owner succeeded ({Purpose}).", attempt.Purpose);
        return new GoogleCallbackRedirect(attempt.ReturnUri + "#code=" + Uri.EscapeDataString(loginCode));
    }

    /// <summary>
    /// Redeems a sign-in code for the owner JWT. The code is single use and bound to the SPA's PKCE challenge, so a code
    /// leaked from the URL is useless without the verifier kept in the original tab.
    /// </summary>
    public IssuedToken? Exchange(string? loginCode, string? codeVerifier) =>
        Redeem(loginCode, codeVerifier, GoogleSignInPurpose.SignIn) is null ? null : tokenService.IssueToken(OwnerClaims.Google);

    /// <summary>Redeems an identify code (owner session only) for the verified identity of the chosen Google account.</summary>
    public GoogleIdentity? ExchangeIdentity(string? loginCode, string? codeVerifier) =>
        Redeem(loginCode, codeVerifier, GoogleSignInPurpose.Identify)?.Identity;

    private GoogleLoginCode? Redeem(string? loginCode, string? codeVerifier, GoogleSignInPurpose purpose)
    {
        if (string.IsNullOrEmpty(loginCode) || string.IsNullOrEmpty(codeVerifier) || codeVerifier.Length is < 43 or > 128)
        {
            return null;
        }

        // Taken (burnt) before any check: a wrong verifier or purpose also ends the code.
        var entry = store.TakeCode(loginCode);
        if (entry is null || entry.Purpose != purpose)
        {
            return null;
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(S256(codeVerifier)), Encoding.ASCII.GetBytes(entry.ClientCodeChallenge)))
        {
            logger.LogWarning("Google sign-in code presented with a wrong PKCE verifier — rejected and burnt.");
            return null;
        }

        return entry;
    }

    private async Task<string?> MatchOwnerAsync(GoogleIdentity identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Options.OwnerSubject))
        {
            logger.LogWarning("Google sign-in refused: Auth:Google:OwnerSubject is not configured.");
            return "not_bound";
        }

        var ownerIssuer = await oidc.GetOwnerIssuerAsync(cancellationToken);
        if (!string.Equals(ownerIssuer, identity.Issuer, StringComparison.Ordinal)
            || !string.Equals(Options.OwnerSubject, identity.Subject, StringComparison.Ordinal))
        {
            logger.LogWarning("Google sign-in refused: the account is not the owner's.");
            return "not_owner";
        }

        return null;
    }

    private static GoogleCallbackRedirect Error(string returnUri, string errorCode) =>
        new(returnUri + "#error=" + Uri.EscapeDataString(errorCode));

    private static string RandomToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static string S256(string verifier) => Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")]
    private static partial Regex CodeChallengePattern();
}

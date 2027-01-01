using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace LupexWallet.Api.Auth.Google;

/// <summary>A failure talking to the provider or validating its answer; <see cref="ErrorCode"/> is what the SPA sees.</summary>
public sealed class GoogleSignInException(string errorCode, string message, Exception? inner = null) : Exception(message, inner)
{
    public string ErrorCode { get; } = errorCode;
}

/// <summary>The validated identity from the provider's id_token (ADR-0033 §4).</summary>
public sealed record GoogleIdentity(string Issuer, string Subject, string? Email, bool EmailVerified);

/// <summary>
/// The confidential OIDC client of the backend (ADR-0033 §4): discovery and JWKS through
/// <see cref="ConfigurationManager{T}"/> (cached, refreshed on key rotation), the authorization URL with
/// state/nonce/PKCE S256, the code exchange with the client secret and PKCE verifier, and server-side id_token validation
/// (signature, iss, aud, exp, nonce). Tokens from the provider are never returned to the client or logged.
/// </summary>
public sealed class GoogleOidcClient
{
    public const string HttpClientName = "GoogleOidc";

    private readonly GoogleAuthOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _configurationManager;

    public GoogleOidcClient(IOptions<AuthOptions> options, IHttpClientFactory httpClientFactory)
    {
        _options = options.Value.Google;
        _httpClientFactory = httpClientFactory;
        var metadataAddress = _options.Authority.TrimEnd('/') + "/.well-known/openid-configuration";
        _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
            metadataAddress,
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(httpClientFactory.CreateClient(HttpClientName)) { RequireHttps = _options.RequireHttpsMetadata });
    }

    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _configurationManager.GetConfigurationAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GoogleSignInException("provider_unavailable", "OIDC discovery failed.", ex);
        }
    }

    /// <summary>The issuer the owner's subject belongs to: the configured one or the provider's from discovery.</summary>
    public async Task<string> GetOwnerIssuerAsync(CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(_options.OwnerIssuer)
            ? (await GetConfigurationAsync(cancellationToken)).Issuer
            : _options.OwnerIssuer;

    public async Task<string> BuildAuthorizationUrlAsync(
        string state, string nonce, string codeChallenge, CancellationToken cancellationToken)
    {
        var configuration = await GetConfigurationAsync(cancellationToken);
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = _options.ClientId,
            ["redirect_uri"] = _options.CallbackUri,
            // Only the identity: no Gmail/Drive or other Google API scopes (ADR-0033 §4).
            ["scope"] = "openid email",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        return Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(configuration.AuthorizationEndpoint, query);
    }

    /// <summary>Exchanges the authorization code and validates the id_token; throws <see cref="GoogleSignInException"/>.</summary>
    public async Task<GoogleIdentity> RedeemCodeAsync(
        string code, string codeVerifier, string expectedNonce, CancellationToken cancellationToken)
    {
        var configuration = await GetConfigurationAsync(cancellationToken);
        var idToken = await RequestIdTokenAsync(configuration.TokenEndpoint, code, codeVerifier, cancellationToken);

        var result = await ValidateAsync(idToken, configuration);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Google rotates its keys: refresh the JWKS once and try again.
            _configurationManager.RequestRefresh();
            configuration = await GetConfigurationAsync(cancellationToken);
            result = await ValidateAsync(idToken, configuration);
        }

        if (!result.IsValid)
        {
            throw new GoogleSignInException("invalid_token", "The id_token is not valid.", result.Exception);
        }

        var token = (JsonWebToken)result.SecurityToken;
        if (!token.TryGetPayloadValue<string>("nonce", out var nonce)
            || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(nonce), System.Text.Encoding.UTF8.GetBytes(expectedNonce)))
        {
            throw new GoogleSignInException("invalid_token", "The id_token nonce does not match.");
        }

        if (string.IsNullOrEmpty(token.Subject))
        {
            throw new GoogleSignInException("invalid_token", "The id_token has no subject.");
        }

        token.TryGetPayloadValue<string>("email", out var email);
        return new GoogleIdentity(configuration.Issuer, token.Subject, email, IsEmailVerified(token));
    }

    private Task<TokenValidationResult> ValidateAsync(string idToken, OpenIdConnectConfiguration configuration)
    {
        var issuers = new List<string> { configuration.Issuer };
        if (configuration.Issuer == GoogleAuthOptions.GoogleAuthority)
        {
            // Google documents both forms of its issuer in id_tokens.
            issuers.Add("accounts.google.com");
        }

        return new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = issuers,
            ValidateAudience = true,
            ValidAudience = _options.ClientId,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromMinutes(2),
        });
    }

    private async Task<string> RequestIdTokenAsync(
        string tokenEndpoint, string code, string codeVerifier, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(tokenEndpoint))
        {
            throw new GoogleSignInException("provider_unavailable", "The provider has no token endpoint.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = _options.CallbackUri,
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["code_verifier"] = codeVerifier,
            }),
        };

        HttpResponseMessage response;
        try
        {
            response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (IsProviderFailure(ex, cancellationToken))
        {
            // Unreachable or timed out (HttpClient.Timeout surfaces as TaskCanceledException without our cancellation).
            throw new GoogleSignInException("provider_unavailable", "The token endpoint is unreachable.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new GoogleSignInException("provider_rejected", $"The token endpoint answered {(int)response.StatusCode}.");
            }

            TokenResponse? body;
            try
            {
                body = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException || IsProviderFailure(ex, cancellationToken))
            {
                throw new GoogleSignInException("provider_rejected", "The token response is not readable JSON.", ex);
            }

            return string.IsNullOrEmpty(body?.IdToken)
                ? throw new GoogleSignInException("provider_rejected", "The token response has no id_token.")
                : body.IdToken;
        }
    }

    private static bool IsProviderFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static bool IsEmailVerified(JsonWebToken token)
    {
        if (token.TryGetPayloadValue<bool>("email_verified", out var verified))
        {
            return verified;
        }

        return token.TryGetPayloadValue<string>("email_verified", out var text) && string.Equals(text, "true", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TokenResponse([property: JsonPropertyName("id_token")] string? IdToken);
}

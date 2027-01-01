using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>What the fake provider puts into the id_token of one authorization (defaults = a valid owner token).</summary>
public sealed record FakeIdentity
{
    public string Subject { get; init; } = FakeOidcProvider.OwnerSubject;
    public string? Email { get; init; } = "owner@example.com";
    public bool EmailVerified { get; init; } = true;
    public string? Issuer { get; init; }
    public string? Audience { get; init; }
    public string? Nonce { get; init; }
    public TimeSpan ExpiresIn { get; init; } = TimeSpan.FromMinutes(5);
    public bool ForgedSignature { get; init; }
}

/// <summary>
/// In-process stand-in for Google's OIDC endpoints (ADR-0033 §7 — tests never call the real Google): discovery, JWKS and
/// the token endpoint, with its own RSA key. The token endpoint checks the client credentials, the registered redirect URI
/// and PKCE S256 exactly like a real provider, and returns an id_token shaped by <see cref="FakeIdentity"/>.
/// Installed as the primary handler of the backend's "GoogleOidc" HttpClient.
/// </summary>
public sealed class FakeOidcProvider : HttpMessageHandler
{
    public const string Authority = "https://fake-oidc.test";
    public const string ClientId = "wallet-test-client";
    public const string ClientSecret = "wallet-test-secret";
    public const string OwnerSubject = "108000000000000000001";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "fake-key-1" };
    private readonly RsaSecurityKey _forgedKey = new(RSA.Create(2048)) { KeyId = "fake-key-1" };
    private readonly ConcurrentDictionary<string, (Dictionary<string, string> Authorize, FakeIdentity Identity)> _codes = new();

    public int TokenRequests { get; private set; }
    public bool Unavailable { get; set; }

    /// <summary>Fault of the token endpoint only: "timeout" (like HttpClient.Timeout) or "malformed" (200 with broken JSON).</summary>
    public string? TokenEndpointFault { get; set; }

    /// <summary>The last id_token the provider issued (to prove it is not accepted as a Wallet bearer).</summary>
    public string? LastIdToken { get; private set; }

    /// <summary>Plays the browser at the provider: the user signs in and the provider issues a code for this request.</summary>
    public string Authorize(string authorizationUrl, FakeIdentity identity)
    {
        var query = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query).ToDictionary(p => p.Key, p => p.Value.ToString());
        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(16));
        _codes[code] = (query, identity);
        return code;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        var path = request.RequestUri!.AbsolutePath;
        return path switch
        {
            "/.well-known/openid-configuration" => Json(new Dictionary<string, object>
            {
                ["issuer"] = Authority,
                ["authorization_endpoint"] = $"{Authority}/o/oauth2/v2/auth",
                ["token_endpoint"] = $"{Authority}/token",
                ["jwks_uri"] = $"{Authority}/certs",
                ["response_types_supported"] = new[] { "code" },
                ["subject_types_supported"] = new[] { "public" },
                ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
            }),
            "/certs" => Json(new { keys = new[] { JsonWebKeyConverter.ConvertFromRSASecurityKey(_key) } }),
            "/token" => await TokenAsync(request, cancellationToken),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private async Task<HttpResponseMessage> TokenAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        TokenRequests++;
        switch (TokenEndpointFault)
        {
            case "timeout":
                throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
            case "malformed":
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{not json", Encoding.UTF8, "application/json"),
                };
        }

        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
            .ToDictionary(p => p.Key, p => p.Value.ToString());

        if (!_codes.TryRemove(form.GetValueOrDefault("code") ?? string.Empty, out var grant)
            || form.GetValueOrDefault("grant_type") != "authorization_code"
            || form.GetValueOrDefault("client_id") != ClientId
            || form.GetValueOrDefault("client_secret") != ClientSecret
            || form.GetValueOrDefault("redirect_uri") != grant.Authorize.GetValueOrDefault("redirect_uri")
            || grant.Authorize.GetValueOrDefault("code_challenge_method") != "S256"
            || S256(form.GetValueOrDefault("code_verifier") ?? string.Empty) != grant.Authorize.GetValueOrDefault("code_challenge"))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
        }

        var identity = grant.Identity;
        var claims = new List<Claim>
        {
            new("sub", identity.Subject),
            new("nonce", identity.Nonce ?? grant.Authorize["nonce"]),
            new("email_verified", identity.EmailVerified ? "true" : "false", ClaimValueTypes.Boolean),
        };
        if (identity.Email is not null)
        {
            claims.Add(new Claim("email", identity.Email));
        }

        var now = DateTime.UtcNow;
        var expires = now.Add(identity.ExpiresIn);
        var issuedAt = expires.AddMinutes(-10) < now ? expires.AddMinutes(-10) : now;
        var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = identity.Issuer ?? Authority,
            Audience = identity.Audience ?? ClientId,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = expires,
            SigningCredentials = new SigningCredentials(identity.ForgedSignature ? _forgedKey : _key, SecurityAlgorithms.RsaSha256),
        });

        LastIdToken = idToken;
        return Json(new Dictionary<string, object>
        {
            ["access_token"] = "fake-access-token",
            ["token_type"] = "Bearer",
            ["expires_in"] = 3599,
            ["id_token"] = idToken,
        });
    }

    public static string S256(string verifier) =>
        Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    // The HttpClientFactory may dispose the handler chain; this fake lives for the whole test.
    protected override void Dispose(bool disposing)
    {
    }
}

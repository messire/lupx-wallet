using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using FluentAssertions;
using LupexWallet.Api.Auth;
using LupexWallet.Api.Auth.Google;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>
/// Google sign-in of the single owner against the real Host and Postgres (no auth tables), with a fake OIDC provider (ADR-0033, issue #166
/// «Приёмка»): the owner gets a Wallet JWT; a foreign subject/issuer/audience, expired or forged tokens, nonce/state/code
/// replay, anonymous identify and open redirects are refused; nothing is ever bound automatically; the password works in Password/Transition and not in
/// GoogleOnly.
/// </summary>
public sealed class GoogleSignInTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string ReturnUri = "https://app.test/auth/callback";
    private const string CallbackUri = "https://api.test/api/v1/auth/google/callback";

    private readonly FakeOidcProvider _provider = new();

    // ---- happy path ----

    [Fact]
    public async Task The_bound_owner_signs_in_and_the_wallet_jwt_opens_the_api()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var result = await SignInAsync(client, new FakeIdentity());

        result.Fragment.Should().ContainKey("code").And.NotContainKey("error");
        result.Fragment["code"].Should().NotContain(".", "the fragment carries a one-time code, never a JWT");
        var token = await ExchangeAsync(client, result.Fragment["code"], result.Verifier);
        token.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await token.Content.ReadFromJsonAsync<LoginResponse>())!;
        body.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(12), TimeSpan.FromMinutes(1));

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(body.Token);
        jwt.Subject.Should().Be(OwnerClaims.Subject, "the internal owner subject is unchanged");
        jwt.Claims.Single(c => c.Type == "amr").Value.Should().Be("google");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.Token);
        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_authorization_url_asks_only_for_the_identity_with_state_nonce_and_pkce()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var (url, _) = await StartAsync(client);

        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        url.Should().StartWith($"{FakeOidcProvider.Authority}/o/oauth2/v2/auth?");
        query["response_type"].ToString().Should().Be("code");
        query["client_id"].ToString().Should().Be(FakeOidcProvider.ClientId);
        query["redirect_uri"].ToString().Should().Be(CallbackUri);
        query["scope"].ToString().Should().Be("openid email");
        query["code_challenge_method"].ToString().Should().Be("S256");
        query["state"].ToString().Should().HaveLength(43);
        query["nonce"].ToString().Should().HaveLength(43);
        url.Should().NotContain(FakeOidcProvider.ClientSecret);
    }

    // ---- who may sign in ----

    [Fact]
    public async Task Another_google_account_is_refused_even_with_the_owners_email()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var result = await SignInAsync(client, new FakeIdentity { Subject = "108000000000000000999", Email = "owner@example.com" });

        result.Fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "not_owner" });
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("forged")]
    [InlineData("nonce")]
    public async Task A_token_that_fails_server_side_validation_is_refused(string defect)
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var identity = defect switch
        {
            "issuer" => new FakeIdentity { Issuer = "https://evil-issuer.test" },
            "audience" => new FakeIdentity { Audience = "another-client" },
            "expired" => new FakeIdentity { ExpiresIn = TimeSpan.FromMinutes(-5) },
            "forged" => new FakeIdentity { ForgedSignature = true },
            _ => new FakeIdentity { Nonce = "nonce-of-another-attempt" },
        };

        var result = await SignInAsync(client, identity);

        result.Fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "invalid_token" });
    }

    [Fact]
    public async Task Without_a_configured_owner_subject_nobody_signs_in()
    {
        await using var host = Host(ownerSubject: null);
        using var client = Anonymous(host);

        var result = await SignInAsync(client, new FakeIdentity());

        result.Fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "not_bound" });
    }

    [Fact]
    public async Task Cancelling_at_the_provider_returns_cancelled()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var (url, _) = await StartAsync(client);
        var state = QueryHelpers.ParseQuery(new Uri(url).Query)["state"].ToString();

        var fragment = await CallbackAsync(client, $"state={Uri.EscapeDataString(state)}&error=access_denied");

        fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "cancelled" });
    }

    [Fact]
    public async Task An_unreachable_provider_is_a_503_at_start()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        _provider.Unavailable = true;

        var response = await client.PostAsJsonAsync("/api/v1/auth/google/start", new { returnUri = ReturnUri, codeChallenge = Challenge(NewVerifier()) });

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("timeout", "provider_unavailable")]
    [InlineData("malformed", "provider_rejected")]
    public async Task A_token_endpoint_timeout_or_malformed_answer_returns_to_the_spa_with_an_error(string fault, string error)
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        _provider.TokenEndpointFault = fault;

        var result = await SignInAsync(client, new FakeIdentity());

        result.Fragment.Should().Equal(new Dictionary<string, string> { ["error"] = error });
    }

    [Fact]
    public async Task A_google_id_token_is_not_a_wallet_bearer()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        (await SignInAsync(client, new FakeIdentity())).Fragment.Should().ContainKey("code");
        _provider.LastIdToken.Should().NotBeNull();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _provider.LastIdToken);

        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- state / code replay and lifetimes ----

    [Fact]
    public async Task An_unknown_state_is_refused_without_calling_the_provider()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var fragment = await CallbackAsync(client, "state=forged-state&code=whatever");

        fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "invalid_state" });
        _provider.TokenRequests.Should().Be(0);
    }

    [Fact]
    public async Task A_state_is_accepted_once()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var (url, _) = await StartAsync(client);
        var state = QueryHelpers.ParseQuery(new Uri(url).Query)["state"].ToString();
        var query = $"state={Uri.EscapeDataString(state)}&code={Uri.EscapeDataString(_provider.Authorize(url, new FakeIdentity()))}";

        (await CallbackAsync(client, query)).Should().ContainKey("code");
        (await CallbackAsync(client, query)).Should().Equal(new Dictionary<string, string> { ["error"] = "invalid_state" });
    }

    [Fact]
    public async Task An_expired_attempt_is_refused()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var (url, _) = await StartAsync(client);
        Fixture.Factory.Clock.SetUtcNow(DateTimeOffset.UtcNow.AddMinutes(11));

        var fragment = await CallbackAsync(client, CallbackQuery(url, _provider.Authorize(url, new FakeIdentity())));

        fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "invalid_state" });
    }

    [Fact]
    public async Task The_login_code_is_single_use()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var result = await SignInAsync(client, new FakeIdentity());

        (await ExchangeAsync(client, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ExchangeAsync(client, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_login_code_needs_the_verifier_of_the_tab_that_started_and_is_burnt_by_a_wrong_one()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var result = await SignInAsync(client, new FakeIdentity());

        (await ExchangeAsync(client, result.Fragment["code"], NewVerifier())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ExchangeAsync(client, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_login_code_expires_after_a_minute()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);
        var result = await SignInAsync(client, new FakeIdentity());
        Fixture.Factory.Clock.SetUtcNow(DateTimeOffset.UtcNow.AddSeconds(61));

        (await ExchangeAsync(client, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- redirects ----

    [Theory]
    [InlineData("https://evil.test/auth/callback")]
    [InlineData("https://app.test/auth/callback/")]
    [InlineData("https://app.test/auth/callbackx")]
    [InlineData("https://app.test/auth/callback?next=https://evil.test")]
    [InlineData("HTTPS://APP.TEST/auth/callback")]
    [InlineData("//evil.test")]
    [InlineData("")]
    public async Task Only_an_exact_allowlisted_return_url_is_accepted(string returnUri)
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var response = await client.PostAsJsonAsync("/api/v1/auth/google/start", new { returnUri, codeChallenge = Challenge(NewVerifier()) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_malformed_code_challenge_is_refused()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = Anonymous(host);

        var response = await client.PostAsJsonAsync("/api/v1/auth/google/start", new { returnUri = ReturnUri, codeChallenge = "plain" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- identify: how the owner learns the subject for the configuration (never binds) ----

    [Fact]
    public async Task Identify_is_only_for_an_owner_session()
    {
        await using var host = Host(ownerSubject: null);
        using var client = Anonymous(host);
        var body = new { returnUri = ReturnUri, codeChallenge = Challenge(NewVerifier()) };

        (await client.PostAsJsonAsync("/api/v1/auth/google/identify/start", body)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/auth/google/identify/exchange", new { code = "x", codeVerifier = NewVerifier() }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _provider.TokenRequests.Should().Be(0);
    }

    [Fact]
    public async Task The_owner_identifies_a_google_account_without_binding_it_or_getting_a_token()
    {
        await using var host = Host(ownerSubject: null);
        using var owner = await PasswordClientAsync(host);
        var (url, verifier) = await IdentifyStartAsync(owner);
        using var browser = Anonymous(host);
        var fragment = await CallbackAsync(browser, CallbackQuery(url, _provider.Authorize(url, new FakeIdentity())));

        // An identify code is not a sign-in code: the anonymous exchange refuses it (and burns it).
        (await ExchangeAsync(browser, fragment["code"], verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await IdentifyExchangeAsync(owner, fragment["code"], verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (url, verifier) = await IdentifyStartAsync(owner);
        fragment = await CallbackAsync(browser, CallbackQuery(url, _provider.Authorize(url, new FakeIdentity())));
        var identified = await IdentifyExchangeAsync(owner, fragment["code"], verifier);
        identified.StatusCode.Should().Be(HttpStatusCode.OK);
        (await identified.Content.ReadFromJsonAsync<GoogleAccountIdentityResponse>()).Should().Be(
            new GoogleAccountIdentityResponse(FakeOidcProvider.Authority, FakeOidcProvider.OwnerSubject, "owner@example.com"));
        (await identified.Content.ReadAsStringAsync()).Should().NotContain("token");

        // Nothing was bound: the same account still cannot sign in until the operator configures the subject.
        (await SignInAsync(browser, new FakeIdentity())).Fragment.Should().Equal(new Dictionary<string, string> { ["error"] = "not_bound" });
    }

    [Fact]
    public async Task A_sign_in_code_cannot_be_redeemed_as_an_identify_code()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var owner = await PasswordClientAsync(host);
        using var browser = Anonymous(host);
        var result = await SignInAsync(browser, new FakeIdentity());

        (await IdentifyExchangeAsync(owner, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ExchangeAsync(browser, result.Fragment["code"], result.Verifier)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- modes ----

    [Fact]
    public async Task Auth_config_reports_the_enabled_methods_of_each_mode()
    {
        (await Client.GetFromJsonAsync<AuthConfigResponse>("/api/v1/auth/config")).Should().Be(new AuthConfigResponse(true, false));

        await using var transition = Host(ownerSubject: null);
        (await Anonymous(transition).GetFromJsonAsync<AuthConfigResponse>("/api/v1/auth/config")).Should().Be(new AuthConfigResponse(true, true));

        await using var googleOnly = Host(ownerSubject: FakeOidcProvider.OwnerSubject, mode: "GoogleOnly");
        (await Anonymous(googleOnly).GetFromJsonAsync<AuthConfigResponse>("/api/v1/auth/config")).Should().Be(new AuthConfigResponse(false, true));
    }

    [Fact]
    public async Task The_password_mode_has_no_google_sign_in_and_issues_password_tokens()
    {
        var start = await Client.PostAsJsonAsync("/api/v1/auth/google/start", new { returnUri = ReturnUri, codeChallenge = Challenge(NewVerifier()) });
        start.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(Fixture.Token);
        jwt.Claims.Single(c => c.Type == "amr").Value.Should().Be("pwd");
    }

    [Fact]
    public async Task Transition_accepts_the_password()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject);
        using var client = await PasswordClientAsync(host);

        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GoogleOnly_refuses_the_password_and_every_non_google_session_but_accepts_google()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject, mode: "GoogleOnly", passwordHash: "");
        using var client = Anonymous(host);

        (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(DevPassword))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A password session issued before the switch (same signing key) and a pre-#166 token without amr stop working.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", LegacyTokenWithoutAmr(host));
        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = null;
        var result = await SignInAsync(client, new FakeIdentity());
        var token = (await (await ExchangeAsync(client, result.Fragment["code"], result.Verifier)).Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GoogleOnly_in_production_starts_without_a_password_hash_and_fails_closed_without_google_settings()
    {
        await using (var configured = Host(ownerSubject: FakeOidcProvider.OwnerSubject, mode: "GoogleOnly", passwordHash: "", environment: "Production"))
        {
            (await Anonymous(configured).GetFromJsonAsync<AuthConfigResponse>("/api/v1/auth/config"))
                .Should().Be(new AuthConfigResponse(false, true));
        }

        await using var missing = Fixture.Factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Auth:Mode", "GoogleOnly");
            b.UseSetting("Auth:JwtSigningKey", "l3lhMwknGGQJTpaXbbU4uD5p6JGchlysyn2Owp6dll4=");
        });
        var start = () => missing.Services;
        start.Should().Throw<InvalidOperationException>().WithMessage("*Auth:Google:ClientId*");
    }

    [Fact]
    public async Task The_code_exchange_is_rate_limited()
    {
        await using var host = Host(ownerSubject: FakeOidcProvider.OwnerSubject, rateLimitPerMinute: 2);
        using var client = Anonymous(host);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await ExchangeAsync(client, "unknown-code", NewVerifier())).StatusCode);
        }

        statuses.Should().Equal(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_api_without_a_jwt_is_401_in_every_mode()
    {
        await using var googleOnly = Host(ownerSubject: FakeOidcProvider.OwnerSubject, mode: "GoogleOnly");
        (await Anonymous(googleOnly).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Client.GetAsync("/api/v1/operations")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- helpers ----

    private sealed record SignInResult(Dictionary<string, string> Fragment, string Verifier);

    private WebApplicationFactory<Program> Host(
        string? ownerSubject, string mode = "Transition", string? passwordHash = null, string? environment = null, int rateLimitPerMinute = 1000) =>
        Fixture.Factory.WithWebHostBuilder(builder =>
        {
            if (environment is not null)
            {
                builder.UseEnvironment(environment);
                builder.UseSetting("Auth:JwtSigningKey", "l3lhMwknGGQJTpaXbbU4uD5p6JGchlysyn2Owp6dll4=");
            }

            builder.UseSetting("Auth:Mode", mode);
            builder.UseSetting("Auth:Google:Authority", FakeOidcProvider.Authority);
            builder.UseSetting("Auth:Google:ClientId", FakeOidcProvider.ClientId);
            builder.UseSetting("Auth:Google:ClientSecret", FakeOidcProvider.ClientSecret);
            builder.UseSetting("Auth:Google:CallbackUri", CallbackUri);
            builder.UseSetting("Auth:Google:FrontendRedirectUris:0", ReturnUri);
            builder.UseSetting("Auth:Google:FrontendRedirectUris:1", "https://other-app.test/auth/callback");
            builder.UseSetting("Auth:Google:OwnerSubject", ownerSubject ?? string.Empty);
            builder.UseSetting("Auth:Google:RateLimitPerMinute", rateLimitPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (passwordHash is not null)
            {
                builder.UseSetting("Auth:PasswordHash", passwordHash);
            }

            builder.ConfigureTestServices(services =>
                services.AddHttpClient(GoogleOidcClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _provider));
        });

    private static HttpClient Anonymous(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpClient> PasswordClientAsync(WebApplicationFactory<Program> host)
    {
        var client = Anonymous(host);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(DevPassword));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<(string Url, string Verifier)> StartAsync(HttpClient client)
    {
        var verifier = NewVerifier();
        var response = await client.PostAsJsonAsync("/api/v1/auth/google/start", new { returnUri = ReturnUri, codeChallenge = Challenge(verifier) });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return ((await response.Content.ReadFromJsonAsync<GoogleSignInStartResponse>())!.AuthorizationUrl, verifier);
    }

    private static async Task<(string Url, string Verifier)> IdentifyStartAsync(HttpClient owner)
    {
        var verifier = NewVerifier();
        var response = await owner.PostAsJsonAsync("/api/v1/auth/google/identify/start", new { returnUri = ReturnUri, codeChallenge = Challenge(verifier) });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return ((await response.Content.ReadFromJsonAsync<GoogleSignInStartResponse>())!.AuthorizationUrl, verifier);
    }

    private static Task<HttpResponseMessage> IdentifyExchangeAsync(HttpClient owner, string code, string verifier) =>
        owner.PostAsJsonAsync("/api/v1/auth/google/identify/exchange", new { code, codeVerifier = verifier });

    private async Task<SignInResult> SignInAsync(HttpClient client, FakeIdentity identity)
    {
        var (url, verifier) = await StartAsync(client);
        var fragment = await CallbackAsync(client, CallbackQuery(url, _provider.Authorize(url, identity)));
        return new SignInResult(fragment, verifier);
    }

    private static string CallbackQuery(string authorizationUrl, string code)
    {
        var state = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query)["state"].ToString();
        return $"state={Uri.EscapeDataString(state)}&code={Uri.EscapeDataString(code)}";
    }

    /// <summary>Follows the provider's redirect to the backend callback; returns the fragment of the SPA redirect.</summary>
    private static async Task<Dictionary<string, string>> CallbackAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/v1/auth/google/callback?{query}");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith(ReturnUri + "#", "the callback only ever returns to an allowlisted URL");
        location.Should().NotContain("eyJ", "no JWT or provider token in the URL");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        return QueryHelpers.ParseQuery(location[(location.IndexOf('#') + 1)..]).ToDictionary(p => p.Key, p => p.Value.ToString());
    }

    private static Task<HttpResponseMessage> ExchangeAsync(HttpClient client, string code, string verifier) =>
        client.PostAsJsonAsync("/api/v1/auth/google/exchange", new { code, codeVerifier = verifier });

    /// <summary>A token as issued before #166: same key, issuer and subject, but no <c>amr</c>.</summary>
    private static string LegacyTokenWithoutAmr(WebApplicationFactory<Program> host)
    {
        var key = host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value.JwtSigningKey;
        var token = new JwtSecurityToken(
            issuer: "LupexWallet",
            audience: "LupexWallet",
            claims: [new System.Security.Claims.Claim(JwtRegisteredClaimNames.Sub, OwnerClaims.Subject)],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string NewVerifier() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private static string Challenge(string verifier) => FakeOidcProvider.S256(verifier);
}

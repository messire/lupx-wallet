using FluentAssertions;
using LupexWallet.Api.Auth;
using LupexWallet.Api.Auth.Google;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>ADR-0033 §2, §6: the sign-in configuration is checked fail-closed before the host starts.</summary>
public sealed class AuthConfigurationValidatorTests
{
    private static readonly (string, string?)[] ProductionGoogle =
    [
        ("Auth:JwtSigningKey", "key"),
        ("Auth:Google:ClientId", "client.apps.googleusercontent.com"),
        ("Auth:Google:ClientSecret", "secret"),
        ("Auth:Google:CallbackUri", "https://api.example.com/api/v1/auth/google/callback"),
        ("Auth:Google:FrontendRedirectUris:0", "https://app.example.com/auth/callback"),
        ("Auth:Google:OwnerSubject", "108000000000000000001"),
    ];

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2)))
            .Build();

    private static IReadOnlyList<string> Validate(bool development, params (string, string?)[] values) =>
        AuthConfigurationValidator.Validate(Config(values), development);

    [Fact]
    public void Development_defaults_are_the_password_mode_and_need_nothing() =>
        Validate(development: true).Should().BeEmpty();

    [Fact]
    public void Outside_development_the_password_mode_needs_the_hash_and_the_signing_key()
    {
        Validate(false).Should().HaveCount(2);
        Validate(false, ("Auth:PasswordHash", "h"), ("Auth:JwtSigningKey", "k")).Should().BeEmpty();
    }

    [Fact]
    public void An_unknown_mode_stops_the_start() =>
        Validate(true, ("Auth:Mode", "Everyone")).Should().ContainSingle().Which.Should().Contain("Auth:Mode");

    [Fact]
    public void GoogleOnly_outside_development_does_not_need_the_password_hash() =>
        Validate(false, [.. ProductionGoogle, ("Auth:Mode", "GoogleOnly")]).Should().BeEmpty();

    [Fact]
    public void Transition_outside_development_still_needs_the_password_hash() =>
        Validate(false, [.. ProductionGoogle, ("Auth:Mode", "Transition")])
            .Should().ContainSingle().Which.Should().Contain("PasswordHash");

    [Theory]
    [InlineData("Auth:Google:ClientId")]
    [InlineData("Auth:Google:ClientSecret")]
    [InlineData("Auth:Google:CallbackUri")]
    [InlineData("Auth:Google:FrontendRedirectUris:0")]
    public void Google_modes_need_every_google_setting(string missing) =>
        Validate(false, [.. ProductionGoogle.Where(v => v.Item1 != missing), ("Auth:Mode", "GoogleOnly")])
            .Should().NotBeEmpty();

    [Theory]
    [InlineData("Auth:Google:CallbackUri", "http://api.example.com/api/v1/auth/google/callback")]
    [InlineData("Auth:Google:FrontendRedirectUris:0", "http://app.example.com/auth/callback")]
    [InlineData("Auth:Google:FrontendRedirectUris:0", "https://app.example.com/auth/callback#x")]
    [InlineData("Auth:Google:FrontendRedirectUris:0", "/auth/callback")]
    [InlineData("Auth:Google:Authority", "http://fake-oidc.local")]
    [InlineData("Auth:Google:RequireHttpsMetadata", "false")]
    public void Outside_development_dev_stubs_are_refused(string key, string value) =>
        Validate(false, [.. ProductionGoogle.Where(v => v.Item1 != key), (key, value), ("Auth:Mode", "GoogleOnly")])
            .Should().NotBeEmpty();

    [Fact]
    public void Development_accepts_a_local_http_fake_provider() =>
        Validate(
                true,
                ("Auth:Mode", "Transition"),
                ("Auth:Google:Authority", "http://localhost:5999"),
                ("Auth:Google:RequireHttpsMetadata", "false"),
                ("Auth:Google:ClientId", "c"),
                ("Auth:Google:ClientSecret", "s"),
                ("Auth:Google:CallbackUri", "http://localhost:5086/api/v1/auth/google/callback"),
                ("Auth:Google:FrontendRedirectUris:0", "http://localhost:4200/auth/callback"))
            .Should().BeEmpty();

    [Fact]
    public void Pkce_s256_matches_rfc7636_appendix_b() =>
        GoogleSignInService.S256("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")
            .Should().Be("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");

    [Theory]
    [InlineData("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", true)]
    [InlineData("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-c", false)]
    [InlineData("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw+cM", false)]
    [InlineData(null, false)]
    public void Code_challenge_must_be_a_base64url_sha256(string? challenge, bool valid) =>
        GoogleSignInService.IsValidCodeChallenge(challenge).Should().Be(valid);

    [Fact]
    public void GoogleOnly_without_the_owner_subject_stops_the_start() =>
        Validate(false, [.. ProductionGoogle.Where(v => v.Item1 != "Auth:Google:OwnerSubject"), ("Auth:Mode", "GoogleOnly")])
            .Should().ContainSingle().Which.Should().Contain("OwnerSubject");

    [Fact]
    public void Transition_works_without_the_owner_subject_so_the_owner_can_identify_the_account_first() =>
        Validate(false, [.. ProductionGoogle.Where(v => v.Item1 != "Auth:Google:OwnerSubject"), ("Auth:Mode", "Transition"), ("Auth:PasswordHash", "h")])
            .Should().BeEmpty();
}

using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>ADR-0034 §2: global switch, known client, secret, per-client switch, expiry by both clocks, scopes.</summary>
public sealed class IntegrationCredentialValidatorTests
{
    private static readonly (string Token, string Hash) Credential = IntegrationToken.Generate("chatgpt");

    private static IntegrationCredentialResult Validate(
        string? token, bool enabled = true, IntegrationClientOptions? client = null, DateTimeOffset? applicationNow = null,
        params IntegrationClientOptions[] extra)
    {
        client ??= Client();
        var options = new IntegrationOptions { Enabled = enabled, Clients = [client, .. extra] };
        var monitor = Substitute.For<IOptionsMonitor<IntegrationOptions>>();
        monitor.CurrentValue.Returns(options);
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(applicationNow ?? DateTimeOffset.UtcNow);
        return new IntegrationCredentialValidator(monitor, clock).Validate(token);
    }

    private static IntegrationClientOptions Client(
        bool enabled = true, DateTimeOffset? expiresAt = null, string[]? scopes = null, string? hash = null, string id = "chatgpt") => new()
        {
            Id = id,
            Name = "WalletChatGPT",
            SecretSha256 = hash ?? Credential.Hash,
            Scopes = [.. scopes ?? [IntegrationScopes.Read]],
            ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddDays(30),
            Enabled = enabled,
        };

    [Fact]
    public void A_valid_credential_succeeds()
    {
        var result = Validate(Credential.Token);

        result.Succeeded.Should().BeTrue();
        result.Client!.Name.Should().Be("WalletChatGPT");
    }

    [Fact]
    public void Disabled_globally_fails_first() =>
        Validate(Credential.Token, enabled: false).Failure.Should().Be(IntegrationCredentialFailure.Disabled);

    [Fact]
    public void Malformed_fails() => Validate("lwi_x").Failure.Should().Be(IntegrationCredentialFailure.Malformed);

    [Fact]
    public void Unknown_client_fails() =>
        Validate(IntegrationToken.Generate("other").Token).Failure.Should().Be(IntegrationCredentialFailure.UnknownClient);

    [Fact]
    public void Duplicate_ids_are_a_configuration_error_and_fail() =>
        Validate(Credential.Token, client: Client(), extra: Client()).Failure.Should().Be(IntegrationCredentialFailure.UnknownClient);

    [Fact]
    public void Wrong_secret_fails() =>
        Validate("lwi_chatgpt_" + new string('A', 43)).Failure.Should().Be(IntegrationCredentialFailure.InvalidSecret);

    [Fact]
    public void Revoked_client_fails() =>
        Validate(Credential.Token, client: Client(enabled: false)).Failure.Should().Be(IntegrationCredentialFailure.ClientDisabled);

    [Fact]
    public void Expired_by_the_system_clock_fails() =>
        Validate(Credential.Token, client: Client(expiresAt: DateTimeOffset.UtcNow.AddSeconds(-1)))
            .Failure.Should().Be(IntegrationCredentialFailure.Expired);

    [Fact]
    public void Expired_by_the_application_clock_fails() =>
        Validate(Credential.Token, applicationNow: DateTimeOffset.UtcNow.AddDays(60))
            .Failure.Should().Be(IntegrationCredentialFailure.Expired);

    [Fact]
    public void A_clock_moved_back_does_not_revive_an_expired_credential() =>
        Validate(Credential.Token, client: Client(expiresAt: DateTimeOffset.UtcNow.AddSeconds(-1)), applicationNow: DateTimeOffset.UtcNow.AddYears(-1))
            .Failure.Should().Be(IntegrationCredentialFailure.Expired);

    [Fact]
    public void A_credential_without_expiry_fails()
    {
        var client = new IntegrationClientOptions
        {
            Id = "chatgpt", SecretSha256 = Credential.Hash, Scopes = [IntegrationScopes.Read], ExpiresAt = null,
        };

        Validate(Credential.Token, client: client).Failure.Should().Be(IntegrationCredentialFailure.Expired);
    }

    [Fact]
    public void A_credential_without_known_scopes_fails() =>
        Validate(Credential.Token, client: Client(scopes: ["admin", "owner"])).Failure.Should().Be(IntegrationCredentialFailure.NoScopes);
}

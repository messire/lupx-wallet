using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>ADR-0034 §2: token format lwi_&lt;id&gt;_&lt;secret&gt;, SHA-256 of the secret, constant-time comparison.</summary>
public sealed class IntegrationTokenTests
{
    [Fact]
    public void Generate_ProducesAParsableTokenWhoseSecretMatchesTheHash()
    {
        var (token, hash) = IntegrationToken.Generate("chatgpt-read");

        IntegrationToken.TryParse(token, out var id, out var secret).Should().BeTrue();
        id.Should().Be("chatgpt-read");
        secret!.Length.Should().BeGreaterThanOrEqualTo(43);
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        IntegrationToken.HashSecret(secret).Should().Be(hash);
        IntegrationToken.SecretMatches(secret, hash).Should().BeTrue();
        IntegrationToken.SecretMatches(secret, hash.ToUpperInvariant()).Should().BeTrue("hex is case-insensitive");
    }

    [Fact]
    public void Generate_IsRandom()
    {
        IntegrationToken.Generate("a").Token.Should().NotBe(IntegrationToken.Generate("a").Token);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer lwi_a_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("lwi_")]
    [InlineData("lwi_a")]
    [InlineData("lwi__AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("lwi_a_short")]
    [InlineData("lwi_a b_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("lwi_a_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.e30.x")]
    public void TryParse_RejectsMalformedTokens(string? token)
    {
        IntegrationToken.TryParse(token, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void TryParse_SplitsOnTheFirstUnderscore_SoTheSecretMayContainUnderscores()
    {
        var secret = "A_B-" + new string('C', 40);

        IntegrationToken.TryParse("lwi_client-1_" + secret, out var id, out var parsed).Should().BeTrue();
        id.Should().Be("client-1");
        parsed.Should().Be(secret);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-hex")]
    [InlineData("zz")]
    public void SecretMatches_IsFalseForAMalformedConfiguredHash(string configured)
    {
        IntegrationToken.SecretMatches(new string('A', 43), configured).Should().BeFalse();
    }

    [Fact]
    public void SecretMatches_IsFalseForAnotherSecret()
    {
        var hash = IntegrationToken.HashSecret(new string('A', 43));

        IntegrationToken.SecretMatches(new string('B', 43), hash).Should().BeFalse();
    }

    [Fact]
    public void Generate_RejectsAnInvalidClientId()
    {
        var act = () => IntegrationToken.Generate("bad_id");

        act.Should().Throw<ArgumentException>();
    }
}

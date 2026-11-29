using FluentAssertions;
using LupexWallet.Api;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>
/// Staging admits every Vercel Preview of the project by pattern (ADR-0008, «Окружения»), so the
/// pattern must not open the API to other Vercel projects or deeper subdomains.
/// </summary>
public sealed class CorsOriginMatcherTests
{
    private const string PreviewPattern = "https://lupx-wallet-*-khagens-projects-5a6f1c92.vercel.app";

    [Theory]
    [InlineData("https://lupx-wallet.vercel.app")]
    [InlineData("HTTPS://LUPX-WALLET.VERCEL.APP")]
    public void Exact_origin_is_allowed_ignoring_case(string origin)
    {
        var matcher = new CorsOriginMatcher(["https://lupx-wallet.vercel.app/"], []);

        matcher.IsAllowed(origin).Should().BeTrue();
    }

    [Theory]
    [InlineData("https://lupx-wallet-git-feature-x-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("https://lupx-wallet-abc123def-khagens-projects-5a6f1c92.vercel.app")]
    public void Preview_origin_matching_pattern_is_allowed(string origin)
    {
        var matcher = new CorsOriginMatcher([], [PreviewPattern]);

        matcher.IsAllowed(origin).Should().BeTrue();
    }

    [Theory]
    [InlineData("https://lupx-wallet--khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("https://evil.com/lupx-wallet-x-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("https://a.b-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("https://lupx-wallet-x.y-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("http://lupx-wallet-x-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("https://lupx-wallet-x-khagens-projects-5a6f1c92.vercel.app.evil.com")]
    [InlineData("https://other-project-khagens-projects-5a6f1c92.vercel.app")]
    [InlineData("")]
    public void Origin_outside_pattern_is_rejected(string origin)
    {
        var matcher = new CorsOriginMatcher(["https://lupx-wallet.vercel.app"], [PreviewPattern]);

        matcher.IsAllowed(origin).Should().BeFalse();
    }

    [Fact]
    public void Nothing_is_allowed_when_lists_are_empty()
    {
        var matcher = new CorsOriginMatcher([], []);

        matcher.IsAllowed("https://lupx-wallet.vercel.app").Should().BeFalse();
    }
}

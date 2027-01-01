using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>ADR-0034 §4: integration-only request limits.</summary>
public sealed class IntegrationRequestGuardsTests
{
    private static string? Validate(string operationId, string query)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(query);
        return IntegrationRequestGuards.Validate(context.Request, IntegrationAllowlist.Find(operationId)!);
    }

    [Theory]
    [InlineData("listOperations", "?dateFrom=2026-01-01&dateTo=2026-12-31")]
    [InlineData("listOperations", "?dateFrom=2024-01-01&dateTo=2024-12-31&limit=100&search=кофе")]
    [InlineData("listWallets", "")]
    [InlineData("listWallets", "?limit=1")]
    [InlineData("listTransfers", "?cursor=abc")]
    [InlineData("listOperations", "?dateFrom=2026-1-1&dateTo=2026-1-31")]
    public void Requests_within_the_limits_pass(string operationId, string query) =>
        Validate(operationId, query).Should().BeNull();

    [Theory]
    [InlineData("listOperations", "")]
    [InlineData("listOperations", "?dateFrom=2026-01-01")]
    [InlineData("listOperations", "?dateFrom=2025-01-01&dateTo=2026-01-02")]
    [InlineData("listWalletBalanceHistory", "?from=2020-01-01&to=2026-01-01")]
    [InlineData("listOperations", "?dateFrom=bad&dateTo=2026-01-01")]
    [InlineData("listOperations", "?dateFrom=1900-1-1&dateTo=2100-12-31")]
    [InlineData("listOperations", "?dateFrom=01/01/2000&dateTo=2026-01-01")]
    [InlineData("listOperations", "?dateFrom=2026-01-01&dateFrom=1900-01-01&dateTo=2026-01-31")]
    [InlineData("listWalletBalanceHistory", "?from=2000-1-1&to=2026-1-1")]
    [InlineData("listWallets", "?limit=101")]
    [InlineData("listWallets", "?limit=0")]
    [InlineData("listWallets", "?limit=-1")]
    [InlineData("listWallets", "?limit=abc")]
    [InlineData("listWallets", "?limit=1&limit=2")]
    [InlineData("listOperations", "?dateFrom=2026-01-01&dateTo=2026-01-02&search=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Requests_outside_the_limits_fail(string operationId, string query) =>
        Validate(operationId, query).Should().NotBeNull();

    [Fact]
    public void Too_many_wallets_and_a_too_long_query_fail()
    {
        var wallets = "?" + string.Join('&', Enumerable.Range(0, IntegrationRequestGuards.MaxWalletIds + 1).Select(_ => $"walletIds={Guid.NewGuid()}"));
        Validate("getFinancialPlan", wallets).Should().NotBeNull();
        Validate("listWallets", "?x=" + new string('a', IntegrationRequestGuards.MaxQueryStringLength)).Should().NotBeNull();
        Validate("listTransfers", "?cursor=" + new string('a', IntegrationRequestGuards.MaxCursorLength + 1)).Should().NotBeNull();
    }
}

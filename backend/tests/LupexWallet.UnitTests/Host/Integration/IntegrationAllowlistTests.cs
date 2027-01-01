using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>ADR-0034 §4: the allowlist is read-only, unique, scoped, and excludes owner/maintenance/mutating operations.</summary>
public sealed class IntegrationAllowlistTests
{
    [Fact]
    public void Every_operation_is_a_read_only_get_with_the_read_scope_and_unique()
    {
        IntegrationAllowlist.Operations.Should().OnlyContain(o => o.Method == HttpMethods.Get && o.Scope == IntegrationScopes.Read);
        IntegrationAllowlist.Operations.Select(o => o.OperationId).Should().OnlyHaveUniqueItems();
        IntegrationAllowlist.Operations.Should().OnlyContain(o => o.Route.StartsWith("/api/v1/", StringComparison.Ordinal));
    }

    [Fact]
    public void No_write_operation_is_listed_before_issue_168() =>
        IntegrationAllowlist.Operations.Should().NotContain(o => o.Scope == IntegrationScopes.Write);

    [Theory]
    [InlineData("login")]
    [InlineData("getProdCopyStatus")]
    [InlineData("copyFromProduction")]
    [InlineData("getUserSettings")]
    [InlineData("updateUserSettings")]
    [InlineData("listAuditEntries")]
    [InlineData("createOperation")]
    [InlineData("deleteOperation")]
    [InlineData("refreshExchangeRates")]
    [InlineData("setManualExchangeRate")]
    [InlineData("mergeOperationType")]
    [InlineData("listOperationDescriptionSuggestions")]
    [InlineData(null)]
    [InlineData("")]
    public void Owner_only_and_unknown_operations_are_not_listed(string? operationId) =>
        IntegrationAllowlist.Find(operationId).Should().BeNull();

    [Theory]
    [InlineData("listWallets")]
    [InlineData("getWalletBalance")]
    [InlineData("listOperations")]
    [InlineData("getDailyFinance")]
    [InlineData("getFinancialPlanMatrix")]
    [InlineData("getBudgetExecution")]
    [InlineData("getLoan")]
    [InlineData("listWalletReservations")]
    public void The_issue_read_slice_is_listed(string operationId) =>
        IntegrationAllowlist.Find(operationId).Should().NotBeNull();

    /// <summary>docs/api/openapi.yaml mirrors the allowlist (x-integration-scope) — the contract #169 maps its tools onto.</summary>
    [Fact]
    public void The_openapi_contract_marks_exactly_the_allowlisted_operations()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs inside the repository");
        var yaml = File.ReadAllText(Path.Combine(directory!.FullName, "docs", "api", "openapi.yaml"));
        var marked = System.Text.RegularExpressions.Regex
            .Matches(yaml, @"operationId: (?<id>\w+)\s*\n\s*x-integration-scope: (?<scope>[\w.]+)")
            .Select(m => (m.Groups["id"].Value, m.Groups["scope"].Value))
            .ToList();

        marked.Should().BeEquivalentTo(IntegrationAllowlist.Operations.Select(o => (o.OperationId, o.Scope)));
    }

    [Fact]
    public void Unbounded_lists_require_a_bounded_period()
    {
        IntegrationAllowlist.Find("listOperations")!.DateRange.Should().Be(new IntegrationDateRange("dateFrom", "dateTo", true, 366));
        IntegrationAllowlist.Find("listWalletBalanceHistory")!.DateRange!.MaxDays.Should().Be(IntegrationAllowlist.MaxRangeDays);
    }
}

using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// #125 (ADR-0027) through the real API and database: the explicit fund type (Goal/Debt; old funds Unclassified), no new Fund→Loan
/// links (the legacy one is kept by PATCH), the read-only start date, overdue of a debt, the reserve/return arithmetic of the issue
/// (reserve and repayment stay separate amounts), the dated reserve journal and the migration on a database with existing funds.
/// </summary>
public sealed class FundKindsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string FundsPrevious = "20261213140350_ReconciliationObligation";

    private async Task<HttpResponseMessage> PostFundAsync(object body) => await Client.PostAsJsonAsync("/api/v1/funds", body);

    private async Task<FundResponse> CreateAsync(Guid currencyId, string? kind, decimal target = 1000m, string? creditor = null, DateOnly? targetDate = null)
    {
        var response = await PostFundAsync(new { Name = "Фонд", TargetAmount = target.ToString(System.Globalization.CultureInfo.InvariantCulture), CurrencyId = currencyId, Kind = kind, CreditorName = creditor, TargetDate = targetDate });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<FundResponse>())!;
    }

    private Task<HttpResponseMessage> PatchAsync(Guid id, object body) => Client.PatchAsJsonAsync($"/api/v1/funds/{id}", body);

    private async Task MigrateFundsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FundsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    [Fact]
    public async Task Create_with_a_type_without_a_type_and_the_invalid_combinations()
    {
        await AuthenticateAsync();
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;

        (await CreateAsync(currency, "Goal")).Kind.Should().Be("Goal");
        var debt = await CreateAsync(currency, "debt", creditor: "Иван");
        (debt.Kind, debt.CreditorName, debt.InDebtQueue).Should().Be(("Debt", "Иван", true));
        (await CreateAsync(currency, null)).Kind.Should().Be("Unclassified", "a client of the old API sends no type");

        foreach (var body in new object[]
                 {
                     new { Name = "x", TargetAmount = "10", CurrencyId = currency, Kind = "Unclassified" },
                     new { Name = "x", TargetAmount = "10", CurrencyId = currency, Kind = "Loan" },
                     new { Name = "x", TargetAmount = "10", CurrencyId = currency, Kind = "Goal", CreditorName = "Иван" },
                 })
        {
            (await PostFundAsync(body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task List_is_filtered_by_type()
    {
        await AuthenticateAsync();
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;
        var goal = await CreateAsync(currency, "Goal");
        var debt = await CreateAsync(currency, "Debt");
        var old = await CreateAsync(currency, null);

        async Task<List<Guid>> IdsAsync(string kind) =>
            (await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/funds?kind={kind}")).GetProperty("data").EnumerateArray()
            .Select(f => f.GetProperty("id").GetGuid()).ToList();

        (await IdsAsync("Goal")).Should().Equal(goal.Id);
        (await IdsAsync("Debt")).Should().Equal(debt.Id);
        (await IdsAsync("Unclassified")).Should().Equal(old.Id);
        (await Client.GetAsync("/api/v1/funds?kind=Loan")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Start_date_is_read_only_the_creation_business_date()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;

        var response = await PostFundAsync(new { Name = "x", TargetAmount = "10", CurrencyId = currency, Kind = "Goal", StartDate = new DateOnly(2020, 1, 1) });
        var fund = (await response.Content.ReadFromJsonAsync<FundResponse>())!;
        fund.StartDate.Should().Be(new DateOnly(2026, 12, 16));

        var patched = await (await PatchAsync(fund.Id, new { Name = "x", TargetAmount = "10", CurrencyId = currency, StartDate = new DateOnly(2021, 1, 1) }))
            .ReadAsync<FundResponse>();
        (patched.StartDate, patched.Kind).Should().Be(((DateOnly?)new DateOnly(2026, 12, 16), "Goal"), "PATCH keeps the start date and an omitted type");
    }

    [Fact]
    public async Task Legacy_loan_link_is_kept_by_patch_and_a_new_or_another_link_is_rejected()
    {
        await AuthenticateAsync();
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, currency, 500m);
        var other = await Client.CreateLoanAsync(creditor.Id, currency, 300m);

        (await PostFundAsync(new { Name = "x", TargetAmount = "10", CurrencyId = currency, LinkedLoanId = loan.Id }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var legacy = await Fixture.CreateLegacyLoanFundAsync(Client, currency, 1000m, loan.Id);
        legacy.Kind.Should().Be("Unclassified");

        var omitted = await (await PatchAsync(legacy.Id, new { Name = "Новое", TargetAmount = "1000", CurrencyId = currency })).ReadAsync<FundResponse>();
        omitted.LinkedLoanId.Should().Be(loan.Id, "an omitted link never drops the legacy one");
        var same = await (await PatchAsync(legacy.Id, new { Name = "Новое", TargetAmount = "1000", CurrencyId = currency, LinkedLoanId = loan.Id })).ReadAsync<FundResponse>();
        same.LinkedLoanId.Should().Be(loan.Id);
        (await PatchAsync(legacy.Id, new { Name = "Новое", TargetAmount = "1000", CurrencyId = currency, LinkedLoanId = other.Id }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PatchAsync(legacy.Id, new { Name = "Новое", TargetAmount = "1000", CurrencyId = currency, Kind = "Debt" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a loan-linked fund is never a private debt");

        var goal = await (await PatchAsync(legacy.Id, new { Name = "Новое", TargetAmount = "1000", CurrencyId = currency, Kind = "Goal" })).ReadAsync<FundResponse>();
        (goal.Kind, goal.LinkedLoanId, goal.InDebtQueue).Should().Be(("Goal", (Guid?)loan.Id, false));

        var plain = await CreateAsync(currency, "Debt");
        (await PatchAsync(plain.Id, new { Name = "x", TargetAmount = "10", CurrencyId = currency, Kind = "Debt", LinkedLoanId = loan.Id }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unclassified_fund_gets_a_type_and_cannot_go_back()
    {
        await AuthenticateAsync();
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;
        var fund = await CreateAsync(currency, null, creditor: "Иван");

        var debt = await (await PatchAsync(fund.Id, new { Name = "Фонд", TargetAmount = "1000", CurrencyId = currency, Kind = "Debt", CreditorName = "Иван" }))
            .ReadAsync<FundResponse>();
        debt.Kind.Should().Be("Debt");
        (await PatchAsync(fund.Id, new { Name = "Фонд", TargetAmount = "1000", CurrencyId = currency, Kind = "Unclassified" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // The explicit choice is audited (field Kind, before → after).
        using var audit = System.Text.Json.JsonDocument.Parse(await Client.GetStringAsync($"/api/v1/audit-entries?entityType=Fund&entityId={fund.Id}&limit=100"));
        audit.RootElement.GetProperty("data").EnumerateArray()
            .Where(e => e.GetProperty("action").GetString() == "Updated")
            .SelectMany(e => e.GetProperty("changes").EnumerateArray())
            .Should().Contain(c => c.GetProperty("field").GetString() == "Kind" && c.GetProperty("oldValue").GetString() == "Unclassified"
                                   && c.GetProperty("newValue").GetString() == "Debt");
    }

    [Fact]
    public async Task A_debt_past_its_return_date_with_a_remaining_amount_is_overdue_a_goal_never()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var currency = (await Client.CreateCurrencyAsync("USD")).Id;

        var created = await CreateAsync(currency, "Debt", targetDate: new DateOnly(2026, 12, 20));
        created.IsOverdue.Should().BeFalse();
        await CreateAsync(currency, "Goal", targetDate: new DateOnly(2026, 12, 20));

        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
        var funds = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/funds");
        var items = funds.GetProperty("data").EnumerateArray().ToList();
        items.Single(f => f.GetProperty("kind").GetString() == "Debt").GetProperty("isOverdue").GetBoolean().Should().BeTrue();
        items.Single(f => f.GetProperty("kind").GetString() == "Goal").GetProperty("isOverdue").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Debt_1000_reserve_500_and_repay_100_from_the_same_account_leaves_900_to_return_400_reserved_500_to_provide()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 2000m);
        var type = await Client.CreateOperationTypeIdAsync("Expense", "Возврат долга");
        var debt = await CreateAsync(wallet.CurrencyId, "Debt", creditor: "Иван");

        await Client.ReserveFundAsync(debt.Id, wallet.Id, 500m);
        var after = await (await Client.SpendAsync(debt.Id, wallet.Id, type, 100m)).ReadAsync<FundResponse>();

        (after.Remaining.Value(), after.Reserved.Value(), after.ToReserve.Value(), after.Spent.Value())
            .Should().Be((900m, 400m, 500m, 100m), "the reserve and the repayment stay separate amounts");
    }

    [Fact]
    public async Task Debt_1000_reserve_400_and_repay_100_from_another_account_keeps_the_reserve_400_and_500_to_provide()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 2000m, name: "A");
        var other = await Client.CreateWalletAsync(initialBalanceAmount: 2000m, name: "B", currencyId: wallet.CurrencyId);
        var type = await Client.CreateOperationTypeIdAsync("Expense", "Возврат долга");
        var debt = await CreateAsync(wallet.CurrencyId, "Debt");

        await Client.ReserveFundAsync(debt.Id, wallet.Id, 400m);
        var after = await (await Client.SpendAsync(debt.Id, other.Id, type, 100m)).ReadAsync<FundResponse>();

        (after.Remaining.Value(), after.Reserved.Value(), after.ToReserve.Value()).Should().Be((900m, 400m, 500m));
    }

    [Fact]
    public async Task Reserve_and_release_are_journaled_with_the_business_date()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var debt = await CreateAsync(wallet.CurrencyId, "Debt");

        await Client.ReserveFundAsync(debt.Id, wallet.Id, 300m);
        var account = await Client.SingleAccountIdAsync(wallet.Id);
        (await Client.PostAsJsonAsync($"/api/v1/funds/{debt.Id}/release", new { AccountId = account, Amount = "100" })).EnsureSuccessStatusCode();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync(
            "SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f AND business_date = DATE '2026-12-16' AND amount = 300 AND reason = 'Reserve:Manual'",
            ("f", debt.Id))).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f AND amount = -100 AND reason = 'Release:Manual'",
            ("f", debt.Id))).Should().Be(1);
    }

    [Fact]
    public async Task Migration_on_existing_funds_makes_them_unclassified_keeps_links_and_reserves_Down_refuses_with_a_chosen_type()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m);
        var plain = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Отпуск");
        var withCreditor = await Client.CreateFundAsync(wallet.CurrencyId, 300m, name: "Долг Ивану", creditorName: "Иван");
        var linked = await Fixture.CreateLegacyLoanFundAsync(Client, wallet.CurrencyId, 1000m, loan.Id);
        await Client.ReserveFundAsync(plain.Id, wallet.Id, 200m);

        // The database as before #125, with these funds in it; then the migration.
        await MigrateFundsAsync(FundsPrevious);
        await MigrateFundsAsync();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM funds.funds WHERE kind = 'Unclassified' AND reserve_journal_from = CURRENT_DATE"))
            .Should().Be(3, "a type is never guessed from the name, the creditor or a loan link");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_reserve_entries")).Should().Be(0, "the earlier reserves have no date");
        var reloaded = await Client.GetFundAsync(linked.Id);
        (reloaded.Kind, reloaded.LinkedLoanId, reloaded.InDebtQueue).Should().Be(("Unclassified", (Guid?)loan.Id, false));
        (await Client.GetFundAsync(plain.Id)).Reserved.Value().Should().Be(200m);
        (await Client.GetFundAsync(withCreditor.Id)).CreditorName.Should().Be("Иван");

        (await PatchAsync(withCreditor.Id, new { Name = "Долг Ивану", TargetAmount = "300", CurrencyId = wallet.CurrencyId, Kind = "Debt", CreditorName = "Иван" }))
            .EnsureSuccessStatusCode();
        Exception? thrown = null;
        try
        {
            await MigrateFundsAsync(FundsPrevious);
        }
        catch (Exception e)
        {
            thrown = e;
        }
        finally
        {
            await MigrateFundsAsync();
        }

        thrown.Should().NotBeNull();
        thrown!.ToString().Should().Contain("FundKindAndReserveJournal cannot be reverted");
        (await connection.CountAsync("SELECT count(*) FROM funds.funds WHERE kind = 'Debt'")).Should().Be(1, "nothing was lost");
    }
}

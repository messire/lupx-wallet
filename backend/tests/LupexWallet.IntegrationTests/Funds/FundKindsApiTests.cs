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

    /// <summary>
    /// Critic N3: a user zone whose date differs from the UTC date right now (UTC−11 before 11:00 UTC, UTC+14 after) — the migration must
    /// date the journal start by the business date of that zone, not by the date of the database server.
    /// </summary>
    private static readonly string FarZone = DateTime.UtcNow.Hour < 11 ? "Pacific/Pago_Pago" : "Pacific/Kiritimati";

    private static DateOnly BusinessToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(FarZone)).DateTime);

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

    /// <summary>
    /// #125 DoD: partial returns of a debt (one from another currency), the cancel (soft delete) of a return, a release (снятие) and
    /// a type change after the history — the reserve and the repayment stay separate, nothing is counted twice, the facts stay.
    /// </summary>
    [Fact]
    public async Task Debt_partial_returns_in_two_currencies_cancel_release_and_a_type_change_keep_the_amounts_separate()
    {
        await AuthenticateAsync();
        var world = await LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        // EUR→USD 1.25 exactly (the latest quote and the quote of today: the spending is valued as of its date).
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.25m);
        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.8m);
        await world.SetHistoricalRateAsync(world.Eur, world.Usd, FundsTestHelpers.Today, 1.25m);
        await world.SetHistoricalRateAsync(world.Usd, world.Eur, FundsTestHelpers.Today, 0.8m);
        var usdWallet = await Client.CreateWalletAsync(initialBalanceAmount: 2000m, name: "USD", currencyId: world.Usd);
        var eurWallet = await Client.CreateWalletAsync(initialBalanceAmount: 2000m, name: "EUR", currencyId: world.Eur);
        var debt = await CreateAsync(world.Usd, "Debt", creditor: "Иван");

        await Client.ReserveFundAsync(debt.Id, usdWallet.Id, 400m);
        var first = await (await Client.SpendAsync(debt.Id, usdWallet.Id, world.ExpenseTypeId, 100m)).ReadAsync<FundResponse>();
        (first.Spent.Value(), first.Remaining.Value(), first.Reserved.Value(), first.ToReserve.Value()).Should().Be((100m, 900m, 300m, 600m));

        var second = await (await Client.PostAsJsonAsync($"/api/v1/funds/{debt.Id}/spendings", new
        {
            WalletId = eurWallet.Id, OperationTypeId = world.ExpenseTypeId, Amount = "80", SpendingDate = FundsTestHelpers.Today, CurrencyId = world.Eur,
        })).ReadAsync<FundResponse>();
        (second.Spent.Value(), second.Remaining.Value(), second.Reserved.Value(), second.ToReserve.Value())
            .Should().Be((200m, 800m, 300m, 500m), "80 EUR = 100 USD returned; no reserve on the EUR wallet, so nothing is released there");

        var usdReturn = first.Spendings.Single().OperationId;
        (await Client.DeleteAsync($"/api/v1/operations/{usdReturn}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var cancelled = await Client.GetFundAsync(debt.Id);
        (cancelled.Spent.Value(), cancelled.Remaining.Value(), cancelled.Reserved.Value(), cancelled.ToReserve.Value())
            .Should().Be((100m, 900m, 400m, 500m), "a cancelled return no longer counts and gives its released reserve back");

        var account = await Client.SingleAccountIdAsync(usdWallet.Id);
        (await Client.PostAsJsonAsync($"/api/v1/funds/{debt.Id}/release", new { AccountId = account, Amount = "100" })).EnsureSuccessStatusCode();
        var released = await Client.GetFundAsync(debt.Id);
        (released.Spent.Value(), released.Remaining.Value(), released.Reserved.Value(), released.ToReserve.Value())
            .Should().Be((100m, 900m, 300m, 600m), "a release is not a return");

        var goal = await (await PatchAsync(debt.Id, new { Name = "Фонд", TargetAmount = "1000", CurrencyId = world.Usd, Kind = "Goal" })).ReadAsync<FundResponse>();
        (goal.Kind, goal.InDebtQueue, goal.Spent.Value(), goal.Reserved.Value(), goal.Spendings.Count(s => s.IsCounted))
            .Should().Be(("Goal", false, 100m, 300m, 1), "a type change keeps every money fact as it was");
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
        var expense = await Client.CreateOperationTypeIdAsync("Expense", "Расход фонда");
        (await Client.SpendAsync(plain.Id, wallet.Id, expense, 50m)).EnsureSuccessStatusCode();
        // A saved plan that links the funds by their own schedule (the legacy «Fund» entry of #116).
        var planResponse = await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "До #125", From = FundsTestHelpers.Today.AddDays(1 - FundsTestHelpers.Today.Day), To = FundsTestHelpers.Today.AddDays(1 - FundsTestHelpers.Today.Day).AddMonths(2).AddDays(-1),
            CurrencyId = wallet.CurrencyId, Scope = "SpendableIncluded",
        });
        planResponse.StatusCode.Should().Be(HttpStatusCode.Created, await planResponse.Content.ReadAsStringAsync());
        var plan = (await planResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).Clone();
        var planId = plan.GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/financial-plans/{planId}/template", new
        {
            Version = plan.GetProperty("version").GetInt32(),
            Entries = new object[] { new { Kind = "Fund", SourceId = plain.Id }, new { Kind = "Fund", SourceId = linked.Id } },
        })).EnsureSuccessStatusCode();

        // The database as before #125, with these funds, reserves, a fund expense and the plan in it (no journal existed then: its lines of
        // the arrange are removed — with a line Down refuses, critic N7); then the migration.
        await using (var arrange = await Fixture.OpenConnectionAsync())
        await using (var clear = arrange.CreateCommand())
        {
            clear.CommandText = "DELETE FROM funds.fund_reserve_entries";
            await clear.ExecuteNonQueryAsync();
        }

        (await Client.PatchAsJsonAsync("/api/v1/settings", new { TimeZoneId = FarZone })).EnsureSuccessStatusCode();
        await MigrateFundsAsync(FundsPrevious);
        await MigrateFundsAsync();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM funds.funds WHERE kind = 'Unclassified' AND reserve_journal_from = @today", ("today", BusinessToday())))
            .Should().Be(3, "a type is never guessed from the name, the creditor or a loan link; the journal starts on the business date (critic N3)");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_spendings WHERE fund_kind = 'Unclassified'"))
            .Should().Be(1, "a spending recorded before the types keeps no type (critic C2)");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_reserve_entries")).Should().Be(0, "the earlier reserves have no date");
        var reloaded = await Client.GetFundAsync(linked.Id);
        (reloaded.Kind, reloaded.LinkedLoanId, reloaded.InDebtQueue).Should().Be(("Unclassified", (Guid?)loan.Id, false));
        var plainAfter = await Client.GetFundAsync(plain.Id);
        (plainAfter.Reserved.Value(), plainAfter.Spent.Value(), plainAfter.Spendings.Count(s => s.IsCounted))
            .Should().Be((150m, 50m, 1), "the reserve, the fund expense and its release are kept");
        var planAfter = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/financial-plans/{planId}");
        planAfter.GetProperty("template").EnumerateArray().Select(e => (e.GetProperty("kind").GetString(), e.GetProperty("sourceId").GetGuid()))
            .Should().Equal(("Fund", plain.Id), ("Fund", linked.Id));
        (await Client.GetAsync($"/api/v1/reporting/financial-plans/{planId}/matrix")).StatusCode.Should().Be(HttpStatusCode.OK, "the saved plan still reads");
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

    /// <summary>
    /// Critic N7: like AddOperationDescription, Down refuses while there is data it would lose — here a dated line of the reserve journal
    /// of a fund without a chosen type (earlier the journal was dropped silently); nothing is changed.
    /// </summary>
    [Fact]
    public async Task Down_refuses_while_the_reserve_journal_has_a_line_and_loses_nothing()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Без типа");
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 100m);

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
        thrown!.ToString().Should().Contain("the dated reserve journal would be lost");
        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f", ("f", fund.Id))).Should().Be(1);
    }

    /// <summary>
    /// Critic M8: PATCH keeps what is absent — a debt with priority 50, a Fixed schedule, a return date and a creditor, patched with only
    /// name/target/currency, keeps all four; an explicit null clears the field (priority null — 0, strategy null — Manual).
    /// </summary>
    [Fact]
    public async Task Patch_keeps_absent_fields_and_clears_explicit_nulls()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var currency = wallet.CurrencyId;
        var created = await PostFundAsync(new
        {
            Name = "Ивану", TargetAmount = "1000", CurrencyId = currency, Kind = "Debt", CreditorName = "Иван", Priority = 50,
            TargetDate = new DateOnly(2027, 6, 30), Strategy = "Fixed",
            Contribution = new { WalletId = wallet.Id, CurrencyId = currency, Day = 10, Amount = "50" },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var id = (await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();

        async Task<System.Text.Json.JsonElement> PatchOkAsync(object body)
        {
            var response = await PatchAsync(id, body);
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).Clone();
        }

        var kept = await PatchOkAsync(new { Name = "Ивану Петровичу", TargetAmount = "900", CurrencyId = currency });
        kept.GetProperty("name").GetString().Should().Be("Ивану Петровичу");
        kept.GetProperty("priority").GetInt32().Should().Be(50, "an absent priority is kept — the debt stays in its queue place");
        kept.GetProperty("strategy").GetString().Should().Be("Fixed", "an absent strategy keeps the schedule");
        kept.GetProperty("contribution").GetProperty("day").GetInt32().Should().Be(10);
        kept.GetProperty("contribution").GetProperty("amount").GetProperty("amount").GetString().Should().Be("50");
        kept.GetProperty("targetDate").GetString().Should().Be("2027-06-30", "an absent return date is kept");
        kept.GetProperty("creditorName").GetString().Should().Be("Иван", "an absent creditor is kept");

        var cleared = await PatchOkAsync(new
        {
            Name = "Ивану", TargetAmount = "900", CurrencyId = currency, Priority = (int?)null, TargetDate = (DateOnly?)null,
            CreditorName = (string?)null, Strategy = (string?)null,
        });
        cleared.GetProperty("priority").GetInt32().Should().Be(0);
        cleared.GetProperty("targetDate").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        cleared.GetProperty("creditorName").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        cleared.GetProperty("strategy").GetString().Should().Be("Manual");
        (await PatchAsync(id, new { Name = "Ивану", TargetAmount = "900", CurrencyId = currency, Priority = "много" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a wrong type is still a 400");
    }
}

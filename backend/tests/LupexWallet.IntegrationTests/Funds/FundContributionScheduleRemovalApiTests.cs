using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// #139 (ADR-0020 §4, ADR-0025 §2, ADR-0027 §4 — с поправками): у фонда больше нет своих графиков взносов (стратегий, планов
/// резервирования, исполнения/сверки/отмены остатка). Приёмка: (1) существующая база с исполненными и частично исполненными взносами,
/// планом резервирования и стратегией — реальные резервы, свободные деньги и исторический факт не меняются, будущих начислений по
/// старым графикам нет; (2) план «Велосипед» 100 USD и ручной резерв 40 — факт 40, остаток 60, повторное чтение и перенос резерва
/// между счетами факт не удваивают; (3) фонд без плана — создать, зарезервировать, освободить; удалённые маршруты — 404.
/// Сегодня 20.12.2026, основной кошелёк 10 000 USD.
/// </summary>
public sealed class FundContributionScheduleRemovalApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private sealed record Setup(Guid Usd, Guid WalletId, Guid AccountId, Guid SecondWalletId, Guid SecondAccountId);

    private async Task<Setup> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10000m, AccountingStart, "Основной", currencyId: usd);
        var second = await Client.CreateWalletAsync(1000m, AccountingStart, "Карта", currencyId: usd);
        return new Setup(usd, wallet.Id, await Client.SingleAccountIdAsync(wallet.Id), second.Id, await Client.SingleAccountIdAsync(second.Id));
    }

    private static decimal? Amount(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Object => decimal.Parse(value.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture),
        _ => decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture),
    };

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<Guid> FundAsync(Setup setup, string name, decimal target = 1000m)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = name, TargetAmount = target.ToString(CultureInfo.InvariantCulture), CurrencyId = setup.Usd, Kind = "Goal",
        });
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> MoveAsync(Guid fund, string action, Guid account, decimal amount) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fund}/{action}", new { AccountId = account, Amount = amount.ToString(CultureInfo.InvariantCulture) });

    private async Task<Guid> PlanAsync(Setup setup, DateOnly from, DateOnly to, params object[] entries)
    {
        var plan = await ReadAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = $"План {Guid.NewGuid():N}"[..20], From = from, To = to, CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        var updated = await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{plan.GetProperty("id").GetGuid()}/template", new
        {
            Version = plan.GetProperty("version").GetInt32(), Entries = entries,
        }), HttpStatusCode.OK);
        return updated.GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> MatrixAsync(Guid plan)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{plan}/matrix"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private static JsonElement Cell(JsonElement matrix, string month, Guid sourceId) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month)
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId).GetProperty("amounts");

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Brings a fund to the shape the data of a database before #139 has: a Fixed strategy of 100 on the 15th from the main account
    /// (schedule id = the fund id), the reserve journal complete from 01.12 (#126); the 15.11 occurrence executed 40 of 100 before the
    /// journal (the allocation holds it, no journal line), the 15.12 occurrence executed in full after it (the journal line of the reserve
    /// becomes a legacy execution line); a monthly reserve plan of 50 from 25.12 and the records of both executions.
    /// </summary>
    private async Task MakeLegacyAsync(Setup setup, Guid fund)
    {
        await SqlAsync($"""
            UPDATE funds.funds SET strategy = 'Fixed', contribution_wallet_id = '{setup.WalletId}', contribution_currency_id = '{setup.Usd}',
                contribution_day = 15, contribution_amount = 100, contribution_start_date = DATE '2026-10-01', schedule_revision = 1,
                schedule_effective_from = DATE '2026-10-01', reserve_journal_from = DATE '2026-12-01'
            WHERE id = '{fund}';
            UPDATE funds.fund_reserve_entries SET reason = 'Reserve:Contribution', business_date = DATE '2026-12-15' WHERE fund_id = '{fund}';
            UPDATE funds.fund_allocations SET amount = amount + 40, initial_amount = initial_amount + 40
            WHERE fund_id = '{fund}' AND account_id = '{setup.AccountId}';
            INSERT INTO funds.fund_contribution_executions
                (id, fund_id, schedule_id, schedule_kind, revision, original_date, account_id, currency_id, planned_amount, executed_amount,
                 reconciled_amount, is_reconciliation, awaits_reconciliation, remainder_cancelled, created_at, updated_at)
            VALUES
                ('{Guid.NewGuid()}', '{fund}', '{fund}', 'Strategy', 1, DATE '2026-11-15', '{setup.AccountId}', '{setup.Usd}', 100, 40,
                 0, false, false, false, TIMESTAMPTZ '2026-11-15T10:00:00Z', TIMESTAMPTZ '2026-11-15T10:00:00Z'),
                ('{Guid.NewGuid()}', '{fund}', '{fund}', 'Strategy', 1, DATE '2026-12-15', '{setup.AccountId}', '{setup.Usd}', 100, 100,
                 0, false, false, false, TIMESTAMPTZ '2026-12-15T10:00:00Z', TIMESTAMPTZ '2026-12-15T10:00:00Z');
            INSERT INTO funds.fund_reserve_plans
                (id, fund_id, account_id, currency_id, amount, frequency, start_date, end_date, revision, effective_from, tracking_start,
                 reconcile_on_tracking_start, created_at, updated_at)
            VALUES ('{Guid.NewGuid()}', '{fund}', '{setup.AccountId}', '{setup.Usd}', 50, 'Monthly', DATE '2026-12-25', NULL, 1,
                    DATE '2026-12-01', DATE '2026-12-01', false, TIMESTAMPTZ '2026-12-01T10:00:00Z', TIMESTAMPTZ '2026-12-01T10:00:00Z');
            """);
    }

    [Fact]
    public async Task Legacy_executed_and_partial_contributions_keep_the_reserves_free_money_and_history_and_old_schedules_accrue_nothing()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Отпуск");
        (await MoveAsync(fund, "reserve", setup.AccountId, 100m)).EnsureSuccessStatusCode();
        await MakeLegacyAsync(setup, fund);
        // The plan with the legacy «Fund» link exists since November (a template change never reaches a closed month).
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 10, 10, 0, 0, TimeSpan.Zero));
        var plan = await PlanAsync(setup, new DateOnly(2026, 11, 1), new DateOnly(2027, 1, 31), new { Kind = "Fund", SourceId = fund });
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));

        // Real reserves: 40 (before the journal) + 100 (15.12) — kept as they are; the fund carries no schedule any more.
        var view = await ReadAsync(await Client.GetAsync($"/api/v1/funds/{fund}"), HttpStatusCode.OK);
        Amount(view.GetProperty("reserved")).Should().Be(140m);
        view.TryGetProperty("strategy", out _).Should().BeFalse();
        view.TryGetProperty("nextContribution", out _).Should().BeFalse();

        // Free money and the forecast: no accrual from the Fixed strategy (15.01) or the reserve plan (25.12, 25.01).
        var daily = await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
        Amount(daily.GetProperty("balances").GetProperty("reserved")).Should().Be(140m);
        Amount(daily.GetProperty("freeEnd")).Should().Be(11000m - 140m, "both wallets 11 000 minus the real reserves");
        var forecast = await ReadAsync(
            await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded&from=2026-12-01&to=2027-01-31"), HttpStatusCode.OK);
        FinancialPlanContract.Create().Validate(forecast);
        forecast.GetProperty("reserves").GetProperty("plannedReserves").GetArrayLength().Should().Be(0);
        Amount(forecast.GetProperty("totals").GetProperty("balances").GetProperty("reservedEnd")).Should().Be(140m);
        Amount(forecast.GetProperty("totals").GetProperty("balances").GetProperty("freeEnd")).Should().Be(11000m - 140m);

        // Historical facts: November — 40 of 100 (executed before the journal, dated by its occurrence); December — 100, once.
        var matrix = await MatrixAsync(plan);
        var november = Cell(matrix, "2026-11", fund);
        (Amount(november.GetProperty("planned")), Amount(november.GetProperty("actual")), Amount(november.GetProperty("deviation")))
            .Should().Be((100m, 40m, -60m));
        var december = Cell(matrix, "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual"))).Should().Be((100m, 100m));
        Amount(december.GetProperty("forecast")).Should().Be(100m, "the remainder of nothing is planned and nothing is counted twice");
        var january = Cell(matrix, "2027-01", fund);
        Amount(january.GetProperty("planned")).Should().BeNull("no own schedule: the January contribution of the old schedule is gone");
        january.GetProperty("unavailable").GetProperty("planned").GetString().Should().Be("NoPlannedAmount");
        Amount(january.GetProperty("forecast")).Should().Be(0m);
    }

    [Fact]
    public async Task Bicycle_plan_100_with_a_manual_reserve_40_shows_fact_40_and_60_left_even_after_a_reload_and_a_move_between_accounts()
    {
        var setup = await ArrangeAsync();
        var bicycle = await FundAsync(setup, "Велосипед", 300m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            new { Kind = "GoalSaving", SourceId = bicycle, Amount = "100", CurrencyId = setup.Usd });
        (await MoveAsync(bicycle, "reserve", setup.AccountId, 40m)).EnsureSuccessStatusCode();

        async Task<(decimal? Actual, decimal? Remaining)> FactAsync()
        {
            var cell = Cell(await MatrixAsync(plan), "2026-12", bicycle);
            return (Amount(cell.GetProperty("actual")), Amount(cell.GetProperty("remaining")));
        }

        (await FactAsync()).Should().Be(((decimal?)40m, (decimal?)60m));
        (await FactAsync()).Should().Be(((decimal?)40m, (decimal?)60m), "a reload counts nothing twice");

        // The reserve is moved to the card: released on the main account, reserved on the card — not a new contribution.
        (await MoveAsync(bicycle, "release", setup.AccountId, 40m)).EnsureSuccessStatusCode();
        (await MoveAsync(bicycle, "reserve", setup.SecondAccountId, 40m)).EnsureSuccessStatusCode();
        (await FactAsync()).Should().Be(((decimal?)40m, (decimal?)60m), "a move between accounts is not a new contribution");
        Amount((await ReadAsync(await Client.GetAsync($"/api/v1/funds/{bicycle}"), HttpStatusCode.OK)).GetProperty("reserved")).Should().Be(40m);
    }

    [Fact]
    public async Task Fund_without_a_plan_is_created_reserved_and_released_and_the_removed_routes_are_404()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Подушка");
        (await MoveAsync(fund, "reserve", setup.AccountId, 40m)).EnsureSuccessStatusCode();
        (await MoveAsync(fund, "release", setup.AccountId, 15m)).EnsureSuccessStatusCode();
        Amount((await ReadAsync(await Client.GetAsync($"/api/v1/funds/{fund}"), HttpStatusCode.OK)).GetProperty("reserved")).Should().Be(25m);
        var daily = await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
        Amount(daily.GetProperty("balances").GetProperty("reserved")).Should().Be(25m);

        var key = new { ScheduleId = fund, Revision = 1, OriginalDate = "2026-12-15", ExecutedAmount = "10" };
        foreach (var response in new[]
                 {
                     await Client.GetAsync($"/api/v1/funds/{fund}/reserve-plans"),
                     await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/reserve-plans", new { AccountId = setup.AccountId, Amount = "10", Frequency = "Once", StartDate = "2026-12-25" }),
                     await Client.GetAsync("/api/v1/funds/contribution-executions"),
                     await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/execute", key),
                     await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/reconcile", key),
                     await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/cancel-remainder", key),
                     await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/restore-remainder", key),
                     await Client.GetAsync("/api/v1/reporting/fund-contributions"),
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, response.RequestMessage!.RequestUri!.ToString());
        }

        Amount((await ReadAsync(await Client.GetAsync($"/api/v1/funds/{fund}"), HttpStatusCode.OK)).GetProperty("reserved")).Should().Be(25m);
    }

    [Fact]
    public async Task The_target_date_of_a_fund_with_the_legacy_Deadline_strategy_can_be_cleared()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Отпуск");
        await SqlAsync($"""
            UPDATE funds.funds SET strategy = 'Deadline', target_date = DATE '2027-06-30', contribution_wallet_id = '{setup.WalletId}',
                contribution_currency_id = '{setup.Usd}', contribution_day = 15, contribution_start_date = DATE '2026-10-01',
                schedule_revision = 1, schedule_effective_from = DATE '2026-10-01'
            WHERE id = '{fund}';
            """);

        var response = await Client.PatchAsJsonAsync($"/api/v1/funds/{fund}", new
        {
            Name = "Отпуск", TargetAmount = "1000", CurrencyId = setup.Usd, Kind = "Goal", TargetDate = (DateOnly?)null,
        });

        var view = await ReadAsync(response, HttpStatusCode.OK);
        view.GetProperty("targetDate").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private void Today(int year, int month, int day) => Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));

    private async Task<decimal?> ActualAsync(Guid plan, string month, Guid fund) =>
        Amount(Cell(await MatrixAsync(plan), month, fund).GetProperty("actual"));

    private async Task<decimal?> RollingAsync(Guid plan, string month, Guid fund)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{plan}/rolling-forecast"), HttpStatusCode.OK);
        var item = body.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString()!.StartsWith(month, StringComparison.Ordinal))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == fund);
        return Amount(item.GetProperty("amount"));
    }

    /// <summary>
    /// Review of #139: a reserve of an earlier month moved to another account later (released and reserved on the same day) is not a
    /// contribution of the later month — for a «Накопление на цель» item, a legacy «Fund» link and the rolling forecast alike; a
    /// correction in the month of the reserve lowers its fact, and the closed month keeps its fact.
    /// </summary>
    [Theory]
    [InlineData("GoalSaving")]
    [InlineData("Fund")]
    public async Task A_reserve_of_an_earlier_month_moved_between_accounts_later_is_not_a_contribution_of_the_later_month(string kind)
    {
        var setup = await ArrangeAsync();
        Today(2026, 11, 10);
        var fund = await FundAsync(setup, "Велосипед", 300m);
        object entry = kind == "Fund"
            ? new { Kind = "Fund", SourceId = fund }
            : new { Kind = "GoalSaving", SourceId = fund, Amount = "100", CurrencyId = setup.Usd };
        var plan = await PlanAsync(setup, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 31), entry);
        (await MoveAsync(fund, "reserve", setup.AccountId, 70m)).EnsureSuccessStatusCode();
        // A correction in the same month: 70 was a mistake, 40 is right.
        Today(2026, 11, 12);
        (await MoveAsync(fund, "release", setup.AccountId, 30m)).EnsureSuccessStatusCode();
        (await ActualAsync(plan, "2026-11", fund)).Should().Be(40m);

        Today(2026, 12, 20);
        (await MoveAsync(fund, "release", setup.AccountId, 40m)).EnsureSuccessStatusCode();
        (await MoveAsync(fund, "reserve", setup.SecondAccountId, 40m)).EnsureSuccessStatusCode();

        (await ActualAsync(plan, "2026-11", fund)).Should().Be(40m, "the closed month keeps its fact");
        (await ActualAsync(plan, "2026-12", fund)).Should().Be(0m, "a move between accounts is not a new contribution");
        if (kind == "Fund")
        {
            (await RollingAsync(plan, "2026-12", fund)).Should().Be(0m);
        }

        Amount((await ReadAsync(await Client.GetAsync($"/api/v1/funds/{fund}"), HttpStatusCode.OK)).GetProperty("reserved")).Should().Be(40m);
    }
}

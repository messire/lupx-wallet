using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// Issue #58, P1.9–P1.10 (ADR-0017 §12, уровень I): GET /reporting/financial-plan на реальной БД через API, asOf =
/// 2026-12-06 через подменённые часы (<see cref="LupexWalletApiFactory.Clock"/>). Курсы подложены в таблицы курсов
/// (1 EUR = 1.10 USD, 1 USDT = 1 USD, 1 RUB = 0.01 USD) — USDT пересчитывается как любая валюта с курсом.
/// Декабрь: доход 4000 USD 31.12, расход 650 EUR 27.12, расход 800 USDT 02.12, ежемесячный 33000 RUB с 01.01.2027,
/// кредит 300 USD с пунктом 17.12.
/// </summary>
public sealed class FinancialPlanApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Url = "/api/v1/reporting/financial-plan";
    private static readonly DateOnly AsOf = new(2026, 12, 6);
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);
    private readonly FinancialPlanContract _contract = FinancialPlanContract.Create();

    private sealed record Scenario(
        Guid Usd, Guid Eur, Guid Usdt, Guid Rub, Guid MainWallet, Guid UsdtWallet, Guid IncomeType, Guid ExpenseType,
        Guid IncomePlan, Guid UsdtPlan, Guid LoanId);

    // ---- Helpers ----

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Money(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    /// <summary>Money по пути через точки: "totals.schedule.activeExpense".</summary>
    private static decimal M(JsonElement root, string path) => Money(At(root, path));

    private static JsonElement At(JsonElement root, string path)
    {
        var current = root;
        foreach (var part in path.Split('.'))
        {
            current = int.TryParse(part, out var index) ? current[index] : current.GetProperty(part);
        }

        return current;
    }

    private static string Coverage(JsonElement totals, string metric) =>
        totals.GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("metric").GetString() == metric)
            .GetProperty("status").GetString()!;

    private async Task<JsonElement> GetPlanAsync(string query = "")
    {
        var response = await Client.GetAsync(Url + query);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var plan = await response.Content.ReadFromJsonAsync<JsonElement>();
        // Каждый ответ сверяется со схемами FinancialPlan* openapi.yaml в обе стороны (P2.6).
        _contract.Validate(plan);
        return plan;
    }

    private async Task<JsonElement> GetPlanAsync(DateOnly from, DateOnly to, string extra = "") =>
        await GetPlanAsync($"?from={Iso(from)}&to={Iso(to)}{extra}");

    private async Task SeedRateAsync(Guid from, Guid to, decimal rate)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at) VALUES (@f, @t, @r, @latest)
            ON CONFLICT (from_currency_id, to_currency_id) DO UPDATE SET rate = EXCLUDED.rate, fetched_at = EXCLUDED.fetched_at;
            INSERT INTO exchange_rates.historical_exchange_rates (from_currency_id, to_currency_id, rate_date, rate, fetched_at)
            VALUES (@f, @t, @d, @r, @latest) ON CONFLICT DO NOTHING;
            """,
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("r", rate);
        command.Parameters.AddWithValue("latest", new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero));
        command.Parameters.AddWithValue("d", AccountingStart.AddDays(-1));
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> CreatePlanAsync(
        Guid operationTypeId, Guid currencyId, DateOnly start, decimal amount, Guid? walletId, bool monthly = false)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = operationTypeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start,
            Recurrence = monthly ? new { Frequency = "Monthly", Interval = 1 } : null,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static string OccurrenceUrl(Guid planId, DateOnly date, string action) =>
        $"/api/v1/planned-transactions/{planId}/occurrences/{Iso(date)}/{action}";

    private Task<Guid> ExecuteAsync(Guid planId, DateOnly date, decimal amount) => ExecuteOnAsync(planId, date, amount, date);

    private async Task<Guid> ExecuteOnAsync(Guid planId, DateOnly date, decimal amount, DateOnly operationDate)
    {
        var response = await Client.PostAsJsonAsync(
            OccurrenceUrl(planId, date, "execute"), new { Amount = amount, OperationDate = operationDate });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operationId").GetGuid();
    }

    private async Task<Scenario> DecemberScenarioAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var usdt = (await Client.CreateCurrencyAsync("USDT", "Tether")).Id;
        var rub = (await Client.CreateCurrencyAsync("RUB", "Рубль")).Id;
        var main = await Client.CreateWalletAsync(5000m, AccountingStart, "Основной", currencyId: usd);
        var usdtWallet = await Client.CreateWalletAsync(1000m, AccountingStart, "Крипто", currencyId: usdt);
        await SeedRateAsync(eur, usd, 1.10m);
        await SeedRateAsync(usdt, usd, 1m);
        await SeedRateAsync(rub, usd, 0.01m);

        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Расходы");
        var incomePlan = await CreatePlanAsync(incomeType, usd, D(12, 31), 4000m, main.Id);
        await CreatePlanAsync(expenseType, eur, D(12, 27), 650m, main.Id);
        var usdtPlan = await CreatePlanAsync(expenseType, usdt, D(12, 2), 800m, usdtWallet.Id);
        await CreatePlanAsync(expenseType, rub, D(1, 1, 2027), 33000m, main.Id, monthly: true);

        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, usd, 300m);
        await (await Client.PutScheduleAsync(loan.Id, new { Items = new[] { new { DueDate = D(12, 17), Amount = 300m } } }))
            .ReadAsync<LoanResponse>();

        return new Scenario(usd, eur, usdt, rub, main.Id, usdtWallet.Id, incomeType, expenseType, incomePlan, usdtPlan, loan.Id);
    }

    /// <summary>Мост остатков текущего периода (ADR-0017 §5).</summary>
    private static void BridgeHolds(JsonElement totals)
    {
        var expected = M(totals, "balances.cashStart") + M(totals, "actual.incomeHistorical") - M(totals, "actual.expenseHistorical")
                       + M(totals, "balances.otherCashChanges") + M(totals, "forecast.income") - M(totals, "forecast.expense")
                       - M(totals, "forecast.budgetExpense");
        M(totals, "balances.cashEnd").Should().Be(expected);
    }

    /// <summary>Строки матрицы, дни календаря и месяцы складываются в итоги (P1.10).</summary>
    private static void BreakdownsAddUp(JsonElement plan)
    {
        foreach (var month in plan.GetProperty("months").EnumerateArray())
        {
            var rows = month.GetProperty("rows").EnumerateArray().ToList();
            foreach (var (direction, suffix) in new[] { ("Income", "Income"), ("Expense", "Expense") })
            {
                var mine = rows.Where(r => r.GetProperty("direction").GetString() == direction
                                           && r.GetProperty("groupKind").GetString() != "Budget").ToList();
                mine.Sum(r => M(r, "assigned")).Should().Be(M(month, $"totals.schedule.assigned{suffix}"));
                mine.Sum(r => M(r, "remaining")).Should().Be(M(month, $"totals.schedule.remaining{suffix}"));
                mine.Sum(r => M(r, "actual")).Should().Be(M(month, $"totals.actual.{suffix.ToLowerInvariant()}"));
                mine.Sum(r => M(r, "forecast")).Should().Be(M(month, $"totals.forecast.{suffix.ToLowerInvariant()}"));
            }

            // Строки «по бюджетам» складываются в оценку по бюджетам месяца (ADR-0017 §13).
            rows.Where(r => r.GetProperty("groupKind").GetString() == "Budget").Sum(r => M(r, "forecast"))
                .Should().Be(M(month, "totals.forecast.budgetExpense"));
        }

        var months = plan.GetProperty("months").EnumerateArray().ToList();
        months.Sum(m => M(m, "totals.schedule.activeExpense")).Should().Be(M(plan, "totals.schedule.activeExpense"));
        months.Sum(m => M(m, "totals.forecast.expense")).Should().Be(M(plan, "totals.forecast.expense"));
        months.Sum(m => M(m, "totals.actual.expense")).Should().Be(M(plan, "totals.actual.expense"));
        months.Sum(m => M(m, "totals.forecast.budgetExpense")).Should().Be(M(plan, "totals.forecast.budgetExpense"));
        var days = plan.GetProperty("scheduled").GetProperty("days").EnumerateArray().ToList();
        days.Sum(d => M(d, "totals.assignedExpense")).Should().Be(M(plan, "totals.schedule.assignedExpense"));
        days.Sum(d => M(d, "totals.assignedIncome")).Should().Be(M(plan, "totals.schedule.assignedIncome"));
        var trajectory = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Where(m => m.GetProperty("scopeMembership").GetString() == "InScope").ToList();
        trajectory.Where(m => m.GetProperty("direction").GetString() == "Expense")
            .Sum(m => M(m, "amount.convertedAmount")).Should().Be(M(plan, "totals.forecast.expense"));
        plan.GetProperty("forecast").GetProperty("days").EnumerateArray().Sum(d => M(d, "budgetOutflow"))
            .Should().Be(M(plan, "totals.forecast.budgetExpense"));
    }

    // ---- Декабрь: 4000 / 1815 / +2185 ----

    [Fact]
    public async Task December_ActivePlanIs4000And1815_Net2185_RublesOnlyInJanuary()
    {
        var s = await DecemberScenarioAsync();

        var plan = await GetPlanAsync();

        (plan.GetProperty("asOf").GetString(), plan.GetProperty("from").GetString(), plan.GetProperty("to").GetString())
            .Should().Be(("2026-12-06", "2026-12-01", "2026-12-31"), "период по умолчанию — текущий месяц asOf");
        plan.GetProperty("timeframe").GetString().Should().Be("Current");
        plan.GetProperty("currencyId").GetGuid().Should().Be(s.Usd);
        plan.TryGetProperty("mode", out _).Should().BeFalse("режима расчёта нет — прогноз один (ADR-0017)");
        var totals = plan.GetProperty("totals");
        M(totals, "schedule.activeIncome").Should().Be(4000m);
        M(totals, "schedule.activeExpense").Should().Be(1815m, "715 (650 EUR × 1.10) + 800 USDT × 1 + 300 кредит");
        M(totals, "schedule.netPlannedFlow").Should().Be(2185m);
        Coverage(totals, "Schedule").Should().Be("Complete");
        plan.GetProperty("exclusions").GetArrayLength().Should().Be(0);
        plan.GetProperty("rates").EnumerateArray().Select(r => r.GetProperty("fromCurrencyId").GetGuid())
            .Should().Contain([s.Eur, s.Usdt]);

        // Просроченные 800 USDT (02.12) перенесены на asOf один раз.
        M(totals, "forecast.expense").Should().Be(1815m);
        M(totals, "forecast.carriedOverdueExpense").Should().Be(800m);
        M(totals, "forecast.income").Should().Be(4000m);
        M(plan, "position.cash").Should().Be(6000m);
        M(totals, "balances.cashStart").Should().Be(6000m);
        M(totals, "balances.cashEnd").Should().Be(8185m);
        BridgeHolds(totals);
        var movements = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray().ToList();
        movements.Single(m => m.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                              && m.GetProperty("plannedTransactionId").GetGuid() == s.UsdtPlan)
            .GetProperty("projectionDate").GetString().Should().Be("2026-12-06");
        movements.Single(m => m.GetProperty("sourceType").GetString() == "LoanScheduleItem")
            .GetProperty("reserveRelease").GetProperty("status").GetString().Should().Be("NotLinked");

        plan.GetProperty("scheduled").GetProperty("days").EnumerateArray().Select(d => d.GetProperty("date").GetString())
            .Should().Equal("2026-12-02", "2026-12-17", "2026-12-27", "2026-12-31");
        var loanRow = plan.GetProperty("months")[0].GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("groupKind").GetString() == "Loan");
        loanRow.GetProperty("loanId").GetGuid().Should().Be(s.LoanId);
        M(loanRow, "assigned").Should().Be(300m);
        BreakdownsAddUp(plan);

        var twoMonths = await GetPlanAsync(D(12, 1), D(1, 31, 2027));
        var months = twoMonths.GetProperty("months");
        months.GetArrayLength().Should().Be(2);
        M(months[0], "totals.schedule.activeExpense").Should().Be(1815m);
        M(months[1], "totals.schedule.activeExpense").Should().Be(330m, "33000 RUB × 0.01 — только в январе");
        months[1].GetProperty("timeframe").GetString().Should().Be("Future");
        M(twoMonths, "totals.schedule.activeExpense").Should().Be(2145m);
        BreakdownsAddUp(twoMonths);
    }

    // ---- Исполнение 800 USDT, удаление и восстановление факта ----

    [Fact]
    public async Task Execution800Usdt_LeavesRemaining1015_DeleteAndRestoreRecalculate()
    {
        var s = await DecemberScenarioAsync();
        var operationId = await ExecuteAsync(s.UsdtPlan, D(12, 2), 800m);

        var plan = await GetPlanAsync();
        var totals = plan.GetProperty("totals");
        M(totals, "schedule.activeExpense").Should().Be(1815m);
        M(totals, "schedule.executedExpense").Should().Be(800m);
        M(totals, "schedule.remainingExpense").Should().Be(1015m);
        M(totals, "actual.expense").Should().Be(800m);
        M(totals, "forecast.expense").Should().Be(1015m);
        M(totals, "forecast.income").Should().Be(4000m);
        M(totals, "forecast.expectedExpense").Should().Be(1815m);
        M(plan, "position.cash").Should().Be(5200m);
        M(totals, "balances.cashEnd").Should().Be(8185m);
        BridgeHolds(totals);
        var fact = plan.GetProperty("actual").GetProperty("items").EnumerateArray().Single();
        fact.GetProperty("operationId").GetGuid().Should().Be(operationId);
        fact.GetProperty("plannedTransactionId").GetGuid().Should().Be(s.UsdtPlan, "факт связан с наступлением и не задваивается");
        var item = plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                         && i.GetProperty("plannedTransactionId").GetGuid() == s.UsdtPlan);
        item.GetProperty("executions")[0].GetProperty("operationDate").GetString().Should().Be("2026-12-02");
        BreakdownsAddUp(plan);

        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deleted = await GetPlanAsync();
        M(deleted, "totals.actual.expense").Should().Be(0m);
        M(deleted, "totals.schedule.remainingExpense").Should().Be(1815m);
        M(deleted, "totals.forecast.expense").Should().Be(1815m);
        M(deleted, "position.cash").Should().Be(6000m);

        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await GetPlanAsync();
        M(restored, "totals.actual.expense").Should().Be(800m);
        M(restored, "totals.schedule.remainingExpense").Should().Be(1015m);
        M(restored, "totals.balances.cashEnd").Should().Be(8185m);
    }

    // ---- Валюта без курса ----

    [Fact]
    public async Task CurrencyWithoutRate_IsExcludedWithSourceAmount_AndMetricsArePartial()
    {
        await DecemberScenarioAsync();
        var noRate = await Client.CreateCurrencyAsync("T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Без курса");
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Без курса");
        var planId = await CreatePlanAsync(expenseType, noRate.Id, D(12, 20), 99m, walletId: null);

        var plan = await GetPlanAsync();

        M(plan, "totals.schedule.activeExpense").Should().Be(1815m, "сумма без курса не пересчитывается 1:1 и не входит в итог");
        Coverage(plan.GetProperty("totals"), "Schedule").Should().Be("Partial");
        Coverage(plan.GetProperty("totals"), "Forecast").Should().Be("Partial");
        var exclusion = plan.GetProperty("exclusions").EnumerateArray().Single();
        exclusion.GetProperty("sourceType").GetString().Should().Be("PlannedOccurrence");
        exclusion.GetProperty("plannedTransactionId").GetGuid().Should().Be(planId);
        Money(exclusion.GetProperty("amount")).Should().Be(99m);
        exclusion.GetProperty("amount").GetProperty("currencyId").GetGuid().Should().Be(noRate.Id);
        exclusion.GetProperty("metrics").EnumerateArray().Select(m => m.GetString()).Should().Contain(["Schedule", "Forecast"]);
        var day = plan.GetProperty("scheduled").GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == "2026-12-20");
        day.GetProperty("excludedItemCount").GetInt32().Should().Be(1);
        BreakdownsAddUp(plan);
    }

    // ---- Ревью #58, R2: факт периода, исполнивший наступление вне периода, связан с планом ----

    [Fact]
    public async Task ActualOfThePeriod_ExecutingAnOccurrenceOutsideThePeriod_KeepsItsPlanLink()
    {
        var s = await DecemberScenarioAsync();
        var pastPlan = await CreatePlanAsync(s.ExpenseType, s.Usd, D(11, 20), 70m, s.MainWallet);
        var latePayment = await ExecuteOnAsync(pastPlan, D(11, 20), 70m, D(12, 2));
        var futurePlan = await CreatePlanAsync(s.ExpenseType, s.Usd, D(1, 10, 2027), 40m, s.MainWallet);
        var earlyPayment = await ExecuteOnAsync(futurePlan, D(1, 10, 2027), 40m, D(12, 3));

        var plan = await GetPlanAsync();

        var late = At(plan, "actual.items").EnumerateArray().Single(i => i.GetProperty("operationId").GetGuid() == latePayment);
        late.GetProperty("plannedTransactionId").GetGuid().Should().Be(pastPlan, "исполнение наступления до периода, полностью оплаченного");
        late.GetProperty("occurrenceDate").GetString().Should().Be("2026-11-20");
        var early = At(plan, "actual.items").EnumerateArray().Single(i => i.GetProperty("operationId").GetGuid() == earlyPayment);
        early.GetProperty("plannedTransactionId").GetGuid().Should().Be(futurePlan, "досрочное исполнение наступления после периода");
        early.GetProperty("occurrenceDate").GetString().Should().Be("2027-01-10");
        plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Should().NotContain(i => i.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                                      && i.GetProperty("plannedTransactionId").GetGuid() == futurePlan, "наступление вне периода");
    }

    // ---- Перенос 31.12 → 02.01 ----

    [Fact]
    public async Task MovedOccurrence_BelongsToTheMonthOfItsEffectiveDate()
    {
        var s = await DecemberScenarioAsync();
        (await Client.PostAsJsonAsync(OccurrenceUrl(s.IncomePlan, D(12, 31), "move"), new { Date = D(1, 2, 2027) }))
            .EnsureSuccessStatusCode();

        var plan = await GetPlanAsync(D(12, 1), D(1, 31, 2027));

        var months = plan.GetProperty("months");
        M(months[0], "totals.schedule.activeIncome").Should().Be(0m);
        M(months[1], "totals.schedule.activeIncome").Should().Be(4000m);
        M(months[0], "totals.forecast.income").Should().Be(0m);
        M(months[1], "totals.forecast.income").Should().Be(4000m);
        var item = plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                         && i.GetProperty("plannedTransactionId").GetGuid() == s.IncomePlan);
        (item.GetProperty("occurrenceDate").GetString(), item.GetProperty("effectiveDate").GetString(), item.GetProperty("isMoved").GetBoolean())
            .Should().Be(("2026-12-31", "2027-01-02", true));
        BreakdownsAddUp(plan);
    }

    // ---- Будущий месяц стартует с закрытия предыдущего; соседние месяцы сходятся ----

    [Fact]
    public async Task AdjacentMonths_Meet_FutureMonthStartsFromProjectedCloseOfThePreviousOne()
    {
        await DecemberScenarioAsync();

        var plan = await GetPlanAsync(D(12, 1), D(2, 28, 2027));
        var months = plan.GetProperty("months");

        M(months[0], "totals.balances.cashEnd").Should().Be(8185m);
        M(months[1], "totals.balances.cashStart").Should().Be(8185m);
        months[1].GetProperty("totals").GetProperty("balances").GetProperty("startBasis").GetString().Should().Be("ProjectedClose");
        M(months[1], "totals.balances.cashEnd").Should().Be(7855m);
        M(months[2], "totals.balances.cashStart").Should().Be(7855m);
        M(months[2], "totals.balances.cashEnd").Should().Be(7525m);
        M(plan, "totals.balances.cashStart").Should().Be(M(months[0], "totals.balances.cashStart"));
        M(plan, "totals.balances.cashEnd").Should().Be(M(months[2], "totals.balances.cashEnd"));

        var january = await GetPlanAsync(D(1, 1, 2027), D(1, 31, 2027));
        january.GetProperty("timeframe").GetString().Should().Be("Future");
        M(january, "totals.balances.cashStart").Should().Be(8185m, "будущий период стартует с прогнозного закрытия 31.12");
        january.GetProperty("reconciliation").ValueKind.Should().Be(JsonValueKind.Null);
        BreakdownsAddUp(plan);
    }

    // ---- Исторический месяц ----

    [Fact]
    public async Task PastMonth_HistoricalBalancesActualAndReconciliation()
    {
        var s = await DecemberScenarioAsync();
        await Client.CreateOperationReturningIdAsync(s.MainWallet, s.IncomeType, 200m, D(11, 10));
        await Client.CreateOperationReturningIdAsync(s.MainWallet, s.ExpenseType, 50m, D(11, 20));

        var plan = await GetPlanAsync(D(11, 1), D(11, 30));

        plan.GetProperty("timeframe").GetString().Should().Be("Past");
        plan.GetProperty("scope").GetProperty("usesCurrentInclusionFlags").GetBoolean().Should().BeTrue();
        var totals = plan.GetProperty("totals");
        M(totals, "actual.income").Should().Be(200m);
        M(totals, "actual.expense").Should().Be(50m);
        M(totals, "actual.incomeHistorical").Should().Be(200m);
        totals.GetProperty("balances").GetProperty("startBasis").GetString().Should().Be("HistoricalClose");
        M(totals, "balances.cashStart").Should().Be(6000m);
        M(totals, "balances.cashEnd").Should().Be(6150m);
        totals.GetProperty("balances").GetProperty("reservedStart").ValueKind.Should().Be(JsonValueKind.Null);
        Coverage(totals, "ReservedBalance").Should().Be("Unavailable");
        plan.GetProperty("forecast").GetProperty("startDate").ValueKind.Should().Be(JsonValueKind.Null);
        plan.GetProperty("forecast").GetProperty("movements").GetArrayLength().Should().Be(0);
        plan.GetProperty("actual").GetProperty("items").GetArrayLength().Should().Be(2);

        var r = plan.GetProperty("reconciliation");
        var lines = r.GetProperty("lines").EnumerateArray().Sum(l => Money(l.GetProperty("amount")));
        Money(r.GetProperty("closing")).Should().Be(Money(r.GetProperty("opening")) + Money(r.GetProperty("income")) - Money(r.GetProperty("expense")) + lines);
        Money(r.GetProperty("closing")).Should().Be(6150m);
        BreakdownsAddUp(plan);
    }

    // ---- Кошелёк вне общей суммы и области ----

    [Fact]
    public async Task WalletExcludedFromTotal_IsOutsideScope_AllWalletsAndWalletsScopesFollowTheChoice()
    {
        var s = await DecemberScenarioAsync();
        var side = await Client.CreateWalletAsync(300m, AccountingStart, "Вне общей суммы", currencyId: s.Usd);
        (await Client.PatchAsJsonAsync($"/api/v1/wallets/{side.Id}", new
        {
            Name = side.Name, side.WalletTypeId, PurposeDescription = (string?)null, IncludeInTotal = false,
            DisplayOrder = 5, Color = (string?)null, Icon = (string?)null,
        })).EnsureSuccessStatusCode();
        await CreatePlanAsync(s.ExpenseType, s.Usd, D(12, 10), 100m, side.Id);

        var byDefault = await GetPlanAsync();
        M(byDefault, "totals.schedule.activeExpense").Should().Be(1815m);
        M(byDefault, "scheduled.outsideScope.activeExpense").Should().Be(100m);
        M(byDefault, "position.cash").Should().Be(6000m);
        byDefault.GetProperty("scope").GetProperty("outsideWalletIds").EnumerateArray().Select(w => w.GetGuid()).Should().Equal(side.Id);

        var all = await GetPlanAsync("?scope=AllWallets");
        M(all, "totals.schedule.activeExpense").Should().Be(1915m);
        M(all, "position.cash").Should().Be(6300m);

        var only = await GetPlanAsync($"?scope=Wallets&walletIds={side.Id}");
        M(only, "totals.schedule.activeExpense").Should().Be(100m);
        M(only, "position.cash").Should().Be(300m);
        M(only, "scheduled.unassigned.assignedExpense").Should().Be(300m, "платёж по кредиту не приписан выбранным кошелькам");
        M(only, "totals.forecast.expense").Should().Be(100m);
        only.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Should().Contain(m => m.GetProperty("scopeMembership").GetString() == "Unassigned"
                                   && m.GetProperty("sourceType").GetString() == "LoanScheduleItem");
        BreakdownsAddUp(only);
    }

    // ---- Старая просрочка (старше года) ----

    [Fact]
    public async Task OverdueOlderThanAYear_IsCarriedToAsOfOnce()
    {
        var s = await DecemberScenarioAsync();
        var old = await CreatePlanAsync(s.ExpenseType, s.Usd, D(10, 1, 2025), 50m, s.MainWallet);

        var plan = await GetPlanAsync();

        var totals = plan.GetProperty("totals");
        M(totals, "forecast.expense").Should().Be(1865m);
        M(totals, "forecast.carriedOverdueExpense").Should().Be(850m);
        M(totals, "schedule.activeExpense").Should().Be(1815m, "в расписании позиция остаётся в октябре 2025");
        M(totals, "balances.cashEnd").Should().Be(8135m);
        Coverage(totals, "Forecast").Should().Be("Complete");
        var movement = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Where(m => m.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                        && m.GetProperty("plannedTransactionId").GetGuid() == old)
            .Should().ContainSingle().Subject;
        (movement.GetProperty("projectionDate").GetString(), movement.GetProperty("effectiveDate").GetString(), movement.GetProperty("isOverdue").GetBoolean())
            .Should().Be(("2026-12-06", "2025-10-01", true));
        // Ревью PR #63: тип операции есть у самого движения — наступления нет в scheduled.items периода.
        movement.GetProperty("operationTypeId").GetGuid().Should().Be(s.ExpenseType);
        plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Should().NotContain(i => i.GetProperty("plannedTransactionId").ValueKind == JsonValueKind.String
                                      && i.GetProperty("plannedTransactionId").GetGuid() == old);
        var asOfDay = plan.GetProperty("forecast").GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == "2026-12-06");
        Money(asOfDay.GetProperty("outflow")).Should().Be(850m);
        BreakdownsAddUp(plan);
    }

    // ---- Бюджеты в прогнозе (ADR-0017 §13, оракулы §12 п. 20–21) ----

    private sealed record BudgetScenario(Guid Usd, Guid Wallet, Guid Food, Guid CategoryId, Guid BudgetId);

    /// <summary>Основной кошелёк USD 1000, категория «Еда», бюджет декабря 2026 USD с лимитом 500, факт 100 (03.12).</summary>
    private async Task<BudgetScenario> BudgetScenarioAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var category = await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Еда", OperationTypeIds = new[] { food } });
        category.StatusCode.Should().Be(HttpStatusCode.Created, await category.Content.ReadAsStringAsync());
        var categoryId = (await category.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var budget = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2026-12", CurrencyId = usd });
        budget.StatusCode.Should().Be(HttpStatusCode.Created, await budget.Content.ReadAsStringAsync());
        var budgetId = (await budget.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budgetId}/limits/{categoryId}", new { Limit = "500" })).EnsureSuccessStatusCode();
        await Client.CreateOperationReturningIdAsync(wallet.Id, food, 100m, D(12, 3));
        return new BudgetScenario(usd, wallet.Id, food, categoryId, budgetId);
    }

    [Fact]
    public async Task Budget500Spent100_NoPlans_Expects400MoreSpreadOverTheRemainingDays()
    {
        var s = await BudgetScenarioAsync();

        var plan = await GetPlanAsync();

        var totals = plan.GetProperty("totals");
        M(totals, "actual.expense").Should().Be(100m);
        M(totals, "forecast.budgetExpense").Should().Be(400m);
        M(totals, "forecast.expense").Should().Be(0m);
        M(totals, "forecast.expectedExpense").Should().Be(500m, "факт 100 + ещё ожидается 400");
        M(totals, "schedule.activeExpense").Should().Be(0m, "оценка по бюджету — не позиция расписания");
        M(plan, "position.cash").Should().Be(900m);
        M(totals, "balances.cashEnd").Should().Be(500m);
        M(totals, "balances.freeEnd").Should().Be(500m, "несотраченное не резервируется — free = cash");
        Coverage(totals, "Budgets").Should().Be("Complete");
        BridgeHolds(totals);
        BreakdownsAddUp(plan);

        var days = plan.GetProperty("forecast").GetProperty("days").EnumerateArray()
            .Where(d => M(d, "budgetOutflow") > 0m).ToList();
        days.Select(d => d.GetProperty("date").GetString()).Should().Equal(
            Enumerable.Range(0, 26).Select(i => Iso(AsOf.AddDays(i))), "26 дней 06.12–31.12 включительно");
        M(days[0], "budgetOutflow").Should().Be(15.38461538m);
        M(days[0], "cashClose").Should().Be(900m - 15.38461538m);

        var month = plan.GetProperty("budgets").GetProperty("months").EnumerateArray().Single();
        month.GetProperty("month").GetString().Should().Be("2026-12");
        var budget = month.GetProperty("budgets").EnumerateArray().Single();
        budget.GetProperty("budgetId").GetGuid().Should().Be(s.BudgetId);
        budget.GetProperty("currencyId").GetGuid().Should().Be(s.Usd);
        var category = budget.GetProperty("categories").EnumerateArray().Single();
        category.GetProperty("expenseCategoryId").GetGuid().Should().Be(s.CategoryId);
        category.GetProperty("name").GetString().Should().Be("Еда");
        (M(category, "limit"), M(category, "actual"), M(category, "remaining"), M(category, "remainingPlannedExpense"), M(category, "estimate"))
            .Should().Be((500m, 100m, 400m, 0m, 400m));
        (category.GetProperty("estimateFrom").GetString(), category.GetProperty("estimateTo").GetString(),
            category.GetProperty("estimateInForecast").GetBoolean(), category.GetProperty("isPlanAboveRemaining").GetBoolean())
            .Should().Be(("2026-12-06", "2026-12-31", true, false));
        M(category, "remainingToSpend").Should().Be(400m, "правило владельца: лимит 500 − факт 100");
        category.GetProperty("remainingDays").GetInt32().Should().Be(26);
        category.GetProperty("remainingPerDay").GetProperty("amount").GetString().Should().Be(
            (400m / 26m).ToString(System.Globalization.CultureInfo.InvariantCulture), "без округления на сервере, decimal строкой");

        var row = plan.GetProperty("months")[0].GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("groupKind").GetString() == "Budget");
        row.GetProperty("expenseCategoryId").GetGuid().Should().Be(s.CategoryId);
        (M(row, "forecast"), M(row, "assigned"), M(row, "actual")).Should().Be((400m, 0m, 0m));
    }

    [Fact]
    public async Task BudgetWithPlannedExpense300_AddsOnly100_FactOf600_LeavesNothing()
    {
        var s = await BudgetScenarioAsync();
        await CreatePlanAsync(s.Food, s.Usd, D(12, 20), 300m, s.Wallet);

        var plan = await GetPlanAsync();

        var totals = plan.GetProperty("totals");
        M(totals, "forecast.expense").Should().Be(300m);
        M(totals, "forecast.budgetExpense").Should().Be(100m, "300 уже в плане — без задвоения");
        M(totals, "forecast.expectedExpense").Should().Be(500m);
        M(totals, "balances.cashEnd").Should().Be(500m);
        BridgeHolds(totals);
        BreakdownsAddUp(plan);

        await Client.CreateOperationReturningIdAsync(s.Wallet, s.Food, 500m, D(12, 5));
        var overspent = await GetPlanAsync();

        M(overspent, "totals.forecast.budgetExpense").Should().Be(0m, "факт 600 → оценка 0, ничего не обнуляется");
        var category = At(overspent, "budgets.months.0.budgets.0.categories.0");
        (M(category, "estimate"), category.GetProperty("isOverspent").GetBoolean()).Should().Be((0m, true));
        (M(category, "remainingToSpend"), M(category, "remainingPerDay")).Should().Be((0m, 0m), "перерасход — осталось 0");
        M(overspent, "totals.forecast.expectedExpense").Should().Be(900m, "факт 600 + план 300");
    }

    [Fact]
    public async Task BudgetWithWalletsScope_IsShownButNotInTheTrajectory()
    {
        var s = await BudgetScenarioAsync();

        var plan = await GetPlanAsync($"?scope=Wallets&walletIds={s.Wallet}");

        M(plan, "totals.forecast.budgetExpense").Should().Be(0m);
        M(plan, "totals.balances.cashEnd").Should().Be(900m);
        At(plan, "budgets.months.0.budgets.0.categories.0.estimateInForecast").GetBoolean().Should().BeFalse();
        M(At(plan, "budgets.months.0.budgets.0.categories.0"), "estimate").Should().Be(400m);
        plan.GetProperty("assumptions").EnumerateArray().Should().Contain(a => a.GetString()!.Contains("бюджет"));
    }

    // ---- Резервы и свободный остаток (ADR-0017 §7, оракулы §12 п. 11, 13, 14) ----

    private async Task<(Guid Usd, Guid Wallet)> ReservesScenarioAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        return (usd, wallet.Id);
    }

    [Fact]
    public async Task Reserve400_FreeIs600LikeTotalAmount_OrdinaryExpense200_Gives800_400_400()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var fund = await Client.CreateFundAsync(usd, 1000m, name: "Отпуск");
        await Client.ReserveFundAsync(fund.Id, wallet, 400m);
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Расходы");
        await CreatePlanAsync(expenseType, usd, D(12, 20), 200m, wallet);

        var plan = await GetPlanAsync();

        (M(plan, "position.cash"), M(plan, "position.reserved"), M(plan, "position.free")).Should().Be((1000m, 400m, 600m));
        var total = await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/total-amount");
        M(total, "freeAmount").Should().Be(M(plan, "position.free"), "free = total-amount.freeAmount");

        var balances = At(plan, "totals.balances");
        (M(balances, "cashEnd"), M(balances, "reservedEnd"), M(balances, "freeEnd")).Should().Be((800m, 400m, 400m));
        balances.GetProperty("firstNegativeFreeDate").ValueKind.Should().Be(JsonValueKind.Null);
        At(plan, "forecast.movements.0.reserveRelease.status").GetString().Should().Be("NotLinked");

        var reserves = plan.GetProperty("reserves");
        reserves.GetProperty("available").GetBoolean().Should().BeTrue();
        reserves.GetProperty("reserveNotReleasedAssumption").GetBoolean().Should().BeFalse();
        reserves.GetProperty("uncertainReleases").GetArrayLength().Should().Be(0);
        reserves.GetProperty("plannedReserves").GetArrayLength().Should().Be(0);
        var block = reserves.GetProperty("funds").EnumerateArray().Single();
        block.GetProperty("fundId").GetGuid().Should().Be(fund.Id);
        block.GetProperty("name").GetString().Should().Be("Отпуск");
        (M(block, "target.amount"), M(block, "remainingToTarget.amount"), M(block, "reserved.amount"), M(block, "reservedInScope"))
            .Should().Be((1000m, 1000m, 400m, 400m));
    }

    [Fact]
    public async Task LoanPaymentWithLinkedFund_KeepsTheReserve_ReportsTheUpperBoundOfARelease()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, usd, 200m);
        await (await Client.PutScheduleAsync(loan.Id, new { Items = new[] { new { DueDate = D(12, 20), Amount = 200m } } }))
            .ReadAsync<LoanResponse>();
        var fund = await Fixture.CreateLegacyLoanFundAsync(Client, usd, 1000m, loan.Id);
        await Client.ReserveFundAsync(fund.Id, wallet, 400m);

        var plan = await GetPlanAsync();

        var totals = plan.GetProperty("totals");
        (M(totals, "balances.cashEnd"), M(totals, "balances.reservedEnd"), M(totals, "balances.freeEnd")).Should().Be((800m, 400m, 400m));
        At(plan, "forecast.movements.0.reserveRelease.status").GetString().Should().Be("UnknownSource");
        var reserves = plan.GetProperty("reserves");
        reserves.GetProperty("reserveNotReleasedAssumption").GetBoolean().Should().BeTrue();
        var uncertain = reserves.GetProperty("uncertainReleases").EnumerateArray().Single();
        uncertain.GetProperty("loanId").GetGuid().Should().Be(loan.Id);
        uncertain.GetProperty("position").GetInt32().Should().Be(At(plan, "forecast.movements.0.position").GetInt32());
        uncertain.GetProperty("projectionDate").GetString().Should().Be("2026-12-20");
        uncertain.GetProperty("fundIds").EnumerateArray().Select(f => f.GetGuid()).Should().Equal(fund.Id);
        M(uncertain, "potentialRelease").Should().Be(200m, "free в диапазоне 400…600");
        // Ревью #58, R6: допущение не делает free неполным (в текущем месяце Partial — только из-за резерва на начало).
        totals.GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("metric").GetString() == "FreeBalance")
            .GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).Should().NotContain(r => r!.Contains("высвобожден"));
        Coverage(totals, "Forecast").Should().Be("Complete");
        Coverage(totals, "CashBalance").Should().Be("Complete");
        plan.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("резерв не высвобожден"));
        At(plan, "reserves.funds.0.linkedLoanId").GetGuid().Should().Be(loan.Id);
    }

    /// <summary>
    /// ADR-0026 (issue #121): «change the payment amount» 200 → 150 of a loan with a linked fund — the forecast, the balances and
    /// the upper bound of the reserve release follow the new amount; the item keeps its position (stable identity).
    /// </summary>
    [Fact]
    public async Task LoanAmountChange_WithLinkedFund_ForecastAndReleaseFollowTheNewAmount_PositionStable()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, usd, 200m, D(12, 20));
        var fund = await Fixture.CreateLegacyLoanFundAsync(Client, usd, 1000m, loan.Id);
        await Client.ReserveFundAsync(fund.Id, wallet, 400m);
        var before = await GetPlanAsync();

        await (await Client.ChangeAmountAsync(loan.Id, 0, 150m)).ReadAsync<LoanResponse>();
        var plan = await GetPlanAsync();

        var totals = plan.GetProperty("totals");
        (M(totals, "balances.cashEnd"), M(totals, "balances.reservedEnd"), M(totals, "balances.freeEnd")).Should().Be((850m, 400m, 450m));
        At(plan, "forecast.movements.0.position").GetInt32().Should().Be(At(before, "forecast.movements.0.position").GetInt32());
        M(plan.GetProperty("reserves").GetProperty("uncertainReleases").EnumerateArray().Single(), "potentialRelease").Should().Be(150m);
    }

    // ---- Планы резервирования в прогнозе (ADR-0017 §14, оракулы §12 п. 23–24) ----

    private async Task<Guid> CreateReservePlanAsync(Guid fundId, Guid accountId, decimal amount, DateOnly start, bool monthly = false)
    {
        var response = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve-plans", new
        {
            AccountId = accountId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            Frequency = monthly ? "Monthly" : "Once",
            StartDate = start,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static JsonElement ForecastDay(JsonElement plan, DateOnly date) =>
        At(plan, "forecast.days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Iso(date));

    [Fact]
    public async Task PlannedReserve100_OnReserve400_Gives_Cash1000_Reserved500_Free500()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var fund = await Client.CreateFundAsync(usd, 1000m, name: "Отпуск");
        await Client.ReserveFundAsync(fund.Id, wallet, 400m);
        var planId = await CreateReservePlanAsync(fund.Id, wallet, 100m, D(12, 10));

        var plan = await GetPlanAsync();

        (M(plan, "position.cash"), M(plan, "position.reserved"), M(plan, "position.free")).Should().Be((1000m, 400m, 600m));
        var totals = plan.GetProperty("totals");
        (M(totals, "balances.cashEnd"), M(totals, "balances.reservedEnd"), M(totals, "balances.freeEnd")).Should().Be((1000m, 500m, 500m));
        (M(totals, "forecast.plannedReserve"), M(totals, "forecast.plannedReserveShortfall")).Should().Be((100m, 0m));
        M(plan, "months.0.totals.forecast.plannedReserve").Should().Be(100m);
        var day = ForecastDay(plan, D(12, 10));
        (M(day, "plannedReserve"), M(day, "cashClose"), M(day, "reservedClose"), M(day, "freeClose")).Should().Be((100m, 1000m, 500m, 500m));

        var planned = At(plan, "reserves.plannedReserves").EnumerateArray().Single();
        planned.GetProperty("reservePlanId").GetGuid().Should().Be(planId);
        planned.GetProperty("fundId").GetGuid().Should().Be(fund.Id);
        planned.GetProperty("fundName").GetString().Should().Be("Отпуск");
        planned.GetProperty("accountId").GetGuid().Should().Be(wallet);
        planned.GetProperty("walletId").GetGuid().Should().Be(wallet);
        planned.GetProperty("date").GetString().Should().Be("2026-12-10");
        (M(planned, "amount.amount"), M(planned, "amount.convertedAmount"), M(planned, "reserved"), M(planned, "shortfall"))
            .Should().Be((100m, 100m, 100m, 0m));
        planned.GetProperty("status").GetString().Should().Be("Covered");
    }

    [Fact]
    public async Task Oracle23_MonthlyPlan300_IsCoveredOnDecember10_AndAFuturePeriodStartsFromIt()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var fund = await Client.CreateFundAsync(usd, 5000m, name: "Подушка");
        await CreateReservePlanAsync(fund.Id, wallet, 300m, D(12, 10), monthly: true);

        var december = await GetPlanAsync();
        var day = ForecastDay(december, D(12, 10));
        (M(day, "cashClose"), M(day, "reservedClose"), M(day, "freeClose")).Should().Be((1000m, 300m, 700m));
        (M(december, "totals.forecast.plannedReserve"), M(december, "totals.forecast.plannedReserveShortfall")).Should().Be((300m, 0m));

        var january = await GetPlanAsync(D(1, 1, 2027), D(1, 31, 2027));
        var balances = At(january, "totals.balances");
        (M(balances, "reservedStart"), M(balances, "reservedEnd"), M(balances, "freeEnd")).Should().Be((300m, 600m, 400m));
        M(january, "totals.forecast.plannedReserve").Should().Be(300m);
        At(january, "reserves.plannedReserves").EnumerateArray().Select(p => p.GetProperty("date").GetString())
            .Should().Equal("2026-12-10", "2027-01-10");
    }

    [Fact]
    public async Task Oracle24_FreeOnTheAccount50_Covers50_Shortfall250()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = (await Client.CreateWalletAsync(200m, AccountingStart, "Основной", currencyId: usd)).Id;
        var other = await Client.CreateFundAsync(usd, 1000m, name: "Другой");
        await Client.ReserveFundAsync(other.Id, wallet, 100m);
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Расходы");
        await CreatePlanAsync(expenseType, usd, D(12, 8), 50m, wallet);
        var fund = await Client.CreateFundAsync(usd, 1000m, name: "Отпуск");
        await CreateReservePlanAsync(fund.Id, wallet, 300m, D(12, 10));

        var plan = await GetPlanAsync();

        var planned = At(plan, "reserves.plannedReserves").EnumerateArray().Single();
        (M(planned, "reserved"), M(planned, "shortfall")).Should().Be((50m, 250m));
        planned.GetProperty("status").GetString().Should().Be("PartiallyCovered");
        (M(plan, "totals.forecast.plannedReserve"), M(plan, "totals.forecast.plannedReserveShortfall")).Should().Be((50m, 250m));
        var day = ForecastDay(plan, D(12, 10));
        (M(day, "cashClose"), M(day, "reservedClose"), M(day, "freeClose")).Should().Be((150m, 150m, 0m), "reserved растёт на 50, не на 300");
    }

    [Fact]
    public async Task PlannedReserve_OnArchivedWallet_IsAccountUnavailable_OutsideTheScope_IsAbsent()
    {
        var (usd, wallet) = await ReservesScenarioAsync();
        var second = (await Client.CreateWalletAsync(1000m, AccountingStart, "Второй", currencyId: usd)).Id;
        var fund = await Client.CreateFundAsync(usd, 5000m, name: "Отпуск");
        await CreateReservePlanAsync(fund.Id, second, 300m, D(12, 10));
        await CreateReservePlanAsync(fund.Id, wallet, 100m, D(12, 12));

        var onlyMain = await GetPlanAsync($"?scope=Wallets&walletIds={wallet}");
        At(onlyMain, "reserves.plannedReserves").EnumerateArray().Select(p => p.GetProperty("accountId").GetGuid())
            .Should().Equal([wallet], "счёт вне области в прогноз не входит");

        (await Client.PostAsync($"/api/v1/wallets/{second}/archive", null)).EnsureSuccessStatusCode();
        var all = await GetPlanAsync("?scope=AllWallets");
        var unavailable = At(all, "reserves.plannedReserves").EnumerateArray().Single(p => p.GetProperty("accountId").GetGuid() == second);
        unavailable.GetProperty("status").GetString().Should().Be("AccountUnavailable");
        (M(unavailable, "reserved"), M(unavailable, "shortfall")).Should().Be((0m, 300m));
        (M(all, "totals.forecast.plannedReserve"), M(all, "totals.forecast.plannedReserveShortfall")).Should().Be((100m, 300m));
        M(all, "totals.balances.reservedEnd").Should().Be(100m);
    }

    // ---- P2.6: сверка контракта со схемами FinancialPlan* openapi.yaml ----

    /// <summary>
    /// Поля схем, которые при текущей модели данных не бывают непустыми (ADR-0017 §7): освобождение резерва прогнозным
    /// платежом не моделируется — у планового платежа нет фонда и счёта, у кредита нет кошелька.
    /// </summary>
    private static readonly string[] UnreachableWithCurrentData = [];

    [Fact]
    public async Task EveryFieldOfTheFinancialPlanSchemas_IsInTheResponse_AndEveryResponseFieldIsInTheSchemas()
    {
        var s = await DecemberScenarioAsync();
        // Исполнение с переплатой, факт, сверка; план в валюте без курса; план без кошелька; кредит с частью без графика.
        await ExecuteAsync(s.UsdtPlan, D(12, 2), 900m);
        await Client.CreateOperationReturningIdAsync(s.MainWallet, s.ExpenseType, 25m, D(11, 20));
        var otherType = await Client.CreateOperationTypeIdAsync("Expense", "Прочие расходы");
        // ADR-0018: подтип с фактом — typeBranches с непустым parentId.
        var subTypeResponse = await Client.PostAsJsonAsync("/api/v1/operation-types", new { Name = "Прочие мелочи", BehaviorKind = "Expense", ParentId = otherType });
        subTypeResponse.StatusCode.Should().Be(HttpStatusCode.Created, await subTypeResponse.Content.ReadAsStringAsync());
        var subType = (await subTypeResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await Client.CreateOperationReturningIdAsync(s.MainWallet, subType, 7m, D(12, 5));
        var noRate = (await Client.CreateCurrencyAsync("XTS", "Без курса")).Id;
        await CreatePlanAsync(otherType, noRate, D(12, 15), 10m, s.MainWallet);
        await CreatePlanAsync(otherType, s.Usd, D(12, 18), 40m, null);
        await CreatePlanAsync(otherType, s.Usd, D(1, 20, 2027), 100000m, s.MainWallet);
        var creditor = await Client.CreateCreditorAsync();
        var partial = await Client.CreateLoanAsync(creditor.Id, s.Usd, 1000m);
        await (await Client.PutScheduleAsync(partial.Id, new { Items = new[] { new { DueDate = D(12, 22), Amount = 700m } } }))
            .ReadAsync<LoanResponse>();
        // A legacy record (ADR-0026 §7): the stored total 1000 above Σ schedule 700 — the undated part of the old rule.
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, partial.Id, 1000m);
        await (await Client.PayAsync($"/api/v1/loans/{partial.Id}/payments", s.MainWallet, otherType, 100m, D(12, 4))).ReadAsync<LoanResponse>();
        var noRateLoan = await Client.CreateLoanAsync(creditor.Id, noRate, 50m);
        await (await Client.PutScheduleAsync(noRateLoan.Id, new { Items = new[] { new { DueDate = D(12, 23), Amount = 50m } } }))
            .ReadAsync<LoanResponse>();
        // Кошелёк в валюте без курса: счёт, операция и план резервирования — в exclusions.
        var noRateWallet = (await Client.CreateWalletAsync(100m, AccountingStart, "Без курса", currencyId: noRate)).Id;
        await Client.CreateOperationReturningIdAsync(noRateWallet, otherType, 5m, D(11, 21));
        // Перевод в кошелёк вне области scope=Wallets — строка сверки TransfersAcrossScope.
        var savings = (await Client.CreateWalletAsync(0m, AccountingStart, "Накопления", currencyId: s.Usd)).Id;
        (await Client.PostAsJsonAsync("/api/v1/transfers", new { SourceAccountId = s.MainWallet, TargetWalletId = savings, Amount = 30m, TransferDate = D(12, 3) }))
            .EnsureSuccessStatusCode();
        // Бюджет декабря с лимитом категории расходов.
        var category = await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Прочее", OperationTypeIds = new[] { s.ExpenseType } });
        category.StatusCode.Should().Be(HttpStatusCode.Created, await category.Content.ReadAsStringAsync());
        var categoryId = (await category.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var budget = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2026-12", CurrencyId = s.Usd });
        budget.StatusCode.Should().Be(HttpStatusCode.Created, await budget.Content.ReadAsStringAsync());
        var budgetId = (await budget.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budgetId}/limits/{categoryId}", new { Limit = "5000" })).EnsureSuccessStatusCode();
        // Бюджет января в валюте без курса — оценка в exclusions (BudgetEstimate).
        var januaryBudget = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2027-01", CurrencyId = noRate });
        januaryBudget.StatusCode.Should().Be(HttpStatusCode.Created, await januaryBudget.Content.ReadAsStringAsync());
        var januaryBudgetId = (await januaryBudget.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{januaryBudgetId}/limits/{categoryId}", new { Limit = "70" })).EnsureSuccessStatusCode();
        // Фонд, связанный с кредитом, с резервом и тратой; планы резервирования (на счёте без курса — в exclusions).
        var fund = await Fixture.CreateLegacyLoanFundAsync(Client, s.Usd, 2000m, s.LoanId);
        await Client.ReserveFundAsync(fund.Id, s.MainWallet, 200m);
        (await Client.SpendAsync(fund.Id, s.MainWallet, otherType, 20m, D(12, 4))).EnsureSuccessStatusCode();
        await CreateReservePlanAsync(fund.Id, s.MainWallet, 100m, D(12, 10), monthly: true);
        await CreateReservePlanAsync(fund.Id, noRateWallet, 10m, D(12, 11));
        // R1b (ADR-0020 §2): платёж по цели — план, явно связанный с фондом, на известном счёте освобождает резерв (releases[]).
        var goal = await Client.CreateFundAsync(s.Usd, 500m, name: "Отпуск");
        await Client.ReserveFundAsync(goal.Id, s.MainWallet, 50m);
        var goalPlan = await CreatePlanAsync(otherType, s.Usd, D(12, 26), 30m, s.MainWallet);
        var goalLink = await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{goalPlan}/fund-link", new { FundId = goal.Id });
        goalLink.StatusCode.Should().Be(HttpStatusCode.OK, await goalLink.Content.ReadAsStringAsync());
        // R1b (ADR-0020 §8): обязательная категория; декабрь — явный выбор с удалённым бюджетом; январь — пересечение без выбора.
        (await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{categoryId}", new { IsNecessary = true })).EnsureSuccessStatusCode();
        var eurBudget = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2026-12", CurrencyId = s.Eur });
        eurBudget.StatusCode.Should().Be(HttpStatusCode.Created, await eurBudget.Content.ReadAsStringAsync());
        var eurBudgetId = (await eurBudget.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var selection = await Client.PutAsJsonAsync("/api/v1/budget-selections/2026-12", new { BudgetIds = new[] { budgetId, eurBudgetId } });
        selection.StatusCode.Should().Be(HttpStatusCode.OK, await selection.Content.ReadAsStringAsync());
        (await Client.DeleteAsync($"/api/v1/budgets/{eurBudgetId}")).EnsureSuccessStatusCode();
        var januaryUsd = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2027-01", CurrencyId = s.Usd });
        januaryUsd.StatusCode.Should().Be(HttpStatusCode.Created, await januaryUsd.Content.ReadAsStringAsync());
        var januaryUsdId = (await januaryUsd.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{januaryUsdId}/limits/{categoryId}", new { Limit = "30" })).EnsureSuccessStatusCode();

        var december = await GetPlanAsync();
        // Ревью #58, UX-02: допущения и причины неполноты — короткие подписи без служебных ссылок.
        var texts = december.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()!)
            .Concat(At(december, "months").EnumerateArray().Select(m => m.GetProperty("totals")).Prepend(december.GetProperty("totals"))
                .SelectMany(t => t.GetProperty("coverage").EnumerateArray())
                .SelectMany(c => c.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!)))
            .Distinct()
            .ToList();
        texts.Should().NotBeEmpty();
        texts.Should().OnlyContain(t => !t.Contains("ADR") && !t.Contains('§'));
        texts.Should().OnlyContain(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 8);
        At(december, "actual.items").EnumerateArray()
            .Should().Contain(i => i.GetProperty("fundId").ValueKind != JsonValueKind.Null && i.GetProperty("fundId").GetGuid() == fund.Id,
                "трата фонда — факт со ссылкой на фонд");
        // coverage[] — по всем метрикам у итогов периода и каждого месяца, метрика из exclusions не бывает Complete.
        var metrics = new[] { "Schedule", "Actual", "ActualHistorical", "Forecast", "CashBalance", "ReservedBalance", "FreeBalance", "Reconciliation", "Budgets" };
        foreach (var totals in At(december, "months").EnumerateArray().Select(m => m.GetProperty("totals")).Prepend(december.GetProperty("totals")))
        {
            totals.GetProperty("coverage").EnumerateArray().Select(c => c.GetProperty("metric").GetString()).Should().BeEquivalentTo(metrics);
        }

        foreach (var metric in december.GetProperty("exclusions").EnumerateArray()
                     .SelectMany(e => e.GetProperty("metrics").EnumerateArray().Select(m => m.GetString()!)).Distinct())
        {
            Coverage(december.GetProperty("totals"), metric).Should().NotBe("Complete", $"метрика {metric} названа в exclusions");
        }

        await GetPlanAsync(D(11, 1), D(11, 30));
        await GetPlanAsync(D(1, 1, 2027), D(1, 31, 2027));
        await GetPlanAsync(D(11, 1), D(1, 31, 2027));
        await GetPlanAsync($"?scope=Wallets&walletIds={s.MainWallet}");
        await GetPlanAsync($"?scope=AllWallets&currencyId={s.Eur}");

        // #126 (ADR-0027): a queued debt with a return date and an open plan of December with a debt repayment item — debtQueue.
        var debt = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Долг Ивану", TargetAmount = "80", CurrencyId = s.Usd, Kind = "Debt", CreditorName = "Иван", TargetDate = D(12, 20), Priority = 10,
        });
        debt.StatusCode.Should().Be(HttpStatusCode.Created, await debt.Content.ReadAsStringAsync());
        var savedPlan = await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Декабрь", From = D(12, 1), To = D(12, 31), CurrencyId = s.Usd, Scope = "IncludedInTotal",
        });
        savedPlan.StatusCode.Should().Be(HttpStatusCode.Created, await savedPlan.Content.ReadAsStringAsync());
        var saved = await savedPlan.Content.ReadFromJsonAsync<JsonElement>();
        var template = await Client.PutAsJsonAsync($"/api/v1/financial-plans/{saved.GetProperty("id").GetGuid()}/template", new
        {
            Version = saved.GetProperty("version").GetInt32(),
            Entries = new[] { new { Kind = "DebtRepayment", Amount = "100", CurrencyId = s.Usd } },
        });
        template.StatusCode.Should().Be(HttpStatusCode.OK, await template.Content.ReadAsStringAsync());
        var withQueue = await GetPlanAsync();
        At(withQueue, "debtQueue.0.coveredMonth").GetString().Should().Be("2026-12");

        var missing = _contract.AllPaths().Except(_contract.Seen).Order().ToList();
        missing.Should().BeEquivalentTo(UnreachableWithCurrentData, "каждое поле схем FinancialPlan* встречается в живом ответе непустым");
    }

    // ---- Параметры ----

    [Fact]
    public async Task NoPrimaryWallet_Returns404()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();

        var response = await Client.GetAsync(Url);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Ревью #58, N1: тело — application/problem+json, как в openapi (ответ NotFound).
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task InvalidParameters_Return400ProblemDetails()
    {
        var s = await DecemberScenarioAsync();
        var queries = new[]
        {
            "?from=2026-12-01",
            "?to=2026-12-31",
            "?from=2026-12-31&to=2026-12-01",
            "?from=2026-01-01&to=2027-01-02",
            $"?from=2028-12-01&to={Iso(AsOf.AddDays(732))}",
            "?from=01.12.2026&to=2026-12-31",
            $"?currencyId={Guid.NewGuid()}",
            "?currencyId=abc",
            "?scope=Foo",
            "?scope=1",
            "?scope=Wallets",
            $"?walletIds={s.MainWallet}",
            $"?scope=Wallets&walletIds={Guid.NewGuid()}",
            "?scope=Wallets&walletIds=xyz",
        };

        foreach (var query in queries)
        {
            var response = await Client.GetAsync(Url + query);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
            response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json", query);
        }

        (await Client.GetAsync($"{Url}?from=2026-01-01&to=2026-12-31")).StatusCode.Should().Be(HttpStatusCode.OK, "ровно 365 дней");
        (await Client.GetAsync($"{Url}?from={Iso(AsOf.AddDays(700))}&to={Iso(AsOf.AddDays(731))}"))
            .StatusCode.Should().Be(HttpStatusCode.OK, "граница горизонта включительно");
        (await Client.GetAsync($"{Url}?currencyId={s.Eur}&scope=IncludedInTotal")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OtherCurrency_ConvertsEveryTotal()
    {
        var s = await DecemberScenarioAsync();

        var plan = await GetPlanAsync($"?currencyId={s.Eur}");

        plan.GetProperty("currencyId").GetGuid().Should().Be(s.Eur);
        At(plan, "totals.schedule.activeExpense").GetProperty("currencyId").GetGuid().Should().Be(s.Eur);
        // 650 EUR — в валюте расчёта как есть (Identity); остальное — по кросс-курсу через основную валюту (USD).
        var eurItem = plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Single(i => At(i, "assigned.amount.currencyId").GetGuid() == s.Eur);
        At(eurItem, "assigned.rateBasis").GetString().Should().Be("Identity");
        M(eurItem, "assigned.convertedAmount").Should().Be(650m);
        M(plan, "totals.schedule.activeExpense").Should().BeApproximately(1650m, 0.000001m, "1815 USD / 1.10");
        plan.GetProperty("rates").EnumerateArray().Should().Contain(r => r.GetProperty("fromCurrencyId").GetGuid() == s.Usdt
                                                                     && r.GetProperty("toCurrencyId").GetGuid() == s.Eur);
    }

    // ---- Нет N+1: число SQL-команд не растёт с числом планов и операций ----

    [Fact]
    public async Task SqlCommandCount_DoesNotGrowWithPlansAndOperations()
    {
        var s = await DecemberScenarioAsync();
        await GetPlanAsync(); // прогрев (модели EF, справочники)
        var before = await CountCommandsAsync(() => GetPlanAsync());
        var beforeTwoMonths = await CountCommandsAsync(() => GetPlanAsync(D(12, 1), D(1, 31, 2027)));

        for (var i = 1; i <= 8; i++)
        {
            await CreatePlanAsync(s.ExpenseType, s.Usd, D(12, 6 + i), 10m * i, s.MainWallet, monthly: i % 2 == 0);
            await Client.CreateOperationReturningIdAsync(s.MainWallet, s.ExpenseType, i, D(12, 1 + (i % 5)));
        }

        var creditor = await Client.CreateCreditorAsync("Второй банк");
        var loan = await Client.CreateLoanAsync(creditor.Id, s.Usd, 500m);
        await (await Client.PutScheduleAsync(loan.Id, new { Items = new[] { new { DueDate = D(12, 20), Amount = 250m }, new { DueDate = D(1, 20, 2027), Amount = 250m } } }))
            .ReadAsync<LoanResponse>();

        var after = await CountCommandsAsync(() => GetPlanAsync(D(12, 1), D(1, 31, 2027)));
        var afterSamePeriod = await CountCommandsAsync(() => GetPlanAsync());

        afterSamePeriod.Should().Be(before, "порты читают пакетно: число запросов не зависит от числа планов, кредитов и операций");
        after.Should().Be(beforeTwoMonths);
    }

    private static async Task<int> CountCommandsAsync(Func<Task> action)
    {
        var count = 0;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = _ => Interlocked.Increment(ref count),
        };
        ActivitySource.AddActivityListener(listener);
        await action();
        return count;
    }
}

using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Планы резервирования в прогнозе (ADR-0017 §14; оракулы §12 п. 23–24 и оракул issue «cash 1000, резерв 400, плановый
/// резерв 100 → cash 1000, reserve 500, free 500») на синтетических входах чистого <see cref="FinancialPlanCalculator"/>:
/// asOf 2026-12-06, валюта расчёта USD. Покрытое увеличивает reserved и уменьшает free, cash не меняет; покрытие — по
/// свободным деньгам счёта на конец дня, не больше остатка «отложить» фонда; непокрытое — дефицит, а не резерв.
/// </summary>
public sealed class FinancialPlanPlannedReservesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Outside = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanFundInput Fund(string name, decimal target = 10000m, decimal? remaining = null, CurrencyId? currency = null, int createdDay = 1) =>
        new(FundId.New(), name, currency ?? Usd, target, remaining ?? target, null, new DateTimeOffset(2026, 1, createdDay, 0, 0, 0, TimeSpan.Zero));

    private static PlanAccountInput Account(
        decimal balance, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null, bool archived = false) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, balance, 0m, D(1, 1, 2020), archived);

    private static PlanOccurrenceInput Plan(DateOnly date, decimal amount, PlanDirection direction = PlanDirection.Expense, WalletId? wallet = null, bool walletless = false) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), direction, Usd, walletless ? null : wallet ?? Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static PlanReserveOccurrenceInput Reserve(
        PlanFundInput fund, DateOnly date, decimal amount, AccountId? account = null, WalletId? wallet = null, CurrencyId? currency = null,
        Guid? planId = null, int createdHour = 0, bool deleted = false) =>
        new(planId ?? Guid.NewGuid(), fund.FundId, account ?? Cash, deleted ? null : wallet ?? Main, currency ?? Usd, date, amount,
            new DateTimeOffset(2026, 11, 1, createdHour, 0, 0, TimeSpan.Zero));

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput> accounts,
        IEnumerable<PlanFundInput> funds,
        IEnumerable<PlanReserveOccurrenceInput> reserveOccurrences,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        DateOnly? from = null,
        DateOnly? to = null,
        PlanScopeKind scope = PlanScopeKind.IncludedInTotal)
    {
        var accountList = accounts.ToList();
        var f = from ?? D(12, 1);
        var t = to ?? D(12, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(f, t, AsOf)
            .SelectMany(d => accountList.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, f, t,
            new PlanScopeInput(scope, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Outside }),
            accountList, closings, (occurrences ?? []).ToList(), [], [], (allocations ?? []).ToList(),
            Funds: funds.ToList(),
            ReserveOccurrences: reserveOccurrences.ToList());
        var rates = new PlanRateTable.Builder(Usd, AsOf).WithCode(NoRate, "XTS").WithLatest(Eur, 1.10m, AsOf).Build();
        return FinancialPlanCalculator.Calculate(input, rates);
    }

    private static PlanForecastDay Day(FinancialPlanResult result, DateOnly date) => result.Forecast.Days.Single(d => d.Date == date);

    // ---- Оракул issue: cash 1000, резерв 400, плановый резерв 100 → 1000 / 500 / 500 ----

    [Fact]
    public void Issue_oracle_cash_1000_reserve_400_planned_reserve_100_gives_cash_1000_reserved_500_free_500()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(1000m)], [fund], [Reserve(fund, D(12, 10), 100m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 400m, 600m), "позиция на asOf — сделанный резерв");
        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be(((decimal?)1000m, (decimal?)500m, (decimal?)500m));
        (result.Totals.Forecast.PlannedReserve, result.Totals.Forecast.PlannedReserveShortfall).Should().Be((100m, 0m));
        result.Totals.Forecast.ExpectedExpense.Should().Be(0m, "плановый резерв — не расход");
        var day = Day(result, D(12, 10));
        (day.PlannedReserve, day.CashClose, day.ReservedClose, day.FreeClose, day.Outflow).Should().Be((100m, 1000m, 500m, 500m, 0m));
        var asOfDay = Day(result, AsOf);
        (asOfDay.ReservedClose, asOfDay.FreeClose).Should().Be((400m, 600m));

        var planned = result.Reserves.PlannedReserves.Should().ContainSingle().Subject;
        (planned.FundId, planned.FundName, planned.AccountId, planned.WalletId, planned.Date).Should().Be((fund.FundId, "Отпуск", Cash, (WalletId?)Main, D(12, 10)));
        (planned.Amount.Amount, planned.Amount.ConvertedAmount, planned.Reserved, planned.Shortfall, planned.Status)
            .Should().Be((100m, (decimal?)100m, (decimal?)100m, (decimal?)0m, PlanPlannedReserveStatus.Covered));
        result.Totals.Balances.MinFree.Should().Be(new PlanDatedAmount(500m, D(12, 10)));
        result.Exclusions.Should().BeEmpty();
    }

    // ---- Оракул 23: план «каждый месяц 300» с 10.12, cash 1000, резерв 0 ----

    [Fact]
    public void Oracle23_monthly_plan_300_is_covered_on_december_10()
    {
        var fund = Fund("Подушка");
        var result = Calculate([Account(1000m)], [fund], [Reserve(fund, D(12, 10), 300m)]);

        var day = Day(result, D(12, 10));
        (day.CashClose, day.ReservedClose, day.FreeClose, day.PlannedReserve).Should().Be((1000m, 300m, 700m, 300m));
        (result.Totals.Forecast.PlannedReserve, result.Totals.Forecast.PlannedReserveShortfall).Should().Be((300m, 0m));
        result.Months.Single().Totals.Forecast.PlannedReserve.Should().Be(300m);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial, "текущий период: резерв на начало недоступен");
        result.Totals.Coverage.Single(c => c.Metric == PlanMetric.ReservedBalance).Reasons.Should().ContainSingle("единственная причина — история резервов");
    }

    // ---- Оракул 24: дефицит ----

    [Fact]
    public void Oracle24_free_on_the_account_50_covers_50_and_the_rest_is_a_shortfall_250()
    {
        var fund = Fund("Отпуск", createdDay: 2);
        var other = Fund("Другой");
        var result = Calculate(
            [Account(200m)], [other, fund], [Reserve(fund, D(12, 10), 300m)],
            allocations: [new PlanFundAllocationInput(other.FundId, Cash, 100m, null)],
            occurrences: [Plan(D(12, 8), 50m)]);

        var planned = result.Reserves.PlannedReserves.Single();
        (planned.Reserved, planned.Shortfall, planned.Status).Should().Be(((decimal?)50m, (decimal?)250m, PlanPlannedReserveStatus.PartiallyCovered));
        var day = Day(result, D(12, 10));
        (day.CashClose, day.ReservedClose, day.FreeClose).Should().Be((150m, 150m, 0m), "reserved растёт на 50, не на 300");
        (result.Totals.Forecast.PlannedReserve, result.Totals.Forecast.PlannedReserveShortfall).Should().Be((50m, 250m));
        result.Totals.Balances.ReservedEnd.Should().Be(150m);
        result.Totals.Balances.FirstNegativeFreeDate.Should().BeNull("дефицит — не резерв, free не уходит в минус");
    }

    [Fact]
    public void Nothing_free_on_the_account_gives_NotCovered_with_the_whole_amount_as_a_shortfall()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(100m)], [fund], [Reserve(fund, D(12, 10), 300m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 100m, null)]);

        var planned = result.Reserves.PlannedReserves.Single();
        (planned.Reserved, planned.Shortfall, planned.Status).Should().Be(((decimal?)0m, (decimal?)300m, PlanPlannedReserveStatus.NotCovered));
        result.Totals.Balances.ReservedEnd.Should().Be(100m);
    }

    // ---- Покрытие по счёту: движения счёта, порядок, ранее покрытое ----

    [Fact]
    public void Free_on_the_account_counts_the_movements_of_the_account_up_to_the_day_but_not_walletless_plans_or_later_days()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(0m)], [fund],
            [Reserve(fund, D(12, 10), 300m), Reserve(fund, D(12, 12), 300m, createdHour: 1)],
            occurrences:
            [
                Plan(D(12, 9), 200m, PlanDirection.Income),
                Plan(D(12, 9), 500m, PlanDirection.Income, walletless: true),
                Plan(D(12, 11), 1000m, PlanDirection.Income),
            ]);

        var planned = result.Reserves.PlannedReserves;
        planned.Select(p => (p.Date, p.Reserved, p.Shortfall, p.Status)).Should().Equal(
            (D(12, 10), (decimal?)200m, (decimal?)100m, PlanPlannedReserveStatus.PartiallyCovered),
            (D(12, 12), (decimal?)300m, (decimal?)0m, PlanPlannedReserveStatus.Covered));
    }

    [Fact]
    public void Two_plans_of_one_day_are_covered_in_the_order_of_their_creation_and_never_twice_from_the_same_money()
    {
        var fund = Fund("Отпуск");
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var result = Calculate(
            [Account(300m)], [fund],
            [Reserve(fund, D(12, 10), 200m, planId: second, createdHour: 5), Reserve(fund, D(12, 10), 200m, planId: first, createdHour: 1)]);

        result.Reserves.PlannedReserves.Select(p => (p.ReservePlanId, p.Reserved, p.Shortfall)).Should().Equal(
            (first, (decimal?)200m, (decimal?)0m),
            (second, (decimal?)100m, (decimal?)100m));
        Day(result, D(12, 10)).PlannedReserve.Should().Be(300m);
    }

    [Fact]
    public void Free_and_cash_are_forecast_separately_a_covered_reserve_can_make_free_negative_later()
    {
        var fund = Fund("Отпуск");
        var result = Calculate([Account(1000m)], [fund], [Reserve(fund, D(12, 10), 300m)], occurrences: [Plan(D(12, 20), 900m)]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be(((decimal?)100m, (decimal?)300m, (decimal?)(-200m)));
        balances.MinCash.Should().Be(new PlanDatedAmount(100m, D(12, 20)));
        balances.MinFree.Should().Be(new PlanDatedAmount(-200m, D(12, 20)));
        balances.FirstNegativeFreeDate.Should().Be(D(12, 20));
        balances.FirstNegativeCashDate.Should().BeNull();
        Day(result, D(12, 20)).IsFreeNegative.Should().BeTrue();
    }

    // ---- Остаток «отложить» фонда ----

    [Fact]
    public void Covered_never_exceeds_what_is_left_to_set_aside_and_the_part_above_is_not_a_shortfall()
    {
        var fund = Fund("Отпуск", target: 1000m);
        var result = Calculate(
            [Account(5000m)], [fund],
            [Reserve(fund, D(12, 10), 300m), Reserve(fund, D(12, 15), 300m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 900m, null)]);

        result.Reserves.PlannedReserves.Select(p => (p.Reserved, p.Shortfall, p.Status)).Should().Equal(
            ((decimal?)100m, (decimal?)0m, PlanPlannedReserveStatus.TargetReached),
            ((decimal?)0m, (decimal?)0m, PlanPlannedReserveStatus.TargetReached));
        (result.Totals.Forecast.PlannedReserve, result.Totals.Forecast.PlannedReserveShortfall).Should().Be((100m, 0m));
        result.Totals.Balances.ReservedEnd.Should().Be(1000m);
    }

    [Fact]
    public void What_is_left_to_set_aside_counts_the_spent_part_and_is_converted_from_the_fund_currency()
    {
        // Фонд в EUR: цель 300, потрачено 200 → «отложить» 100 EUR = 110 USD (1 EUR = 1.10 USD).
        var fund = Fund("Поездка", target: 300m, remaining: 100m, currency: Eur);
        var result = Calculate([Account(5000m)], [fund], [Reserve(fund, D(12, 10), 200m)]);

        var planned = result.Reserves.PlannedReserves.Single();
        (planned.Reserved, planned.Shortfall, planned.Status).Should().Be(((decimal?)110m, (decimal?)0m, PlanPlannedReserveStatus.TargetReached));
    }

    [Fact]
    public void A_shortfall_is_limited_by_what_is_left_to_set_aside()
    {
        var fund = Fund("Отпуск", target: 1000m);
        var result = Calculate(
            [Account(950m)], [fund], [Reserve(fund, D(12, 10), 300m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 900m, null)]);

        var planned = result.Reserves.PlannedReserves.Single();
        (planned.Reserved, planned.Shortfall, planned.Status).Should().Be(((decimal?)50m, (decimal?)50m, PlanPlannedReserveStatus.PartiallyCovered));
    }

    // ---- Счёт архивный, удалён, вне области; нет курса ----

    [Fact]
    public void Archived_account_gives_AccountUnavailable_with_the_whole_amount_as_a_shortfall()
    {
        var fund = Fund("Отпуск");
        var result = Calculate([Account(1000m, archived: true)], [fund], [Reserve(fund, D(12, 10), 300m)]);

        var planned = result.Reserves.PlannedReserves.Single();
        (planned.Reserved, planned.Shortfall, planned.Status).Should().Be(((decimal?)0m, (decimal?)300m, PlanPlannedReserveStatus.AccountUnavailable));
        result.Totals.Balances.ReservedEnd.Should().Be(0m);
        result.Totals.Forecast.PlannedReserveShortfall.Should().Be(300m);
    }

    [Fact]
    public void Deleted_account_is_AccountUnavailable_outside_the_Wallets_scope_and_absent_in_it()
    {
        var fund = Fund("Отпуск");
        var deletedAccount = AccountId.New();
        var occurrence = Reserve(fund, D(12, 10), 300m, account: deletedAccount, deleted: true);

        var included = Calculate([Account(1000m)], [fund], [occurrence]);
        var planned = included.Reserves.PlannedReserves.Single();
        (planned.WalletId, planned.Reserved, planned.Shortfall, planned.Status)
            .Should().Be(((WalletId?)null, (decimal?)0m, (decimal?)300m, PlanPlannedReserveStatus.AccountUnavailable));

        Calculate([Account(1000m)], [fund], [occurrence], scope: PlanScopeKind.Wallets).Reserves.PlannedReserves.Should().BeEmpty();
    }

    [Fact]
    public void Account_outside_the_scope_is_not_part_of_the_forecast()
    {
        var fund = Fund("Отпуск");
        var outsideAccount = AccountId.New();
        var result = Calculate(
            [Account(1000m), Account(1000m, outsideAccount, Outside)], [fund],
            [Reserve(fund, D(12, 10), 300m, account: outsideAccount, wallet: Outside)]);

        result.Reserves.PlannedReserves.Should().BeEmpty();
        result.Totals.Forecast.PlannedReserve.Should().Be(0m);
        result.Totals.Balances.ReservedEnd.Should().Be(0m);
    }

    [Fact]
    public void Earlier_occurrences_and_those_after_the_period_are_ignored()
    {
        var fund = Fund("Отпуск");
        var result = Calculate([Account(1000m)], [fund], [Reserve(fund, D(12, 5), 100m), Reserve(fund, D(1, 10, 2027), 100m)]);

        result.Reserves.PlannedReserves.Should().BeEmpty("прошедшее наступление уже в reservedNow, будущее — вне периода");
    }

    [Fact]
    public void Account_without_a_rate_puts_the_occurrence_into_the_exclusions_outside_the_trajectory()
    {
        var fund = Fund("Отпуск");
        var foreign = AccountId.New();
        var result = Calculate(
            [Account(1000m), Account(1000m, foreign, currency: NoRate)], [fund],
            [Reserve(fund, D(12, 10), 300m, account: foreign, currency: NoRate), Reserve(fund, D(12, 11), 100m)]);

        var excluded = result.Reserves.PlannedReserves.First();
        (excluded.Reserved, excluded.Shortfall, excluded.Amount.ConvertedAmount).Should().Be(((decimal?)null, (decimal?)null, (decimal?)null));
        var exclusion = result.Exclusions.Single(e => e.Item.SourceType == PlanExclusionSource.FundReservePlan);
        (exclusion.Item.ReservePlanId, exclusion.Item.FundId, exclusion.Item.AccountId, exclusion.Amount)
            .Should().Be(((Guid?)excluded.ReservePlanId, (FundId?)fund.FundId, (AccountId?)foreign, 300m));
        exclusion.Metrics.Should().Equal(PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
        result.Totals.Forecast.PlannedReserve.Should().Be(100m);
        result.Totals.Balances.ReservedEnd.Should().Be(100m);
        result.Totals.Coverage.Single(c => c.Metric == PlanMetric.ReservedBalance).Reasons
            .Should().Contain(r => r.Contains("Плановые резервы без курса"));
    }

    // ---- Будущий и прошедший период ----

    [Fact]
    public void Future_period_starts_from_the_reserve_of_the_trajectory_with_the_occurrences_between_asOf_and_from()
    {
        var fund = Fund("Подушка");
        var result = Calculate(
            [Account(1000m)], [fund], [Reserve(fund, D(12, 10), 300m), Reserve(fund, D(1, 10, 2027), 300m)],
            from: D(1, 1, 2027), to: D(1, 31, 2027));

        var balances = result.Totals.Balances;
        (balances.ReservedStart, balances.ReservedEnd, balances.FreeStart, balances.FreeEnd)
            .Should().Be(((decimal?)300m, (decimal?)600m, (decimal?)700m, (decimal?)400m));
        (result.Totals.Forecast.PlannedReserve, result.Totals.Forecast.PlannedReserveShortfall).Should().Be((300m, 0m), "только январь");
        result.Reserves.PlannedReserves.Select(p => p.Date).Should().Equal(D(12, 10), D(1, 10, 2027));
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Past_period_has_no_planned_reserves()
    {
        var fund = Fund("Подушка");
        var result = Calculate([Account(1000m)], [fund], [Reserve(fund, D(12, 10), 300m)], from: D(11, 1), to: D(11, 30));

        result.Reserves.Available.Should().BeFalse();
        result.Reserves.PlannedReserves.Should().BeEmpty();
        result.Totals.Forecast.PlannedReserve.Should().Be(0m);
    }
}

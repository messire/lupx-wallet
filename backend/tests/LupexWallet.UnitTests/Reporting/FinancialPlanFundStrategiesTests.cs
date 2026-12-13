using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R3 (#79, ADR-0020 §4): автоматические взносы фондов в общей проекции — Surplus по приоритету со стабильным tie-break,
/// «после обязательств и необходимых бюджетов», без кассового разрыва до следующего взноса, чужой резерв не трогается;
/// счёт или курс недоступны и несверенный взнос — Partial. Чистый <see cref="FinancialPlanCalculator"/>, asOf 2026-12-12, USD.
/// </summary>
public sealed class FinancialPlanFundStrategiesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 12);

    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static PlanFundInput Fund(string name, decimal remaining, Guid? id = null) =>
        new(id is { } g ? new FundId(g) : FundId.New(), name, Usd, remaining, remaining, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    private static PlanAccountInput Account(decimal balance) => new(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1), false);

    private static PlanOccurrenceInput Expense(DateOnly date, decimal amount) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Expense, Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static PlanOccurrenceInput Income(DateOnly date, decimal amount) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Income, Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static PlanReserveOccurrenceInput Surplus(PlanFundInput fund, DateOnly date, int priority = 0) =>
        new(fund.FundId.Value, fund.FundId, Cash, Main, Usd, date, null, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero))
        {
            IsSurplus = true, IsStrategy = true, Strategy = "Surplus", Priority = priority,
        };

    private static PlanReserveOccurrenceInput Fixed(PlanFundInput fund, DateOnly date, decimal? amount, AccountId? account = null) =>
        new(fund.FundId.Value, fund.FundId, account, account is null ? null : Main, Usd, date, amount, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero))
        {
            IsStrategy = true, Strategy = "Fixed",
        };

    private static FinancialPlanResult Calculate(
        decimal balance,
        IEnumerable<PlanFundInput> funds,
        IEnumerable<PlanReserveOccurrenceInput> reserves,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null)
    {
        var accounts = new List<PlanAccountInput> { Account(balance) };
        var from = D(12, 1);
        var to = D(12, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, AsOf)
            .ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var input = new FinancialPlanInput(
            AsOf, from, to,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId>()),
            accounts, closings, (occurrences ?? []).ToList(), [], [], (allocations ?? []).ToList(),
            Funds: funds.ToList(),
            ReserveOccurrences: reserves.ToList());
        return FinancialPlanCalculator.Calculate(input, new PlanRateTable.Builder(Usd, AsOf).Build());
    }

    private static PlanPlannedReserve Of(FinancialPlanResult result, PlanFundInput fund) =>
        result.Reserves.PlannedReserves.Single(p => p.FundId == fund.FundId);

    private static PlanMetricCoverage FreeCoverage(FinancialPlanResult result) =>
        result.TrajectoryCoverage.Single(c => c.Metric == PlanMetric.FreeBalance);

    [Fact]
    public void Surplus_300_over_goals_200_and_400_gives_200_to_the_priority_one_and_100_to_the_other()
    {
        var first = Fund("Приоритетная", 200m);
        var second = Fund("Вторая", 400m);

        var result = Calculate(300m, [first, second], [Surplus(second, D(12, 20), priority: 1), Surplus(first, D(12, 20), priority: 5)]);

        (Of(result, first).Required, Of(result, first).CoveredInAccountCurrency).Should().Be(((decimal?)200m, (decimal?)200m));
        (Of(result, second).Required, Of(result, second).CoveredInAccountCurrency).Should().Be(((decimal?)100m, (decimal?)100m));
        result.Forecast.Days.Single(d => d.Date == D(12, 20)).FreeClose.Should().Be(0m, "no cash gap is created");
    }

    [Fact]
    public void Surplus_with_equal_priority_is_shared_by_the_stable_fund_id()
    {
        var low = Fund("A", 200m, Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var high = Fund("B", 400m, Guid.Parse("00000000-0000-0000-0000-000000000002"));

        var result = Calculate(300m, [high, low], [Surplus(high, D(12, 20)), Surplus(low, D(12, 20))]);

        Of(result, low).Required.Should().Be(200m);
        Of(result, high).Required.Should().Be(100m);
    }

    [Fact]
    public void Surplus_with_nothing_free_gives_0_to_both_and_does_not_touch_another_reserve()
    {
        var first = Fund("Первая", 200m);
        var second = Fund("Вторая", 400m);
        var other = Fund("Чужая", 1000m);

        var result = Calculate(
            500m, [first, second, other], [Surplus(first, D(12, 20)), Surplus(second, D(12, 20))],
            allocations: [new PlanFundAllocationInput(other.FundId, Cash, 500m, null)]);

        Of(result, first).Status.Should().Be(PlanPlannedReserveStatus.NoSurplus);
        Of(result, second).Status.Should().Be(PlanPlannedReserveStatus.NoSurplus);
        (Of(result, first).Required, Of(result, second).Required).Should().Be(((decimal?)0m, (decimal?)0m));
        result.Totals.Balances.ReservedEnd.Should().Be(500m, "the reserve of another fund stays as it is");
    }

    [Fact]
    public void Surplus_keeps_money_for_the_obligations_before_the_next_contribution()
    {
        // Сегодня свободно 1000, 25.12 аренда 800: взнос 20.12 не больше 200 — иначе 25.12 свободно ушло бы в минус.
        var fund = Fund("Отпуск", 1000m);

        var result = Calculate(1000m, [fund], [Surplus(fund, D(12, 20))], occurrences: [Expense(D(12, 25), 800m)]);

        Of(result, fund).Required.Should().Be(200m);
        result.Totals.Balances.MinFree.Amount.Should().Be(0m);
    }

    [Fact]
    public void Obligations_and_other_strategies_come_before_the_surplus()
    {
        // Fixed 150 25.12 — обязательство; Surplus 20.12 получает 300 − 150.
        var fixedFund = Fund("Фикс", 1000m);
        var surplusFund = Fund("Остаток", 1000m);

        var result = Calculate(300m, [fixedFund, surplusFund], [Surplus(surplusFund, D(12, 20)), Fixed(fixedFund, D(12, 25), 150m, Cash)]);

        Of(result, fixedFund).CoveredInAccountCurrency.Should().Be(150m);
        Of(result, surplusFund).Required.Should().Be(150m);
    }

    [Fact]
    public void Surplus_does_not_count_a_later_reserve_that_a_later_income_pays_for()
    {
        // Ревью PR #89: сегодня свободно 100, Surplus 20.12; доход 100 23.12 оплачивает Fixed 100 25.12 —
        // к 20.12 этот резерв ещё не взят, а после 25.12 свободно 0 ≥ 0, поэтому Surplus получает все 100.
        var fixedFund = Fund("Фикс", 1000m);
        var surplusFund = Fund("Остаток", 1000m);

        var result = Calculate(
            100m, [fixedFund, surplusFund], [Surplus(surplusFund, D(12, 20)), Fixed(fixedFund, D(12, 25), 100m, Cash)],
            occurrences: [Income(D(12, 23), 100m)]);

        Of(result, fixedFund).CoveredInAccountCurrency.Should().Be(100m);
        Of(result, surplusFund).Required.Should().Be(100m);
        result.Totals.Balances.MinFree.Amount.Should().Be(0m);
    }

    [Fact]
    public void Automatic_amount_without_a_rate_is_unknown_and_free_is_partial()
    {
        var fund = Fund("Цель", 1000m);

        var result = Calculate(1000m, [fund], [Fixed(fund, D(12, 20), null, Cash)]);

        Of(result, fund).Reserved.Should().BeNull();
        FreeCoverage(result).Status.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Strategy_without_an_account_is_unavailable_and_free_is_partial()
    {
        var fund = Fund("Цель", 1000m);

        var result = Calculate(1000m, [fund], [Fixed(fund, D(12, 20), 150m, account: null)]);

        Of(result, fund).Status.Should().Be(PlanPlannedReserveStatus.AccountUnavailable);
        FreeCoverage(result).Reasons.Should().Contain(r => r.StartsWith("Счёт взноса недоступен"));
    }

    [Fact]
    public void Occurrence_waiting_for_a_reconciliation_makes_free_partial_until_it_is_reconciled()
    {
        var fund = Fund("Отпуск", 1000m);
        var occurrence = Fixed(fund, AsOf, 300m, Cash) with { NeedsReconciliation = true, IsStrategy = false, Strategy = "Manual" };

        var result = Calculate(1000m, [fund], [occurrence]);

        FreeCoverage(result).Reasons.Should().Contain("Взнос требует сверки: «Отпуск»");
        Of(result, fund).CoveredInAccountCurrency.Should().Be(300m, "the amount is still projected (it may not have been reserved)");
    }

    [Fact]
    public void Executed_and_open_parts_keep_their_key_in_the_projection()
    {
        var fund = Fund("Отпуск", 1000m);
        var open = Fixed(fund, AsOf, 200m, Cash) with { Revision = 2, OriginalDate = D(12, 5), ExecutedAmount = 100m, Status = "PartiallyExecuted" };

        var planned = Of(Calculate(1000m, [fund], [open]), fund);

        (planned.Revision, planned.OriginalDate, planned.Date, planned.ExecutedAmount, planned.OccurrenceStatus)
            .Should().Be((2, D(12, 5), AsOf, 100m, "PartiallyExecuted"));
        planned.Reserved.Should().Be(200m, "only the open remainder is projected, not the executed part again");
    }
}

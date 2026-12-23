using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Резервы и свободный остаток (ADR-0017 §7; оракулы §12 п. 11, 13, 14) на синтетических входах чистого
/// <see cref="FinancialPlanCalculator"/>: asOf 2026-12-06, валюта расчёта USD, декабрь. Резерв — в той же области и с
/// теми же исключениями счетов, что cash; free = cash − reserved; при неизвестном счёте списания резерв не высвобождается
/// (консервативный free), верхняя граница освобождения — в uncertainReleases.
/// </summary>
public sealed class FinancialPlanReservesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Outside = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanFundInput Fund(string name, LoanId? loan = null, int createdDay = 1, CurrencyId? currency = null, decimal target = 1000m) =>
        new(FundId.New(), name, currency ?? Usd, target, target, loan, new DateTimeOffset(2026, 1, createdDay, 0, 0, 0, TimeSpan.Zero));

    private static PlanAccountInput Account(decimal balance, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, balance, 0m, D(1, 1, 2020));

    private static PlanOccurrenceInput Plan(DateOnly date, decimal amount) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Expense, Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static LoanScheduleInput Loan(LoanId id, params (int Position, DateOnly Due, decimal Amount)[] items) =>
        new(id, "Кредит", Usd,
            items.Select(i => new LoanScheduleItemInput(i.Position, i.Due, i.Amount, i.Amount, 0m, 0m, i.Amount, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)).ToList(),
            0m, 0m, 0m, 0m, 0m);

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput> accounts,
        IEnumerable<PlanFundInput> funds,
        IEnumerable<PlanFundAllocationInput> allocations,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        DateOnly? from = null,
        DateOnly? to = null)
    {
        var accountList = accounts.ToList();
        var f = from ?? D(12, 1);
        var t = to ?? D(12, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(f, t, AsOf)
            .SelectMany(d => accountList.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, f, t,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Outside }),
            accountList, closings, (occurrences ?? []).ToList(), (loans ?? []).ToList(), [], allocations.ToList(),
            Funds: funds.ToList());
        var rates = new PlanRateTable.Builder(Usd, AsOf).WithCode(NoRate, "XTS").WithLatest(Eur, 1.10m, AsOf).Build();
        return FinancialPlanCalculator.Calculate(input, rates);
    }

    // ---- Оракул 11: cash 1000, резерв 400 → free 600 ----

    [Fact]
    public void Oracle11_position_cash_1000_reserve_400_free_600_and_the_funds_block()
    {
        var fund = Fund("Отпуск");
        var result = Calculate([Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 400m, 600m));
        result.Reserves.Available.Should().BeTrue();
        var block = result.Reserves.Funds.Should().ContainSingle().Subject;
        (block.FundId, block.Name, block.LinkedLoanId).Should().Be((fund.FundId, "Отпуск", (LoanId?)null));
        (block.Target.Amount, block.RemainingToTarget.Amount, block.Reserved.Amount, block.Reserved.ConvertedAmount, block.ReservedInScope)
            .Should().Be((1000m, 1000m, 400m, (decimal?)400m, (decimal?)400m));
        result.Reserves.UncertainReleases.Should().BeEmpty();
        // #142: the unknown reserve at the start of the current period is told at the start values, not as a reason of the end ones.
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Complete);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Complete);
        (result.Totals.Balances.ReservedStart, result.Totals.Balances.FreeStart).Should().Be(((decimal?)null, (decimal?)null));
        result.Totals.Balances.ReservedStartReason.Should().Match<PlanCoverageReason>(r =>
            r.Code == PlanReasonCodes.ReserveHistoryNotStored && r.Kind == PlanReasonKind.Limitation && r.Scope == PlanReasonScope.Start);
    }

    // ---- Оракул 13: обычный расход резерв не трогает ----

    [Fact]
    public void Oracle13_ordinary_expense_200_gives_cash_800_reserved_400_free_400()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)], occurrences: [Plan(D(12, 20), 200m)]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((800m, 400m, 400m));
        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.NotLinked);
        result.Reserves.UncertainReleases.Should().BeEmpty();
        result.Reserves.ReserveNotReleasedAssumption.Should().BeFalse();
        result.Forecast.Days.Last().FreeClose.Should().Be(400m);
    }

    // ---- Оракул 14: неизвестный источник ----

    [Fact]
    public void Oracle14_loan_with_linked_fund_keeps_the_reserve_and_reports_the_upper_bound_of_a_release()
    {
        var loanId = LoanId.New();
        var fund = Fund("На кредит", loanId);
        var result = Calculate(
            [Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, loanId)],
            loans: [Loan(loanId, (1, D(12, 20), 200m))]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((800m, 400m, 400m));
        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.UnknownSource);
        var uncertain = result.Reserves.UncertainReleases.Should().ContainSingle().Subject;
        (uncertain.LoanId, uncertain.Position, uncertain.ProjectionDate, uncertain.PotentialRelease)
            .Should().Be((loanId, 1, D(12, 20), 200m), "free в диапазоне 400…600");
        uncertain.FundIds.Should().Equal(fund.FundId);
        result.Reserves.ReserveNotReleasedAssumption.Should().BeTrue();
        // Ревью #58, R6: допущение — отдельный флаг и строка assumptions[], а не причина неполноты: суммы полные.
        result.Totals.Coverage.Single(c => c.Metric == PlanMetric.FreeBalance).Reasons
            .Should().NotContain(r => r.Contains("высвобожден"));
        result.Totals.StatusOf(PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        result.Assumptions.Should().Contain(a => a.Contains("резерв не высвобожден"));
    }

    [Fact]
    public void Unknown_payment_account_releases_nothing_and_makes_reserved_and_free_partial_R1b()
    {
        var loanId = LoanId.New();
        var fund = Fund("На кредит", loanId);
        var result = Calculate(
            [Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, loanId)],
            loans: [Loan(loanId, (1, D(1, 20, 2027), 200m))],
            from: D(1, 1, 2027), to: D(1, 31, 2027));

        result.Reserves.ReserveNotReleasedAssumption.Should().BeTrue();
        result.Reserves.UncertainReleases.Should().ContainSingle().Which.PotentialRelease.Should().Be(200m);
        // R1b (ADR-0020 §2): the account of the payment is unknown (the loan has no default wallet) — no release, the dependent
        // metrics are partial; cash is not affected.
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
        result.Months.Single().Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.Balances.ReservedEnd.Should().Be(400m);
        result.Assumptions.Should().Contain(a => a.Contains("резерв не высвобожден"));
    }

    [Fact]
    public void Free_with_the_assumption_is_still_partial_when_an_account_has_no_rate()
    {
        var loanId = LoanId.New();
        var fund = Fund("На кредит", loanId);
        var result = Calculate(
            [Account(1000m), Account(10m, AccountId.New(), currency: NoRate)], [fund],
            [new PlanFundAllocationInput(fund.FundId, Cash, 400m, loanId)],
            loans: [Loan(loanId, (1, D(1, 20, 2027), 200m))],
            from: D(1, 1, 2027), to: D(1, 31, 2027));

        result.Reserves.ReserveNotReleasedAssumption.Should().BeTrue();
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Partial, "реальное исключение счёта без курса");
    }

    [Fact]
    public void Upper_bound_is_sequential_and_oldest_first_reserve_400_payments_300_and_300_give_300_and_100()
    {
        var loanId = LoanId.New();
        var older = Fund("Старый", loanId, createdDay: 1);
        var newer = Fund("Новый", loanId, createdDay: 5);
        var result = Calculate(
            [Account(1000m)], [newer, older],
            [new PlanFundAllocationInput(newer.FundId, Cash, 150m, loanId), new PlanFundAllocationInput(older.FundId, Cash, 250m, loanId)],
            loans: [Loan(loanId, (2, D(12, 25), 300m), (1, D(12, 10), 300m))]);

        result.Reserves.UncertainReleases.Select(u => (u.Position, u.PotentialRelease)).Should().Equal((1, 300m), (2, 100m));
        result.Reserves.UncertainReleases[0].FundIds.Should().Equal(older.FundId, newer.FundId);
        result.Reserves.Funds.Select(f => f.Name).Should().Equal("Старый", "Новый");
        result.Totals.Balances.ReservedEnd.Should().Be(400m, "резерв не уменьшается — консервативный free");
    }

    // ---- Область и исключения счетов — как у cash ----

    [Fact]
    public void Reserve_on_an_account_outside_the_scope_is_not_reserved_in_the_scope()
    {
        var outsideAccount = AccountId.New();
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(1000m), Account(500m, outsideAccount, Outside)], [fund],
            [new PlanFundAllocationInput(fund.FundId, Cash, 100m, null), new PlanFundAllocationInput(fund.FundId, outsideAccount, 300m, null)]);

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 100m, 900m));
        var block = result.Reserves.Funds.Single();
        (block.Reserved.Amount, block.ReservedInScope).Should().Be((400m, (decimal?)100m));
    }

    [Fact]
    public void Account_without_rate_is_excluded_together_with_its_reserve()
    {
        var foreign = AccountId.New();
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(1000m), Account(700m, foreign, currency: NoRate)], [fund],
            [new PlanFundAllocationInput(fund.FundId, Cash, 100m, null), new PlanFundAllocationInput(fund.FundId, foreign, 200m, null)]);

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 100m, 900m));
        result.Reserves.Funds.Single().ReservedInScope.Should().BeNull("часть резерва фонда в области без курса");
        result.Exclusions.Should().Contain(e => e.Item.SourceType == PlanExclusionSource.Account && e.Item.AccountId == foreign);
        result.Exclusions.Should().Contain(e => e.Item.SourceType == PlanExclusionSource.FundAllocation && e.Item.AccountId == foreign);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Fund_in_another_currency_shows_its_allocations_in_the_fund_currency()
    {
        var fund = Fund("Евро", currency: Eur, target: 500m);
        var result = Calculate([Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 110m, null)]);

        var block = result.Reserves.Funds.Single();
        block.Reserved.Amount.Should().Be(100m, "110 USD = 100 EUR");
        block.Reserved.ConvertedAmount.Should().Be(110m);
        block.Target.ConvertedAmount.Should().Be(550m);
        block.ReservedInScope.Should().Be(110m);
    }

    // ---- Дефицит free отдельно от cash ----

    [Fact]
    public void Free_can_turn_negative_while_cash_stays_positive()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(500m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)], occurrences: [Plan(D(12, 10), 200m)]);

        var balances = result.Totals.Balances;
        balances.FirstNegativeCashDate.Should().BeNull();
        balances.FirstNegativeFreeDate.Should().Be(D(12, 10));
        balances.MinFree.Should().Be(new PlanDatedAmount(-100m, D(12, 10)));
        var day = result.Forecast.Days.Single(d => d.Date == D(12, 10));
        (day.CashClose, day.ReservedClose, day.FreeClose, day.IsCashNegative, day.IsFreeNegative).Should().Be((300m, 400m, -100m, false, true));
    }

    [Fact]
    public void Past_period_has_no_reserves_block()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            [Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)], from: D(11, 1), to: D(11, 30));

        result.Reserves.Available.Should().BeFalse();
        result.Reserves.Funds.Should().BeEmpty();
        result.Totals.Balances.ReservedEnd.Should().BeNull();
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Unavailable);
    }

    // ---- P2.6: метрика, названная исключением, не бывает Complete ----

    [Fact]
    public void Fund_allocation_without_a_rate_to_the_fund_currency_marks_ReservedBalance_partial_in_a_future_period()
    {
        var fund = Fund("Без курса", currency: NoRate);
        var result = Calculate(
            [Account(1000m)], [fund], [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)],
            from: D(1, 1, 2027), to: D(1, 31, 2027));

        result.Exclusions.Should().Contain(e => e.Item.SourceType == PlanExclusionSource.FundAllocation);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial);
        result.Months.Single().Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial);
        foreach (var metric in result.Exclusions.SelectMany(e => e.Metrics).Distinct())
        {
            result.Totals.StatusOf(metric).Should().NotBe(PlanCoverageStatus.Complete, $"метрика {metric} названа в exclusions");
        }
    }
}

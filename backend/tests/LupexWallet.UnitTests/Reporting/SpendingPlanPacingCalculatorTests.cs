using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// ADR-0019 §4–§6: pure spending-plan calculator. Oracle of the ADR: B = 1000, N = 20 (Dec 1–20) → L = 50; five completed
/// days 30, 65, 45, 60, 20 → spent 220, planned 250, remaining 780, deviation +30, 15 days left, dynamic limit 52.
/// </summary>
public sealed class SpendingPlanPacingCalculatorTests
{
    private static readonly CurrencyId Rub = CurrencyId.New();
    private static readonly CurrencyId Usd = CurrencyId.New();
    private static readonly WalletId WalletA = WalletId.New();
    private static readonly WalletId WalletB = WalletId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Sweets = OperationTypeId.New();
    private static readonly OperationTypeId Transport = OperationTypeId.New();

    private static readonly IReadOnlyList<OperationTypeTreeNode> Tree =
    [
        new(Food, null, OperationKind.Expense, true, "Еда"),
        new(Sweets, Food, OperationKind.Expense, true, "Сладкое"),
        new(Transport, null, OperationKind.Expense, true, "Транспорт"),
    ];

    private static DateOnly Dec(int day) => new(2026, 12, day);

    private static SpendingPlanParameters Plan(
        decimal amount = 1000m, DateOnly? start = null, DateOnly? end = null, DateOnly? finishedOn = null,
        IReadOnlyList<Guid>? wallets = null, IReadOnlyList<Guid>? types = null, CurrencyId? currency = null) =>
        new(SpendingPlanId.New(), "План", currency ?? Rub, amount, start ?? Dec(1), end ?? Dec(20), finishedOn,
            wallets ?? [], types ?? [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    private static OperationFact Expense(
        DateOnly date, decimal amount, CurrencyId? currency = null, WalletId? wallet = null, OperationTypeId? type = null,
        OperationKind kind = OperationKind.Expense, bool deleted = false, OperationId? id = null)
    {
        var c = currency ?? Rub;
        var w = wallet ?? WalletA;
        return new OperationFact(
            id ?? OperationId.New(), kind, kind == OperationKind.Transfer ? null : type ?? Food, amount, c, date, deleted,
            [new PostingFact(AccountId.New(), w, c, -amount, kind == OperationKind.Transfer ? PostingRole.TransferSource : PostingRole.Main)]);
    }

    private static PlanRateTable Rates(CurrencyId target, DateOnly asOf, Action<PlanRateTable.Builder>? setup = null)
    {
        var builder = new PlanRateTable.Builder(target, asOf).WithCode(Usd, "USD").WithCode(Rub, "RUB");
        setup?.Invoke(builder);
        return builder.Build();
    }

    private static SpendingPlanPacingResult Calc(
        SpendingPlanParameters plan, DateOnly asOf, IReadOnlyList<OperationFact> ledger, PlanRateTable? rates = null) =>
        SpendingPlanPacingCalculator.Calculate(plan, asOf, ledger, Tree, rates ?? Rates(plan.CurrencyId, asOf));

    private static IReadOnlyList<OperationFact> OracleLedger() =>
        [Expense(Dec(1), 30m), Expense(Dec(2), 65m), Expense(Dec(3), 45m), Expense(Dec(4), 60m), Expense(Dec(5), 20m)];

    [Fact]
    public void Oracle_FiveCompletedDays_MatchesAdrExample()
    {
        var result = Calc(Plan(), Dec(6), OracleLedger());

        var s = result.Summary;
        s.Status.Should().Be(SpendingPlanPacingStatus.Active);
        s.DaysTotal.Should().Be(20);
        s.DailyLimit.Should().Be(50m);
        s.DaysCompleted.Should().Be(5);
        s.Spent.Should().Be(220m);
        s.PlannedToDate.Should().Be(250m);
        s.Remaining.Should().Be(780m);
        s.Deficit.Should().Be(0m);
        s.DeviationToDate.Should().Be(30m);
        s.DaysLeft.Should().Be(15);
        s.DynamicLimit.Should().Be(52m);
        s.TodaySpent.Should().Be(0m);
        s.TodayAverageLimit.Should().Be(52m);
        s.Partial.Should().BeFalse();

        var completed = result.Days.Take(5).ToList();
        completed.Select(d => d.DailyDeviation).Should().Equal(20m, -15m, 5m, -10m, 30m);
        completed.Select(d => d.CumulativeDeviation).Should().Equal(20m, 5m, 10m, 0m, 30m);
        completed.Select(d => d.State).Should().AllBeEquivalentTo(SpendingPlanDayState.Completed);
        completed[4].DynamicLimit.Should().Be(52m);
        completed[0].DynamicLimit.Should().Be((1000m - 30m) / 19m);
        result.Days.Should().HaveCount(20);
        result.Days[5].State.Should().Be(SpendingPlanDayState.Current);
        result.Days[5].DynamicLimit.Should().BeNull();
        result.Days[6].State.Should().Be(SpendingPlanDayState.Future);
        result.Days[6].Actual.Should().BeNull();
        result.Days[6].ActualCumulative.Should().BeNull();
        result.Days[6].PlannedCumulative.Should().Be(350m);
    }

    [Fact]
    public void CompletedDayWithoutExpenses_IsPresentWithZero()
    {
        var result = Calc(Plan(), Dec(4), [Expense(Dec(2), 10m)]);

        result.Days[0].Actual.Should().Be(0m);
        result.Days[0].DailyDeviation.Should().Be(50m);
        result.Days[2].Actual.Should().Be(0m);
        result.Days[2].ActualCumulative.Should().Be(10m);
    }

    [Fact]
    public void CurrentDay_SpendingOfToday_ReducesRemainingAndTodayAverage()
    {
        var result = Calc(Plan(), Dec(6), [.. OracleLedger(), Expense(Dec(6), 30m)]);

        result.Summary.Spent.Should().Be(250m);
        result.Summary.TodaySpent.Should().Be(30m);
        result.Summary.Remaining.Should().Be(750m);
        result.Summary.TodayAverageLimit.Should().Be(50m); // 750 / 15, today included
        result.Summary.DynamicLimit.Should().Be(52m);      // end of the last completed day — unaffected by today
        result.Summary.DeviationToDate.Should().Be(30m);
        result.Days[5].Actual.Should().Be(30m);
        result.Days[5].CumulativeDeviation.Should().Be(300m - 250m);
    }

    [Fact]
    public void FuturePlan_HasOnlyThePlannedSeries()
    {
        var result = Calc(Plan(start: Dec(10), end: Dec(19)), Dec(6), [Expense(Dec(10), 99m)]);

        result.Summary.Status.Should().Be(SpendingPlanPacingStatus.Future);
        result.Summary.DaysLeft.Should().Be(10);
        result.Summary.DaysCompleted.Should().Be(0);
        result.Summary.Spent.Should().Be(0m);
        result.Summary.Remaining.Should().Be(1000m);
        result.Summary.DynamicLimit.Should().BeNull();
        result.Summary.TodayAverageLimit.Should().BeNull();
        result.Summary.TodaySpent.Should().BeNull();
        result.Days.Should().OnlyContain(d => d.State == SpendingPlanDayState.Future && d.Actual == null);
        result.Days.Last().PlannedCumulative.Should().Be(1000m);
    }

    [Fact]
    public void Overspending_RemainingNegative_DeficitAndZeroTodayAverage()
    {
        var result = Calc(Plan(amount: 100m, start: Dec(1), end: Dec(4)), Dec(3), [Expense(Dec(1), 80m), Expense(Dec(2), 70m)]);

        result.Summary.Remaining.Should().Be(-50m);
        result.Summary.Deficit.Should().Be(50m);
        result.Summary.TodayAverageLimit.Should().Be(0m);
        result.Summary.DynamicLimit.Should().Be(-25m); // (100 − 150) / 2 — shown as is
    }

    [Fact]
    public void ZeroRemaining_TodayAverageIsZero()
    {
        var result = Calc(Plan(amount: 100m, start: Dec(1), end: Dec(4)), Dec(2), [Expense(Dec(1), 100m)]);

        result.Summary.Remaining.Should().Be(0m);
        result.Summary.Deficit.Should().Be(0m);
        result.Summary.TodayAverageLimit.Should().Be(0m);
    }

    [Fact]
    public void LastDay_DynamicLimitOfLastCompletedDayIsNull_NoDivisionByZero()
    {
        var result = Calc(Plan(amount: 100m, start: Dec(1), end: Dec(4)), Dec(10), [Expense(Dec(4), 10m)]);

        result.Summary.Status.Should().Be(SpendingPlanPacingStatus.Completed);
        result.Summary.DaysCompleted.Should().Be(4);
        result.Summary.DaysLeft.Should().Be(0);
        result.Summary.DynamicLimit.Should().BeNull();
        result.Summary.TodayAverageLimit.Should().BeNull();
        result.Days[3].DynamicLimit.Should().BeNull();
    }

    [Fact]
    public void LastDayIsToday_TodayAverageUsesOneDay()
    {
        var result = Calc(Plan(amount: 100m, start: Dec(1), end: Dec(4)), Dec(4), [Expense(Dec(1), 40m), Expense(Dec(4), 10m)]);

        result.Summary.DaysLeft.Should().Be(1);
        result.Summary.TodayAverageLimit.Should().Be(50m);
        result.Summary.DynamicLimit.Should().Be(60m); // (100 − 40) / 1
    }

    [Fact]
    public void EarlyFinish_DaysAfterFinishedOnHidden_FactsThroughFinishedOn()
    {
        var plan = Plan(finishedOn: Dec(3));
        var result = Calc(plan, Dec(8), [Expense(Dec(2), 10m), Expense(Dec(3), 20m), Expense(Dec(4), 500m)]);

        result.Summary.Status.Should().Be(SpendingPlanPacingStatus.Completed);
        result.Summary.DailyLimit.Should().Be(50m); // L of the original N = 20
        result.Days.Should().HaveCount(3);
        result.Days.Should().OnlyContain(d => d.State == SpendingPlanDayState.Completed);
        result.Summary.Spent.Should().Be(30m);
        result.Summary.DaysCompleted.Should().Be(3);
        result.Summary.PlannedToDate.Should().Be(150m);
        result.Summary.DeviationToDate.Should().Be(120m);
        result.Summary.DaysLeft.Should().Be(0);
        result.Summary.TodayAverageLimit.Should().BeNull();
        result.Summary.TodaySpent.Should().BeNull();
    }

    [Fact]
    public void FactWindows_MergeOverlappingAndAdjacent_KeepDistantSeparate_SkipFuture()
    {
        var windows = SpendingPlanPacingCalculator.FactWindows(
            [
                Plan(start: new DateOnly(2024, 3, 1), end: new DateOnly(2024, 3, 31)),
                Plan(start: Dec(1), end: Dec(20)),
                Plan(start: Dec(5), end: Dec(31)),                          // overlaps, cut at asOf
                Plan(start: new DateOnly(2024, 4, 1), end: new DateOnly(2024, 4, 5)),   // adjacent to March
                Plan(start: new DateOnly(2024, 3, 10), end: new DateOnly(2024, 5, 5), finishedOn: new DateOnly(2024, 3, 20)),
                Plan(start: Dec(20), end: Dec(25)),                         // future: no facts
            ],
            Dec(10));

        windows.Should().Equal(
            (new DateOnly(2024, 3, 1), new DateOnly(2024, 4, 5)),
            (Dec(1), Dec(10)));
    }

    [Fact]
    public void EarlyFinishToday_FinishedOnDayIsCompleted_IncludedInPlannedDeviationAndDynamicLimit()
    {
        // R4: a plan finished early today has no current day — FinishedOn = asOf is a completed day.
        var plan = Plan(finishedOn: Dec(3));
        var result = Calc(plan, Dec(3), [Expense(Dec(1), 30m), Expense(Dec(2), 65m), Expense(Dec(3), 45m)]);

        result.Summary.Status.Should().Be(SpendingPlanPacingStatus.Completed);
        result.Days.Should().HaveCount(3);
        result.Days.Should().OnlyContain(d => d.State == SpendingPlanDayState.Completed);
        result.Days[2].DynamicLimit.Should().Be((1000m - 140m) / 17m);
        result.Summary.Spent.Should().Be(140m);
        result.Summary.DaysCompleted.Should().Be(3);
        result.Summary.PlannedToDate.Should().Be(150m);
        result.Summary.DeviationToDate.Should().Be(10m);
        result.Summary.DynamicLimit.Should().Be((1000m - 140m) / 17m);
        result.Summary.DaysLeft.Should().Be(0);
        result.Summary.TodayAverageLimit.Should().BeNull();
        result.Summary.TodaySpent.Should().BeNull();
    }

    [Fact]
    public void MultiCurrency_HistoricalRateOnOperationDate_MissingRateExcludedAndPartial()
    {
        var plan = Plan();
        var rates = Rates(Rub, Dec(6), b => b.WithHistorical(Usd, Dec(1), 90m).WithHistorical(Usd, Dec(3), 100m));
        var noRate = CurrencyId.New();
        var excluded = Expense(Dec(2), 7m, currency: noRate);

        var result = Calc(plan, Dec(6), [Expense(Dec(2), 1m, Usd), Expense(Dec(4), 1m, Usd), excluded], rates);

        result.Days[1].Actual.Should().Be(90m);   // Dec 2: closest earlier rate (Dec 1)
        result.Days[3].Actual.Should().Be(100m);  // Dec 4: rate of Dec 3
        result.Days[1].Partial.Should().BeTrue();
        result.Days[3].Partial.Should().BeFalse();
        result.Summary.Spent.Should().Be(190m);
        result.Summary.Partial.Should().BeTrue();
        result.Exclusions.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            excluded.OperationId, Date = Dec(2), Amount = 7m, CurrencyId = noRate,
        });
    }

    [Fact]
    public void ExpenseWithSeveralPostings_CountedOnceWithTransactionAmount()
    {
        var id = OperationId.New();
        var fact = new OperationFact(
            id, OperationKind.Expense, Food, 100m, Rub, Dec(2), false,
            [
                new PostingFact(AccountId.New(), WalletA, Rub, -60m, PostingRole.Main),
                new PostingFact(AccountId.New(), WalletA, Usd, -0.5m, PostingRole.Spill, 40m, 0.0125m),
            ]);

        var result = Calc(Plan(), Dec(6), [fact, fact]);

        result.Summary.Spent.Should().Be(100m);
    }

    [Fact]
    public void TransfersIncomesCorrectionsAndDeleted_AreNotExpenses()
    {
        var result = Calc(Plan(), Dec(6),
        [
            Expense(Dec(2), 10m, kind: OperationKind.Transfer),
            Expense(Dec(2), 20m, kind: OperationKind.Income),
            Expense(Dec(2), 30m, kind: OperationKind.DeltaAdjustment),
            Expense(Dec(2), 40m, kind: OperationKind.StatedBalanceCorrection),
            Expense(Dec(2), 50m, deleted: true),
            Expense(Dec(2), 5m),
        ]);

        result.Summary.Spent.Should().Be(5m);
    }

    [Fact]
    public void FactsOutsidePeriod_AreIgnored()
    {
        var result = Calc(Plan(start: Dec(2), end: Dec(4)), Dec(10), [Expense(Dec(1), 1m), Expense(Dec(5), 2m), Expense(Dec(3), 4m)]);

        result.Summary.Spent.Should().Be(4m);
    }

    [Fact]
    public void TypeFilter_SelectedNodeWithDescendants()
    {
        var plan = Plan(types: [Food.Value]);
        var result = Calc(plan, Dec(6),
            [Expense(Dec(1), 10m, type: Food), Expense(Dec(1), 20m, type: Sweets), Expense(Dec(1), 40m, type: Transport)]);

        result.Summary.Spent.Should().Be(30m);
    }

    [Fact]
    public void WalletFilter_ByWalletOfThePostings()
    {
        var plan = Plan(wallets: [WalletB.Value]);
        var result = Calc(plan, Dec(6), [Expense(Dec(1), 10m, wallet: WalletA), Expense(Dec(1), 20m, wallet: WalletB)]);

        result.Summary.Spent.Should().Be(20m);
    }

    [Fact]
    public void DailyLimit_IsNotRounded_AndCumulativeUsesUnroundedLimit()
    {
        var result = Calc(Plan(amount: 1000m, start: Dec(1), end: Dec(3)), Dec(1), []);

        result.Summary.DailyLimit.Should().Be(1000m / 3m);
        result.Days[2].PlannedCumulative.Should().Be(3 * (1000m / 3m));
    }

    [Fact]
    public void PlanEndingOnDateOnlyMaxValue_IsCalculatedWithoutOverflow()
    {
        var result = Calc(Plan(start: DateOnly.MaxValue, end: DateOnly.MaxValue), Dec(7), []);

        result.Days.Should().ContainSingle().Which.Date.Should().Be(DateOnly.MaxValue);
        result.Summary.DaysTotal.Should().Be(1);
    }
}

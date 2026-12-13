using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R1a (#77, ADR-0020 §2–§3): numeric oracles of the shared primitives of Reporting with a fixed asOf 2026-12-06 and the
/// calculation currency USD — identity of facts, classification, overdue, valuation, scopes, cash/reserved/free, trajectory —
/// and the same rules through <see cref="FinancialPlanCalculator"/>, which uses them.
/// </summary>
public sealed class ReportingProjectionPrimitivesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId MainActive = AccountId.New();
    private static readonly AccountId MainArchived = AccountId.New();
    private static readonly WalletId ArchivedWallet = WalletId.New();
    private static readonly AccountId ArchivedWalletAccount = AccountId.New();
    private static readonly WalletId PiggyOut = WalletId.New();
    private static readonly AccountId PiggyOutAccount = AccountId.New();
    private static readonly WalletId PiggyIn = WalletId.New();
    private static readonly AccountId PiggyInAccount = AccountId.New();

    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static PlanRateTable Rates() =>
        new PlanRateTable.Builder(Usd, AsOf)
            .WithCode(NoRate, "XTS")
            .WithLatest(Eur, 1.20m, AsOf)
            .WithHistorical(Eur, D(11, 1), 1.10m)
            .WithHistorical(Eur, D(12, 3), 1.15m)
            .Build();

    private static PlanLedgerOperationInput Op(
        PlanLedgerKind kind, DateOnly date, decimal amount, CurrencyId? currency = null, OperationId? id = null, params PlanPostingInput[] postings) =>
        new(id ?? OperationId.New(), kind, date, currency ?? Usd, amount,
            kind is PlanLedgerKind.Income or PlanLedgerKind.Expense ? OperationTypeId.New() : null,
            postings.Length > 0 ? postings : [new PlanPostingInput(MainActive, Main, currency ?? Usd, kind == PlanLedgerKind.Income ? amount : -amount)]);

    private static PlanPostingInput Posting(AccountId account, WalletId wallet, decimal amount, CurrencyId? currency = null) =>
        new(account, wallet, currency ?? Usd, amount);

    /// <summary>Main (in total) with an active and an archived account, an archived wallet in total, a piggy bank out of the total and one in it.</summary>
    private static IReadOnlyList<ScopeWallet> Wallets() =>
    [
        new(Main, IncludeInTotal: true, IsArchived: false, [new(MainActive, false), new(MainArchived, true)]),
        new(ArchivedWallet, IncludeInTotal: true, IsArchived: true, [new(ArchivedWalletAccount, false)]),
        new(PiggyOut, IncludeInTotal: false, IsArchived: false, [new(PiggyOutAccount, false)]),
        new(PiggyIn, IncludeInTotal: true, IsArchived: false, [new(PiggyInAccount, false)]),
    ];

    // ---- Identity: one OperationId is one fact ----

    [Fact]
    public void Multi_posting_spill_expense_is_one_fact_counted_once_by_its_amount()
    {
        var spillId = OperationId.New();
        // Expense 100 USD paid 60 from one account and 40 spilled to another; the ledger lists it twice (linked to a plan and a loan).
        var spill = Op(PlanLedgerKind.Expense, D(12, 3), 100m, id: spillId, postings:
            [Posting(MainActive, Main, -60m), Posting(PiggyInAccount, PiggyIn, -40m)]);
        var facts = FactPolicy.Normalize([spill, spill with { PlannedTransactionId = PlannedTransactionId.New() }, spill with { LoanId = LoanId.New() }]);

        facts.Should().ContainSingle().Which.Identity.Should().Be(MovementIdentity.Fact(spillId));
        FactPolicy.Totals(facts, new PlanValuation(Rates())).Expense.Should().Be(100m);
    }

    [Fact]
    public void Financial_plan_counts_a_repeated_multi_posting_operation_once()
    {
        var op = Op(PlanLedgerKind.Expense, D(12, 3), 100m, postings: [Posting(MainActive, Main, -60m), Posting(MainArchived, Main, -40m)]);
        var result = Calculate(Input([op, op with { FundId = FundId.New() }], PlanScopeKind.IncludedInTotal));

        result.Actual.Should().ContainSingle();
        result.Totals.Actual.Expense.Should().Be(100m);
        result.Totals.Actual.ExpenseHistorical.Should().Be(100m);
    }

    [Fact]
    public void Identities_of_planned_items_include_source_id_and_occurrence_key()
    {
        var plan = PlannedTransactionId.New();
        MovementIdentity.Occurrence(plan, D(12, 1)).Should().Be(MovementIdentity.Occurrence(plan, D(12, 1)));
        MovementIdentity.Occurrence(plan, D(12, 1)).Should().NotBe(MovementIdentity.Occurrence(plan, D(1, 1)));
        var loan = LoanId.New();
        MovementIdentity.LoanItem(loan, 1).Should().NotBe(MovementIdentity.LoanItem(loan, 2));
        MovementIdentity.LoanItem(loan, 1).Source.Should().Be(MovementSource.LoanScheduleItem);
    }

    // ---- Classification: transfers and corrections are not income/expense; reservation is not spending ----

    [Fact]
    public void Transfer_and_corrections_are_neither_income_nor_expense()
    {
        var ledger = new[]
        {
            Op(PlanLedgerKind.Income, D(12, 2), 500m),
            Op(PlanLedgerKind.Expense, D(12, 3), 200m),
            Op(PlanLedgerKind.Transfer, D(12, 3), 300m, postings: [Posting(MainActive, Main, -300m), Posting(PiggyInAccount, PiggyIn, 300m)]),
            Op(PlanLedgerKind.StatedBalanceCorrection, D(12, 4), -50m),
            Op(PlanLedgerKind.DeltaAdjustment, D(12, 4), 20m),
        };

        var totals = FactPolicy.Totals(FactPolicy.Normalize(ledger), new PlanValuation(Rates()));

        totals.Income.Should().Be(500m);
        totals.Expense.Should().Be(200m);
        MovementClassifier.Of(PlanLedgerKind.Transfer).Should().Be(MovementClass.Transfer);
        MovementClassifier.Of(PlanLedgerKind.StatedBalanceCorrection).Should().Be(MovementClass.Correction);
        MovementClassifier.Of(PlanLedgerKind.DeltaAdjustment).Should().Be(MovementClass.Correction);
        MovementClassifier.IsSpending(MovementClass.Expense).Should().BeTrue();
        new[] { MovementClass.Income, MovementClass.Transfer, MovementClass.Correction, MovementClass.Reservation }
            .Should().OnlyContain(c => !MovementClassifier.IsSpending(c));
        MovementClassifier.CashSign(MovementClass.Reservation).Should().Be(0m);
    }

    [Fact]
    public void Financial_plan_actual_ignores_transfer_and_corrections()
    {
        var ledger = new[]
        {
            Op(PlanLedgerKind.Income, D(12, 2), 500m),
            Op(PlanLedgerKind.Expense, D(12, 3), 200m),
            Op(PlanLedgerKind.Transfer, D(12, 3), 300m, postings: [Posting(MainActive, Main, -300m), Posting(PiggyOutAccount, PiggyOut, 300m)]),
            Op(PlanLedgerKind.StatedBalanceCorrection, D(12, 4), -50m),
        };

        var result = Calculate(Input(ledger, PlanScopeKind.IncludedInTotal));

        result.Totals.Actual.Income.Should().Be(500m);
        result.Totals.Actual.Expense.Should().Be(200m);
        result.Actual.Should().HaveCount(2);
    }

    // ---- Overdue: carried to asOf once; only the remainder of a partially executed occurrence ----

    [Fact]
    public void Overdue_policy_carries_remaining_to_asOf_and_drops_fully_executed()
    {
        OverduePolicy.ProjectionDate(D(12, 1), 70m, AsOf).Should().Be(AsOf);
        OverduePolicy.ProjectionDate(D(12, 9), 70m, AsOf).Should().Be(D(12, 9));
        OverduePolicy.ProjectionDate(D(12, 1), 0m, AsOf).Should().BeNull();
        OverduePolicy.IsOverdue(D(12, 1), 70m, AsOf).Should().BeTrue();
        OverduePolicy.IsOverdue(AsOf, 70m, AsOf).Should().BeFalse();
        OverduePolicy.IsOverdue(D(12, 1), 0m, AsOf).Should().BeFalse();
    }

    [Fact]
    public void Same_occurrence_listed_twice_is_forecast_once_with_its_remainder()
    {
        var plan = PlannedTransactionId.New();
        // Planned 100 on 02.12, executed 30: the remaining 70 is forecast on asOf; the second copy (e.g. read by two ranges) is dropped.
        var movement = ForecastMovementPolicy.FromOccurrence(plan, D(12, 2), D(12, 2), PlanDirection.Expense, 70m, Usd, Main, AsOf);
        var movements = ForecastMovementPolicy.Distinct([movement, movement! with { }, null]);

        var single = movements.Should().ContainSingle().Subject;
        single.ProjectionDate.Should().Be(AsOf);
        single.IsOverdue.Should().BeTrue();
        single.SignedAmount.Should().Be(-70m);
        ForecastMovementPolicy.FromOccurrence(plan, D(12, 2), D(12, 2), PlanDirection.Expense, 0m, Usd, Main, AsOf).Should().BeNull();
    }

    [Fact]
    public void Financial_plan_forecasts_only_the_remainder_of_a_partially_executed_overdue_occurrence_once()
    {
        var plan = PlannedTransactionId.New();
        var occurrence = new PlanOccurrenceInput(
            plan, D(12, 2), D(12, 2), OperationTypeId.New(), PlanDirection.Expense, Usd, Main, false,
            PlanItemStatus.PartiallyExecuted, 100m, 30m, 70m, 0m, 0m, [new PlanExecutionInput(OperationId.New(), D(12, 2), 30m, true)]);

        var result = Calculate(Input([], PlanScopeKind.IncludedInTotal, occurrences: [occurrence, occurrence]));

        var forecast = result.Forecast.Movements.Should().ContainSingle().Subject;
        forecast.ProjectionDate.Should().Be(AsOf);
        forecast.Amount.Amount.Should().Be(70m);
        result.Totals.Forecast.Expense.Should().Be(70m);
        result.Totals.Forecast.CarriedOverdueExpense.Should().Be(70m);
        // Cash of the scope (1000 active + 200 archived account + 300 archived wallet + 50 piggy in) − 70 on asOf.
        result.Totals.Balances.CashEnd.Should().Be(1550m - 70m);
    }

    // ---- Valuation: historical rate for facts, partial (not zero) without a rate ----

    [Fact]
    public void Facts_are_valued_by_the_historical_rate_and_a_missing_rate_is_partial_not_zero()
    {
        var ledger = new[]
        {
            Op(PlanLedgerKind.Expense, D(12, 4), 100m, Eur), // historical 03.12 → 1.15 (latest 1.20 is not used)
            Op(PlanLedgerKind.Expense, D(11, 15), 10m, Eur), // historical 01.11 → 1.10
            Op(PlanLedgerKind.Expense, D(12, 4), 999m, NoRate),
        };

        var totals = FactPolicy.Totals(FactPolicy.Normalize(ledger), new PlanValuation(Rates()));

        totals.Expense.Should().Be(115m + 11m);
        totals.IsPartial.Should().BeTrue();
        totals.Excluded.Should().ContainSingle().Which.Operation.Amount.Should().Be(999m);
    }

    [Fact]
    public void Position_leaves_an_account_without_rate_out_and_marks_partial()
    {
        var position = PositionPolicy.Calculate(
            [
                new PositionAccount(Main, MainActive, Usd, 1000m, 300m),
                new PositionAccount(Main, MainArchived, Eur, 100m, 200m),
                new PositionAccount(PiggyIn, PiggyInAccount, NoRate, 5000m, 0m),
            ],
            c => c == Usd ? 1m : c == Eur ? 1.10m : null);

        position.Cash.Should().Be(1110m);
        position.Reserved.Should().Be(520m);
        position.Free.Should().Be(590m);
        position.Deficit.Should().Be(110m); // EUR account: reserved 200 − balance 100 = 100 EUR × 1.10; USD surplus does not cover it
        position.IsPartial.Should().BeTrue();
        position.Excluded.Should().ContainSingle().Which.AccountId.Should().Be(PiggyInAccount);
    }

    // ---- Scopes ----

    [Fact]
    public void Legacy_scope_keeps_archived_accounts_and_wallets_of_the_total_and_excludes_piggy_bank_out_of_total()
    {
        var scope = ReportingScopePolicy.Resolve(PlanScopeKind.IncludedInTotal, Wallets());

        scope.WalletIds.Should().BeEquivalentTo([Main, ArchivedWallet, PiggyIn]);
        scope.OutsideWalletIds.Should().BeEquivalentTo([PiggyOut]);
        scope.ExcludedAccounts.Should().BeEmpty();
        scope.ContainsAccount(Main, MainArchived).Should().BeTrue();
        scope.ContainsAccount(ArchivedWallet, ArchivedWalletAccount).Should().BeTrue();
        scope.ContainsAccount(PiggyOut, PiggyOutAccount).Should().BeFalse();
    }

    [Fact]
    public void SpendableIncluded_drops_archived_accounts_and_wallets_and_takes_piggy_bank_only_by_IncludeInTotal()
    {
        var scope = ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets());

        scope.WalletIds.Should().BeEquivalentTo([Main, PiggyIn]);
        scope.OutsideWalletIds.Should().BeEquivalentTo([ArchivedWallet, PiggyOut]);
        scope.ContainsAccount(Main, MainActive).Should().BeTrue();
        scope.ContainsAccount(Main, MainArchived).Should().BeFalse();
        scope.ContainsAccount(ArchivedWallet, ArchivedWalletAccount).Should().BeFalse();
        scope.ContainsAccount(PiggyOut, PiggyOutAccount).Should().BeFalse();
        scope.ContainsAccount(PiggyIn, PiggyInAccount).Should().BeTrue();
        scope.MembershipOf(null).Should().Be(PlanScopeMembership.InScope);
        scope.MembershipOf(ArchivedWallet).Should().Be(PlanScopeMembership.OutsideScope);
    }

    [Fact]
    public void Financial_plan_position_differs_by_scope_and_reserves_are_not_free()
    {
        // Balances: active 1000 (reserve 400), archived account 200, archived wallet 300, piggy out 7000, piggy in 50.
        var legacy = Calculate(Input([], PlanScopeKind.IncludedInTotal));
        var spendable = Calculate(Input([], PlanScopeKind.SpendableIncluded));

        legacy.Position.Should().Be(new PlanPosition(AsOf, 1550m, 400m, 1150m));
        spendable.Position.Should().Be(new PlanPosition(AsOf, 1050m, 400m, 650m));
        spendable.ScopeKind.Should().Be(PlanScopeKind.SpendableIncluded);
    }

    [Fact]
    public void SpendableIncluded_does_not_count_an_expense_posted_on_an_archived_account()
    {
        var onArchived = Op(PlanLedgerKind.Expense, D(12, 2), 25m, postings: [Posting(MainArchived, Main, -25m)]);
        var onActive = Op(PlanLedgerKind.Expense, D(12, 2), 10m);

        Calculate(Input([onArchived, onActive], PlanScopeKind.IncludedInTotal)).Totals.Actual.Expense.Should().Be(35m);
        Calculate(Input([onArchived, onActive], PlanScopeKind.SpendableIncluded)).Totals.Actual.Expense.Should().Be(10m);
    }

    [Fact]
    public void SpendableIncluded_reconciles_a_spill_posting_on_an_active_account_of_an_expense_whose_primary_is_archived()
    {
        // Expense 100: 60 from the archived account (primary posting), 40 spilled to the active one. The fact is out of the
        // scope, but the active account really lost 40, and the bridge must still close without an unexplained line.
        var expense = Op(PlanLedgerKind.Expense, D(12, 2), 100m,
            postings: [Posting(MainArchived, Main, -60m), Posting(MainActive, Main, -40m)]);
        var input = Input([expense], PlanScopeKind.SpendableIncluded);
        var closings = input.ClosingBalances.ToDictionary(
            kv => kv.Key,
            kv => kv.Key.AccountId == MainActive && kv.Key.Date >= D(12, 2) ? kv.Value - 40m : kv.Value);

        var reconciliation = Calculate(input with { ClosingBalances = closings }).Reconciliation!;

        reconciliation.Expense.Should().Be(0m);
        reconciliation.Lines.Should().NotContain(l => l.Kind == PlanReconciliationKind.Unexplained);
        (reconciliation.Opening + reconciliation.Income - reconciliation.Expense + reconciliation.Lines.Sum(l => l.Amount))
            .Should().Be(reconciliation.Closing);
    }

    // ---- Trajectory: cash / reserved / free ----

    [Fact]
    public void Trajectory_gives_cash_reserved_free_of_any_day_minimum_and_negative_periods()
    {
        var trajectory = ProjectionTrajectory.Build(AsOf, 1000m, 200m,
        [
            new TrajectoryChange(D(12, 15), -1500m),
            new TrajectoryChange(AsOf, -300m),
            new TrajectoryChange(D(12, 12), 0m, 400m), // planned reserve: cash unchanged, free −400
            new TrajectoryChange(D(12, 10), 500m),
            new TrajectoryChange(D(12, 20), 900m),
        ]);

        trajectory.FreeNow.Should().Be(800m);
        trajectory.Points(D(12, 31)).Select(p => (p.Date, p.Cash, p.Reserved, p.Free)).Should().Equal(
            (AsOf, 700m, 200m, 500m),
            (D(12, 10), 1200m, 200m, 1000m),
            (D(12, 12), 1200m, 600m, 600m),
            (D(12, 15), -300m, 600m, -900m),
            (D(12, 20), 600m, 600m, 0m));
        trajectory.CashAt(D(12, 14)).Should().Be(1200m);
        trajectory.FreeAt(D(12, 31)).Should().Be(0m);
        var minimum = trajectory.Minimum(AsOf, D(12, 31))!;
        (minimum.Cash, minimum.CashDate, minimum.Free, minimum.FreeDate).Should().Be((-300m, D(12, 15), -900m, D(12, 15)));
        minimum.FirstNegativeCash.Should().Be(D(12, 15));
        trajectory.NegativeCashPeriods(D(12, 31)).Should().Equal((D(12, 15), D(12, 19)));
        trajectory.Daily(AsOf, D(12, 31)).Should().HaveCount(26);
    }

    [Fact]
    public void Cash_flow_forecast_calculator_uses_the_shared_trajectory()
    {
        var movements = new[]
        {
            Move(D(12, 10), -150m),
            Move(D(12, 10), 50m),
            Move(D(12, 20), 200m),
        };

        var projection = CashFlowForecastCalculator.Project(AsOf, D(12, 31), 80m, movements);

        projection.Days.Select(d => (d.Date, d.NetChange, d.ExpectedBalance)).Should().Equal(
            (AsOf, 0m, 80m), (D(12, 10), -100m, -20m), (D(12, 20), 200m, 180m));
        projection.MinBalance.Should().Be(-20m);
        projection.NegativePeriods.Should().Equal(new NegativePeriodDto(D(12, 10), D(12, 19)));
        projection.EndBalance.Should().Be(180m);
    }

    // ---- Projection service (R1b/R2 entry point) ----

    [Fact]
    public void Projection_expands_the_plan_trajectory_into_days_with_the_same_closing_free()
    {
        var income = new PlanOccurrenceInput(
            PlannedTransactionId.New(), D(12, 10), D(12, 10), OperationTypeId.New(), PlanDirection.Income, Usd, Main, false,
            PlanItemStatus.Expected, 500m, 0m, 500m, 0m, 0m, []);
        var rent = new PlanOccurrenceInput(
            PlannedTransactionId.New(), D(12, 10), D(12, 10), OperationTypeId.New(), PlanDirection.Expense, Usd, null, false,
            PlanItemStatus.Expected, 800m, 0m, 800m, 0m, 0m, []);
        var input = Input([], PlanScopeKind.SpendableIncluded, occurrences: [income, rent]);
        var plan = Calculate(input);

        var projection = FinancialProjectionService.Project(new FinancialPlanView(plan, input.Scope, true));

        projection.Days.Should().HaveCount(26);
        projection.Now.Free.Should().Be(650m);
        var tenth = projection.Days.Single(d => d.Date == D(12, 10));
        (tenth.Cash, tenth.Reserved, tenth.Free).Should().Be((750m, 400m, 350m));
        tenth.IntradayMinFree.Should().Be(650m - 800m); // rent before income
        projection.Days[^1].Free.Should().Be(plan.Totals.Balances.FreeEnd);
        projection.FreeCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- Helpers ----

    private static ForecastMovementDto Move(DateOnly date, decimal amount) =>
        new(amount >= 0m ? MovementKinds.PlannedIncome : MovementKinds.PlannedExpense, date, date, false, amount, Guid.Empty, amount,
            null, null, null, null);

    private static FinancialPlanInput Input(
        IReadOnlyList<PlanLedgerOperationInput> ledger, PlanScopeKind scope, IReadOnlyList<PlanOccurrenceInput>? occurrences = null)
    {
        var start = new DateOnly(2020, 1, 1);
        var accounts = new List<PlanAccountInput>
        {
            new(MainActive, Main, Usd, 1000m, 0m, start),
            new(MainArchived, Main, Usd, 200m, 0m, start, IsArchived: true),
            new(ArchivedWalletAccount, ArchivedWallet, Usd, 300m, 0m, start, IsArchived: true),
            new(PiggyOutAccount, PiggyOut, Usd, 7000m, 0m, start),
            new(PiggyInAccount, PiggyIn, Usd, 50m, 0m, start),
        };
        var from = D(12, 1);
        var to = D(12, 31);
        var closings = new Dictionary<PlanAccountDate, decimal>();
        foreach (var date in FinancialPlanCalculator.RequiredClosingDates(from, to, AsOf))
        {
            foreach (var account in accounts)
            {
                closings[new PlanAccountDate(account.AccountId, date)] = account.CurrentBalance;
            }
        }

        return new FinancialPlanInput(
            AsOf, from, to, ReportingScopePolicy.Resolve(scope, Wallets()), accounts, closings,
            occurrences ?? [], [], ledger, [new PlanFundAllocationInput(FundId.New(), MainActive, 400m, null)]);
    }

    private static FinancialPlanResult Calculate(FinancialPlanInput input) => FinancialPlanCalculator.Calculate(input, Rates());
}

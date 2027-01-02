using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Completeness of a metric (FinancialPlanMetricCoverage.status).</summary>
public enum PlanCoverageStatus
{
    Complete,
    Partial,
    Unavailable,
}

/// <summary>How a balance point is obtained (FinancialPlanBalances.startBasis / endBasis).</summary>
public enum PlanBalanceBasis
{
    HistoricalClose,
    ProjectedClose,
}

/// <summary>Reconciliation line kind (FinancialPlanReconciliationLine.kind; ADR-0017 §5).</summary>
public enum PlanReconciliationKind
{
    /// <summary>The net valued movement of the in-scope accounts by transfers that cross the scope boundary.</summary>
    TransfersAcrossScope,

    /// <summary>
    /// Transfers inside the scope: the conversion difference and the transfer fees (issue #120) — the net valued postings,
    /// so a fee F lowers it by F once and is never an expense.
    /// </summary>
    TransferConversionDifference,
    DeltaAdjustments,
    StatedBalanceCorrections,
    OpeningBalancesOfNewAccounts,
    PostingValuationDifference,
    Revaluation,
    Unexplained,
}

public sealed record PlanDatedAmount(decimal? Amount, DateOnly? Date);

/// <summary>What a coverage reason is (#142, ADR-0031): the interface warns only about <see cref="Problem"/> and <see cref="RateMissing"/>.</summary>
public enum PlanReasonKind
{
    /// <summary>A real gap the user can remove (a loan without a schedule, overlapping budgets, a payment without an account…).</summary>
    Problem,

    /// <summary>Amounts left out for a missing rate: <see cref="PlanCoverageReason.ExclusionIds"/> name them (exclusions[]).</summary>
    RateMissing,

    /// <summary>A consequence of the reasons of another metric (the forecast of a balance is incomplete because the forecast is).</summary>
    Derived,

    /// <summary>
    /// A regular limit of the model that needs no action (the reserve history is not stored, a future period is not reconciled):
    /// it is told at the value, never as a warning.
    /// </summary>
    Limitation,
}

/// <summary>The value of a metric a reason is about (#142): the whole metric, or only its value at the start of the period.</summary>
public enum PlanReasonScope
{
    Metric,
    Start,
}

/// <summary>
/// A structured coverage reason (#142, ADR-0031; FinancialPlanCoverageReason): a stable <paramref name="Code"/>, the sentence of the
/// server and the kind. Clients never parse <paramref name="Text"/>.
/// </summary>
public sealed record PlanCoverageReason(string Code, string Text, PlanReasonKind Kind)
{
    public PlanReasonScope Scope { get; init; } = PlanReasonScope.Metric;

    /// <summary>The exclusions (<see cref="PlanExclusion.Id"/>) behind a rate reason; empty otherwise.</summary>
    public IReadOnlyList<int> ExclusionIds { get; init; } = [];

    /// <summary>The currency without a rate to the calculation currency when the reason is not an exclusion (an assignment, a debt budget).</summary>
    public CurrencyId? RateCurrencyId { get; init; }

    /// <summary>#160: the other side of the pair without a rate (a reserve reason: From = RateCurrencyId, To = this).</summary>
    public CurrencyId? RateToCurrencyId { get; init; }

    /// <summary>#160: the amount (in RateCurrencyId) the missing rate leaves unvalued; null — not a reserve pair reason.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The saved plan and its entry the reason is about (an assignment, a budget item).</summary>
    public Guid? PlanId { get; init; }
    public Guid? EntryId { get; init; }

    /// <summary>A reason without a code of its own (tests, legacy callers): a problem with the given sentence.</summary>
    public static implicit operator PlanCoverageReason(string text) => new(PlanReasonCodes.Other, text, PlanReasonKind.Problem);

    /// <summary>The same reason with more exclusions (one sentence per metric).</summary>
    public PlanCoverageReason WithExclusions(IEnumerable<int> ids) =>
        this with { ExclusionIds = ExclusionIds.Concat(ids).Distinct().Order().ToList() };
}

/// <summary>Stable codes of <see cref="PlanCoverageReason"/> (docs/api/openapi.yaml, FinancialPlanCoverageReason.code).</summary>
public static class PlanReasonCodes
{
    public const string Other = "Other";
    public const string RateMissing = "RateMissing";
    public const string ForecastIncomplete = "ForecastIncomplete";
    public const string ReserveHistoryNotStored = "ReserveHistoryNotStored";
    public const string FutureNotReconciled = "FutureNotReconciled";
    public const string LoanUnscheduled = "LoanUnscheduled";
    public const string UnassignedPlans = "UnassignedPlans";
    public const string PlanConflict = "PlanConflict";
    public const string AssignmentRateMissing = "AssignmentRateMissing";
    public const string DebtBudgetRateMissing = "DebtBudgetRateMissing";
    public const string BudgetRateMissing = "BudgetRateMissing";
    public const string BudgetsOverlap = "BudgetsOverlap";
    public const string LoanWithoutExpenseType = "LoanWithoutExpenseType";
    public const string PossibleLoanDuplicate = "PossibleLoanDuplicate";
    public const string ReserveReleaseAccountUnknown = "ReserveReleaseAccountUnknown";
    /// <summary>#160 (ADR-0032 §3): a pair without a rate in the reserve coverage now — pair and amount, the reserve is not zero.</summary>
    public const string ReserveRateMissing = "ReserveRateMissing";
    /// <summary>#160 (ADR-0032 §4): a forecast release without a rate — pair and amount of the payment, the reserve is not released.</summary>
    public const string ReserveReleaseRateMissing = "ReserveReleaseRateMissing";
    public const string RowsNotReconciled = "RowsNotReconciled";
    public const string ItemUnavailable = "ItemUnavailable";
    public const string DirectionUnknown = "DirectionUnknown";
}

/// <summary>
/// Completeness of a metric. <see cref="Details"/> are the structured reasons; <see cref="Reasons"/> — their sentences (the
/// legacy field of the contract).
/// </summary>
public sealed record PlanMetricCoverage(PlanMetric Metric, PlanCoverageStatus Status, IReadOnlyList<PlanCoverageReason> Details)
{
    public IReadOnlyList<string> Reasons { get; } = Details.Select(d => d.Text).ToList();
}

/// <summary>
/// Schedule totals in the calculation currency (FinancialPlanScheduleTotals). Identity:
/// <c>Assigned + Overpaid = Executed + Remaining + Cancelled</c> per direction; LoanOverLimit is outside it.
/// </summary>
public sealed record PlanScheduleTotals(
    decimal AssignedIncome,
    decimal AssignedExpense,
    decimal CancelledIncome,
    decimal CancelledExpense,
    decimal LoanOverLimit,
    decimal ExecutedIncome,
    decimal ExecutedExpense,
    decimal OverpaidIncome,
    decimal OverpaidExpense,
    decimal RemainingIncome,
    decimal RemainingExpense,
    decimal OverdueIncome,
    decimal OverdueExpense)
{
    public static readonly PlanScheduleTotals Zero = new(0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);

    /// <summary>
    /// Totals of schedule items in the calculation currency: the sum of the valued items only (an item without a rate
    /// is in the exclusions). LoanUnscheduled items must not be passed (they are not part of the calendar totals).
    /// </summary>
    public static PlanScheduleTotals Of(IEnumerable<PlanScheduleItemResult> items)
    {
        var valued = items.Where(i => i.IsValued).ToList();

        decimal Sum(PlanDirection direction, Func<PlanScheduleItemResult, PlanAmount> amount) =>
            valued.Where(i => i.Direction == direction).Sum(i => amount(i).ConvertedAmount!.Value);

        decimal Overdue(PlanDirection direction) =>
            valued.Where(i => i.Direction == direction && i.IsOverdue).Sum(i => i.Remaining.ConvertedAmount!.Value);

        return new PlanScheduleTotals(
            Sum(PlanDirection.Income, i => i.Assigned),
            Sum(PlanDirection.Expense, i => i.Assigned),
            Sum(PlanDirection.Income, i => i.Cancelled),
            Sum(PlanDirection.Expense, i => i.Cancelled),
            valued.Sum(i => i.OverLimit.ConvertedAmount!.Value),
            Sum(PlanDirection.Income, i => i.Executed),
            Sum(PlanDirection.Expense, i => i.Executed),
            Sum(PlanDirection.Income, i => i.Overpaid),
            Sum(PlanDirection.Expense, i => i.Overpaid),
            Sum(PlanDirection.Income, i => i.Remaining),
            Sum(PlanDirection.Expense, i => i.Remaining),
            Overdue(PlanDirection.Income),
            Overdue(PlanDirection.Expense));
    }

    public decimal ActiveIncome => AssignedIncome - CancelledIncome;
    public decimal ActiveExpense => AssignedExpense - CancelledExpense;
    public decimal NetPlannedFlow => ActiveIncome - ActiveExpense;
}

/// <summary>Actual cash flow by operation date (FinancialPlanActualTotals).</summary>
public sealed record PlanActualTotals(decimal Income, decimal Expense, decimal IncomeHistorical, decimal ExpenseHistorical);

/// <summary>Still expected movements of the trajectory (FinancialPlanForecastTotals).</summary>
/// <param name="BudgetExpense">Σ daily shares of the budget estimates in the segment from asOf (ADR-0017 §13); 0 at scope=Wallets.</param>
/// <param name="ExpectedExpense">Actual expense + <paramref name="Expense"/> + <paramref name="BudgetExpense"/>.</param>
/// <param name="PlannedReserve">Σ covered parts of the reserve plan occurrences in the segment from asOf (ADR-0017 §14): reserved ↑, free ↓.</param>
/// <param name="PlannedReserveShortfall">Σ shortfalls of these occurrences — not a reserve.</param>
public sealed record PlanForecastTotals(
    decimal Income,
    decimal Expense,
    decimal BudgetExpense,
    decimal ExpectedIncome,
    decimal ExpectedExpense,
    decimal CarriedOverdueIncome,
    decimal CarriedOverdueExpense,
    decimal PlannedReserve,
    decimal PlannedReserveShortfall);

/// <summary>
/// Balances of a period (FinancialPlanBalances). Reserved/free of a historical point are null (no reserve history);
/// free is the conservative "reserve not released" estimate of the base mode (ADR-0017 §7).
/// </summary>
public sealed record PlanBalances(
    PlanBalanceBasis StartBasis,
    PlanBalanceBasis EndBasis,
    decimal? CashStart,
    decimal? CashEnd,
    decimal? ReservedStart,
    decimal? ReservedEnd,
    decimal? FreeStart,
    decimal? FreeEnd,
    decimal? OtherCashChanges,
    PlanDatedAmount MinCash,
    PlanDatedAmount MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate)
{
    /// <summary>
    /// #142: why <see cref="ReservedStart"/> and <see cref="FreeStart"/> are null while the period is not a past one (the current
    /// period: the reserve history is not stored). It is a property of the start values only — the coverage of the balances at
    /// the end of the period does not carry it.
    /// </summary>
    public PlanCoverageReason? ReservedStartReason { get; init; }
}

public sealed record PlanTotals(
    PlanScheduleTotals Schedule,
    PlanActualTotals Actual,
    PlanForecastTotals Forecast,
    PlanBalances Balances,
    IReadOnlyList<PlanMetricCoverage> Coverage)
{
    public PlanCoverageStatus StatusOf(PlanMetric metric) => Coverage.Single(c => c.Metric == metric).Status;
}

/// <summary>Group of a matrix row (FinancialPlanMonthRow.groupKind).</summary>
public enum PlanRowGroupKind
{
    OperationType,
    Loan,
    Budget,
}

/// <summary>
/// A matrix row (FinancialPlanMonthRow): the items of a month of one operation type or one loan, in the calculation
/// currency. Assigned/Executed/Remaining — schedule items of the scope by effective date; Actual — income/expense
/// transactions of the month (Latest basis; a loan payment goes to the loan row); Forecast — still expected movements
/// of the trajectory with projection date in [max(from, asOf), to]. The rows of a month add up to its totals.
/// </summary>
public sealed record PlanMonthRow(
    PlanRowGroupKind GroupKind,
    PlanDirection Direction,
    OperationTypeId? OperationTypeId,
    LoanId? LoanId,
    decimal Assigned,
    decimal Executed,
    decimal Remaining,
    decimal Actual,
    decimal Forecast,
    ExpenseCategoryId? ExpenseCategoryId = null);

/// <summary>A calendar month of the period, clipped by From/To (FinancialPlanMonth).</summary>
public sealed record PlanMonth(string Month, DateOnly From, DateOnly To, PlanTimeframe Timeframe, PlanTotals Totals, IReadOnlyList<PlanMonthRow> Rows);

/// <summary>Position on asOf (FinancialPlanPosition): current balances of the scope by Latest rates.</summary>
public sealed record PlanPosition(DateOnly Date, decimal Cash, decimal Reserved, decimal Free)
{
    /// <summary>
    /// R2: Σ account deficits of the scope (a reserve above the account balance, ADR-0012 М3) — the main page shows it; not part of
    /// the financial-plan response.
    /// </summary>
    public decimal Deficit { get; init; }
}

public sealed record PlanExecutionResult(OperationId OperationId, DateOnly? OperationDate, PlanAmount Amount, bool IsCounted);

/// <summary>A scheduled item with valued amounts (FinancialPlanScheduleItem).</summary>
public sealed record PlanScheduleItemResult(
    PlanScheduleSourceType SourceType,
    PlanDirection Direction,
    CurrencyId CurrencyId,
    PlannedTransactionId? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    LoanId? LoanId,
    string? LoanName,
    int? Position,
    OperationTypeId? OperationTypeId,
    WalletId? WalletId,
    PlanScopeMembership ScopeMembership,
    DateOnly? OriginalDate,
    DateOnly? EffectiveDate,
    DateOnly? ProjectionDate,
    PlanItemStatus Status,
    PlanItemStatus? OriginalStatus,
    bool IsOverdue,
    bool PlanFinished,
    bool IsMoved,
    bool IsAmountChanged,
    PlanAmount OriginalAmount,
    PlanAmount Assigned,
    PlanAmount Executed,
    PlanAmount Remaining,
    PlanAmount Cancelled,
    PlanAmount Overpaid,
    PlanAmount OverLimit,
    IReadOnlyList<PlanExecutionResult> Executions)
{
    /// <summary>False when the item has no rate to the calculation currency (it is in the exclusions).</summary>
    public bool IsValued => Assigned.ConvertedAmount is not null;
}

/// <summary>An undated loan obligation (scheduled.undatedLoanObligations).</summary>
public sealed record PlanUndatedLoanObligation(
    LoanId LoanId,
    string LoanName,
    CurrencyId CurrencyId,
    PlanAmount Unscheduled,
    PlanAmount UnscheduledPaid,
    PlanAmount UnscheduledRemaining,
    PlanAmount Overpaid);

/// <summary>A day of the calendar (FinancialPlanScheduleDay): schedule items of the scope with this effective date.</summary>
public sealed record PlanScheduleDay(DateOnly Date, PlanScheduleTotals Totals, int ItemCount, int ExcludedItemCount);

/// <summary>Period totals of one planned transaction of the scope (FinancialPlanSchedulePlanTotals).</summary>
public sealed record PlanSchedulePlanTotals(PlannedTransactionId PlannedTransactionId, PlanScheduleTotals Totals, int ExcludedItemCount);

/// <summary>Schedule detail (FinancialPlanScheduled).</summary>
public sealed record PlanScheduled(
    IReadOnlyList<PlanScheduleItemResult> Items,
    IReadOnlyList<PlanScheduleDay> Days,
    IReadOnlyList<PlanSchedulePlanTotals> ByPlan,
    PlanScheduleTotals OutsideScope,
    PlanScheduleTotals Unassigned,
    IReadOnlyList<PlanUndatedLoanObligation> UndatedLoanObligations);

/// <summary>An income or expense transaction of the period in the scope (FinancialPlanActualItem).</summary>
public sealed record PlanActualItem(
    OperationId OperationId,
    PlanDirection Kind,
    OperationTypeId? OperationTypeId,
    DateOnly OperationDate,
    WalletId WalletId,
    CurrencyId CurrencyId,
    PlanAmount Amount,
    PlanAmount AmountHistorical,
    PlannedTransactionId? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    LoanId? LoanId,
    FundId? FundId);

/// <summary>Reserve release status of a forecast movement (ADR-0017 §7).</summary>
public enum PlanReserveReleaseStatus
{
    NotLinked,
    Released,
    UnknownSource,
}

/// <summary>
/// A still expected movement (FinancialPlanForecastMovement). InScope movements form the cash trajectory;
/// Unassigned ones (scope=Wallets: walletless plans and loan payments) are listed but are not part of it.
/// </summary>
public sealed record PlanForecastMovement(
    PlanScheduleSourceType SourceType,
    PlanDirection Direction,
    CurrencyId CurrencyId,
    PlannedTransactionId? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    LoanId? LoanId,
    int? Position,
    OperationTypeId? OperationTypeId,
    WalletId? WalletId,
    PlanScopeMembership ScopeMembership,
    DateOnly OriginalDate,
    DateOnly EffectiveDate,
    DateOnly ProjectionDate,
    bool IsOverdue,
    PlanAmount Amount,
    PlanReserveReleaseStatus ReserveRelease)
{
    /// <summary>
    /// R1b (ADR-0020 §2): releases of a payment with a known account (status Released): per fund, on the payment account, in
    /// the account currency (valued in the calculation currency). Empty otherwise.
    /// </summary>
    public IReadOnlyList<PlanMovementRelease> Releases { get; init; } = [];

    /// <summary>
    /// #160 (contract acceptance, #174): the pairs without a rate of the forecast release of this payment and the amounts — an
    /// incomplete estimate (nothing released, the reserve stays), never a false zero.
    /// </summary>
    public IReadOnlyList<Funds.Application.MissingCoverageRate> ReleaseMissingRates { get; init; } = [];

    /// <summary>Released reserve in the calculation currency (reserved ↓, free ↑ by it on the projection date).</summary>
    public decimal ReleasedConverted => Releases.Sum(r => r.Amount.ConvertedAmount ?? 0m);

    /// <summary>Signed converted amount: positive inflow, negative outflow.</summary>
    public decimal SignedConverted => Direction == PlanDirection.Income ? Amount.ConvertedAmount!.Value : -Amount.ConvertedAmount!.Value;
}

/// <summary>A release of a fund reserve by a forecast payment on its known account (FinancialPlanForecastMovement.reserveRelease.releases[]).</summary>
/// <summary>
/// A forecast release of a reserve by a payment: the fund, the debited account and the released amount in the payment currency
/// (<see cref="PlanAmount.Amount"/>; it lowers reserved in the trajectory). #160: the position (AllocationId), its currency and the
/// released nominal in it (PaymentReleasePlanner, ADR-0032 §4).
/// </summary>
public sealed record PlanMovementRelease(FundId FundId, AccountId AccountId, PlanAmount Amount)
{
    public Guid? AllocationId { get; init; }

    public CurrencyId? PositionCurrencyId { get; init; }

    public decimal? PositionAmount { get; init; }
}

/// <summary>A day of the trajectory with the balances at the end of the day (FinancialPlanForecastDay).</summary>
/// <param name="BudgetOutflow">Daily share of the budget estimates (ADR-0017 §13): lowers cash and free.</param>
/// <param name="PlannedReserve">Covered reserve plans of the day (ADR-0017 §14): reserved ↑, free ↓, cash unchanged.</param>
public sealed record PlanForecastDay(
    DateOnly Date,
    decimal Inflow,
    decimal Outflow,
    decimal BudgetOutflow,
    decimal PlannedReserve,
    decimal CashClose,
    decimal ReservedClose,
    decimal FreeClose,
    bool IsCashNegative,
    bool IsFreeNegative)
{
    /// <summary>R1b (ADR-0020 §2): reserves released by the payments of the day (reserved ↓, free ↑; cash unchanged).</summary>
    public decimal ReserveRelease { get; init; }

    /// <summary>R1b: the part of <see cref="PlanForecastDay.BudgetOutflow"/> of necessary categories (mandatory trajectory).</summary>
    public decimal NecessaryBudgetOutflow { get; init; }
}

/// <summary>
/// The cash trajectory from asOf to To (FinancialPlanForecast); empty for a past period. There is no overdue window:
/// every unexecuted overdue item of the scope is carried to asOf once (decision of 2026-12-06).
/// </summary>
public sealed record PlanForecast(
    DateOnly? StartDate,
    IReadOnlyList<PlanForecastMovement> Movements,
    IReadOnlyList<PlanForecastDay> Days);

public sealed record PlanReconciliationLine(
    PlanReconciliationKind Kind, decimal Amount, IReadOnlyList<OperationId> OperationIds, IReadOnlyList<AccountId> AccountIds);

/// <summary>
/// Reconciliation of the actual part [From, min(To, asOf)] on the historical basis (FinancialPlanReconciliation):
/// <c>Closing = Opening + Income − Expense + Σ Lines</c>.
/// </summary>
public sealed record PlanReconciliation(
    DateOnly From,
    DateOnly To,
    decimal Opening,
    decimal Closing,
    decimal Income,
    decimal Expense,
    IReadOnlyList<PlanReconciliationLine> Lines);

/// <summary>
/// A limit of a budget (FinancialPlanBudgetCategory), amounts in the budget currency. Estimate =
/// max(0, Limit − Actual − RemainingPlannedExpense) for a current or future month, null for a past month or without the
/// rates of the planned amounts (ADR-0017 §13).
/// <para>The owner's rule for the «Бюджеты» tab: <see cref="RemainingToSpend"/> = max(0, Limit − Actual) — what is left of
/// the limit by the actual only (unlike the estimate, the planned expenses are not subtracted); it is spread over
/// <see cref="RemainingDays"/> — the days of the month from max(asOf, first day) to its last day inclusive —
/// <see cref="RemainingPerDay"/> = RemainingToSpend / RemainingDays without rounding. Both are null for a past month.</para>
/// </summary>
public sealed record PlanBudgetCategoryResult(
    ExpenseCategoryId ExpenseCategoryId,
    string Name,
    decimal Limit,
    decimal Actual,
    decimal Remaining,
    decimal? RemainingPlannedExpense,
    bool IsOverspent,
    bool IsPlanAboveRemaining,
    decimal? Estimate,
    DateOnly? EstimateFrom,
    DateOnly? EstimateTo,
    bool EstimateInForecast,
    decimal RemainingToSpend,
    decimal? RemainingPerDay,
    int? RemainingDays)
{
    /// <summary>R1b (ADR-0020 §2): necessary category — the estimate is in the mandatory trajectory.</summary>
    public bool Necessary { get; init; }

    /// <summary>R1b: the category is limited by two or more chosen budgets of the month — not summed, not in the forecast.</summary>
    public bool IsConflict { get; init; }
}

/// <summary>A budget of a month of the period (FinancialPlanBudgets.months[].budgets[]).</summary>
public sealed record PlanBudgetResult(
    BudgetId BudgetId,
    CurrencyId CurrencyId,
    IReadOnlyList<PlanBudgetCategoryResult> Categories,
    decimal UnbudgetedActual,
    int ExcludedOperationCount)
{
    /// <summary>R1b (ADR-0020 §2): the budget is in the month's choice (automatic — every budget).</summary>
    public bool IsSelected { get; init; } = true;
}

/// <summary>The budget choice of a month in the budgets block (R1b).</summary>
public sealed record PlanBudgetMonthSelection(
    bool IsExplicit, bool IsConflict, IReadOnlyList<ExpenseCategoryId> ConflictCategoryIds, IReadOnlyList<BudgetId> MissingBudgetIds);

/// <summary>Budgets of a calendar month of the period, "yyyy-MM".</summary>
public sealed record PlanBudgetMonth(string Month, IReadOnlyList<PlanBudgetResult> Budgets)
{
    /// <summary>R1b (ADR-0020 §2): how the budgets of the month are chosen.</summary>
    public PlanBudgetMonthSelection Selection { get; init; } = new(false, false, [], []);
}

/// <summary>A fund of the reserves block (FinancialPlanReserves.funds[]).</summary>
/// <param name="Reserved">All allocations of the fund (any wallet), in the fund currency (an allocation on an account of another
/// currency — by the Latest rates; without a rate the converted amount is null and the allocation is in the exclusions).</param>
/// <param name="ReservedInScope">Allocations on the accounts of the scope, in the calculation currency; null without a rate.</param>
public sealed record PlanReserveFund(
    FundId FundId,
    string Name,
    CurrencyId CurrencyId,
    LoanId? LinkedLoanId,
    PlanAmount Target,
    PlanAmount RemainingToTarget,
    PlanAmount Reserved,
    decimal? ReservedInScope);

/// <summary>
/// A forecast payment linked to a fund whose debited account is unknown (FinancialPlanReserves.uncertainReleases[]):
/// the reserve is not reduced; <paramref name="PotentialRelease"/> is the upper bound of a release (ADR-0017 §7).
/// </summary>
public sealed record PlanUncertainRelease(
    LoanId LoanId, int Position, DateOnly ProjectionDate, IReadOnlyList<FundId> FundIds, decimal PotentialRelease);

/// <summary>
/// Status of a planned reserve (FinancialPlanPlannedReserve.status). #139: the reserve plans and contribution strategies of a fund were
/// removed — their coverage statuses (Covered, PartiallyCovered, NotCovered, TargetReached, AccountUnavailable, NoSurplus) with them.
/// </summary>
public enum PlanPlannedReserveStatus
{
    /// <summary>
    /// #126/#127: a contribution from a budget item of the saved plan (debt repayment, goal saving) — a monthly estimate without an
    /// account or a date of its own (dated the first day of the month, asOf in the current month): it lowers free, never cash.
    /// </summary>
    Estimated,
}

/// <summary>
/// A planned reserve in the forecast (FinancialPlanPlannedReserve; #139 — only the distributions of the budget items of a saved plan):
/// <paramref name="ReservePlanId"/> — the budget item (its source id); <paramref name="Amount"/> is in the item currency;
/// <paramref name="Reserved"/> and <paramref name="Shortfall"/> are in the calculation currency, null without a rate (then it is in
/// the exclusions and outside the trajectory).
/// </summary>
public sealed record PlanPlannedReserve(
    Guid ReservePlanId,
    FundId FundId,
    string FundName,
    AccountId? AccountId,
    WalletId? WalletId,
    CurrencyId CurrencyId,
    DateOnly Date,
    PlanAmount Amount,
    decimal? Reserved,
    decimal? Shortfall,
    PlanPlannedReserveStatus Status)
{
    /// <summary>The first day of the month of the budget item.</summary>
    public DateOnly OriginalDate { get; init; }

    /// <summary>Always <c>PlanBudget</c> (#126/#127): a distribution of a budget item of the saved plan.</summary>
    public string Strategy { get; init; } = "PlanBudget";

    /// <summary>The fund's priority in the debt repayment queue.</summary>
    public int Priority { get; init; }

    /// <summary>#126/#127: the budget item of the saved plan this estimate comes from.</summary>
    public Guid? BudgetEntryId { get; init; }
}

/// <summary>#126: what happened to one fund of a budget item in a month.</summary>
public enum PlanFundBudgetAllocationStatus
{
    /// <summary>Got a part; something is still left to provide.</summary>
    Allocated,

    /// <summary>Got exactly what was left to provide: covered (not returned yet — the return is a separate fact).</summary>
    Covered,

    /// <summary>Nothing was left to provide before this month: covered by reserves, not returned yet.</summary>
    AlreadyCovered,

    /// <summary>Fully returned (spent ≥ target).</summary>
    Repaid,

    /// <summary>The budget was used up by the debts before it.</summary>
    NotReached,

    /// <summary>No rate between the budget and the fund currency: this and the following debts get an unknown part, never 0.</summary>
    RateMissing,
}

/// <summary>#126: the part of a budget item a fund got in a month (budget and fund currency) and what is left to provide after it.</summary>
public sealed record PlanFundBudgetAllocation(
    FundId FundId,
    string Name,
    int Priority,
    CurrencyId FundCurrencyId,
    decimal? Amount,
    decimal? AmountInFundCurrency,
    decimal? LeftToProvide,
    PlanFundBudgetAllocationStatus Status);

/// <summary>
/// #126/#127: a budget item of a month: planned (its amount, budget currency), the actual contributions of the month, what was
/// distributed (the planned for a future month; the planned minus the actual in the current one; nothing in a closed month), the
/// allocations in queue order and the unallocated rest (free, never a saving or an expense; null — unknown, a rate is missing).
/// Status: Ok, Closed, Skipped (amount 0), NoTargets (no debt / the goal is unavailable), RateMissing.
/// </summary>
public sealed record PlanFundBudgetResult(
    Guid PlanId,
    DateOnly Month,
    PlanFundBudgetKind Kind,
    Guid EntryId,
    FundId? GoalFundId,
    CurrencyId CurrencyId,
    decimal Planned,
    decimal? Actual,
    bool ActualIncomplete,
    decimal? Distributed,
    decimal? Unallocated,
    string Status,
    IReadOnlyList<PlanFundBudgetAllocation> Allocations,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Planned in the calculation (plan) currency by Latest; null — no rate.</summary>
    public decimal? PlannedConverted { get; init; }

    /// <summary>Actual in the calculation currency; null — no rate (or a contribution without one).</summary>
    public decimal? ActualConverted { get; init; }

    /// <summary>Actual + what is still distributed to the funds (not the unallocated rest), calculation currency; null — unknown.</summary>
    public decimal? ForecastConverted { get; init; }

    /// <summary>The distributed parts (allocations) in the calculation currency; null — unknown.</summary>
    public decimal? AllocatedConverted { get; init; }
}

/// <summary>
/// #126: the forecast of one queued debt over the projection: what is left to provide now (fund currency), the month the planned
/// contributions cover it (null — not within the horizon: <see cref="BeyondHorizon"/>, or unknown: <see cref="RateMissing"/>), the
/// return date (a limit) and the risk of being late. No return date is forecast: there is no payment schedule of a debt.
/// Status: Repaid, Covered (reserved in full, not returned), Forecast, BeyondHorizon, RateMissing.
/// </summary>
public sealed record PlanDebtForecast(
    FundId FundId,
    string Name,
    int Priority,
    CurrencyId CurrencyId,
    decimal Remaining,
    decimal? LeftToProvide,
    DateOnly? CoveredMonth,
    bool BeyondHorizon,
    bool RateMissing,
    DateOnly? TargetDate,
    bool Overdue,
    bool OverdueRisk,
    string Status);

/// <summary>Reserves block (FinancialPlanReserves).</summary>
public sealed record PlanReserves(
    bool Available,
    IReadOnlyList<PlanReserveFund> Funds,
    IReadOnlyList<PlanUncertainRelease> UncertainReleases,
    IReadOnlyList<PlanPlannedReserve> PlannedReserves,
    bool ReserveNotReleasedAssumption);

/// <summary>Output of <see cref="FinancialPlanCalculator"/> — the model of FinancialPlan in docs/api/openapi.yaml.</summary>
public sealed record FinancialPlanResult(
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    PlanTimeframe Timeframe,
    CurrencyId CurrencyId,
    PlanScopeKind ScopeKind,
    PlanPosition Position,
    PlanTotals Totals,
    IReadOnlyList<PlanMonth> Months,
    PlanScheduled Scheduled,
    IReadOnlyList<PlanActualItem> Actual,
    PlanForecast Forecast,
    PlanReconciliation? Reconciliation,
    bool ReserveNotReleasedAssumption,
    IReadOnlyList<PlanBudgetMonth> Budgets,
    PlanReserves Reserves,
    IReadOnlyList<PlanExclusion> Exclusions,
    DateOnly LatestRatesAsOfDate,
    string RateSource,
    IReadOnlyList<PlanAppliedRate> Rates,
    IReadOnlyList<string> Assumptions)
{
    /// <summary>ADR-0018 §2: actual of the period by the branches of the type tree, filled by the query handler.</summary>
    public IReadOnlyList<PlanTypeBranch> TypeBranches { get; init; } = [];

    /// <summary>
    /// The shared cash/reserved/free trajectory of the scope from asOf (ADR-0020 §2); not part of the API response. Consumers
    /// of the projection (<see cref="IFinancialProjectionService"/>, R1b/R2) read balances of any day from it.
    /// </summary>
    public ProjectionTrajectory? Trajectory { get; init; }

    /// <summary>Coverage of <see cref="Trajectory"/> over [asOf, To] (CashBalance, FreeBalance); empty without a trajectory.</summary>
    public IReadOnlyList<PlanMetricCoverage> TrajectoryCoverage { get; init; } = [];

    /// <summary>
    /// #114 (ADR-0024 §3): the assignment blocks of the applied saved plans — one per plan with the months it applies to; empty —
    /// no plan applied. Replaces the single assignments block of R4.
    /// </summary>
    public IReadOnlyList<PlanAssignments> AppliedPlans { get; init; } = [];

    /// <summary>
    /// #114: the applicability of every month of the request (Applied, NoPlan, ScopeMismatch, Conflict); replaces PlanNotApplied.
    /// </summary>
    public IReadOnlyList<PlanMonthApplicability> PlanApplicability { get; init; } = [];

    /// <summary>
    /// Release blocker #98: the expense type of each loan mapped to one (R1b) — its payments count against the limits of that
    /// type (the saved plan expansion and matrix). Not part of the API.
    /// </summary>
    public IReadOnlyDictionary<LoanId, OperationTypeId> LoanExpenseTypes { get; init; } = new Dictionary<LoanId, OperationTypeId>();

    /// <summary>#126/#127: the budget items of the applied saved plans by month (debt repayment, goal saving).</summary>
    public IReadOnlyList<PlanFundBudgetResult> FundBudgets { get; init; } = [];

    /// <summary>#126: the queued debts with their coverage forecast (only when a debt repayment item applies in the projection).</summary>
    public IReadOnlyList<PlanDebtForecast> DebtQueue { get; init; } = [];

    /// <summary>#126: the actual spendings that are debt returns (by the fund type when recorded, critic C2). Not part of the API.</summary>
    public IReadOnlySet<OperationId> DebtReturnOperationIds { get; init; } = new HashSet<OperationId>();

    /// <summary>#160 (ADR-0032 §3): the reserve pairs without a rate of the scope now (pair and amount) — daily-finance shows them.</summary>
    public IReadOnlyList<PlanCoverageReason> ReserveRateReasons { get; init; } = [];
}

/// <summary>State of an assignment of a month in the projection (R4).</summary>
public enum PlanAssignmentStatus
{
    /// <summary>Valued: a current or future month with its residual estimate.</summary>
    Ok,

    /// <summary>A closed month (its last day before asOf): only the assigned limit, no estimate.</summary>
    Closed,

    /// <summary>#143: a category limit without an amount in the month (no override and no template amount): nothing is assumed.</summary>
    NoAmount,

    /// <summary>
    /// An everyday assignment whose types overlap a category limited by a chosen budget of the month, or a linked category
    /// limited by two chosen budgets: not in the forecast (one limit once).
    /// </summary>
    Conflict,

    /// <summary>No rate between the plan currency and the currency of an amount: the estimate is unknown (not 0).</summary>
    RateMissing,
}

/// <summary>
/// An assignment of a month (R4) in the plan currency: the assigned limit, the actual expenses of its types in the scope (Latest
/// rates), the still expected planned expenses and loan payments of its types, and the residual estimate
/// max(0, limit − actual − planned) — the same for an everyday assignment and a category limit (#143: the amount is the plan's).
/// <paramref name="InForecast"/> — its daily shares are part of the forecast.
/// </summary>
public sealed record PlanAssignmentResult(
    DateOnly Month,
    PlanAssignmentKind Kind,
    Guid SourceId,
    string Name,
    decimal? Limit,
    decimal? Actual,
    decimal? Planned,
    decimal? Estimate,
    bool InForecast,
    PlanAssignmentStatus Status,
    string? Reason)
{
    /// <summary>
    /// Release blocker #98: the operation types of the limit (of the everyday assignment, or the coverage of the category of a
    /// category limit by the branches of the type tree — #141, #143) — what the plan/fact matrix attributes to it. Not part of the API.
    /// </summary>
    public IReadOnlyList<OperationTypeId> OperationTypeIds { get; init; } = [];

    /// <summary>#143: the category of a category limit is necessary (the category's own flag). Not part of the API.</summary>
    public bool IsNecessary { get; init; }
}

/// <summary>
/// The assignments block of an applied saved plan (R4, #114): its whole period, the months it applies to in this projection and
/// the assignments of those months (amounts in the plan currency).
/// </summary>
public sealed record PlanAssignments(
    Guid PlanId,
    string PlanName,
    CurrencyId CurrencyId,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<DateOnly> Months,
    IReadOnlyList<PlanAssignmentResult> Items);

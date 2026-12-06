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
    TransfersAcrossScope,
    TransferConversionDifference,
    DeltaAdjustments,
    StatedBalanceCorrections,
    OpeningBalancesOfNewAccounts,
    PostingValuationDifference,
    Revaluation,
    Unexplained,
}

public sealed record PlanDatedAmount(decimal? Amount, DateOnly? Date);

public sealed record PlanMetricCoverage(PlanMetric Metric, PlanCoverageStatus Status, IReadOnlyList<string> Reasons);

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

    public decimal ActiveIncome => AssignedIncome - CancelledIncome;
    public decimal ActiveExpense => AssignedExpense - CancelledExpense;
    public decimal NetPlannedFlow => ActiveIncome - ActiveExpense;
}

/// <summary>Actual cash flow by operation date (FinancialPlanActualTotals).</summary>
public sealed record PlanActualTotals(decimal Income, decimal Expense, decimal IncomeHistorical, decimal ExpenseHistorical);

/// <summary>Still expected movements of the trajectory (FinancialPlanForecastTotals).</summary>
public sealed record PlanForecastTotals(
    decimal Income,
    decimal Expense,
    decimal ExpectedIncome,
    decimal ExpectedExpense,
    decimal CarriedOverdueIncome,
    decimal CarriedOverdueExpense);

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
    DateOnly? FirstNegativeFreeDate);

public sealed record PlanTotals(
    PlanScheduleTotals Schedule,
    PlanActualTotals Actual,
    PlanForecastTotals Forecast,
    PlanBalances Balances,
    IReadOnlyList<PlanMetricCoverage> Coverage)
{
    public PlanCoverageStatus StatusOf(PlanMetric metric) => Coverage.Single(c => c.Metric == metric).Status;
}

/// <summary>A calendar month of the period, clipped by From/To (FinancialPlanMonth).</summary>
public sealed record PlanMonth(string Month, DateOnly From, DateOnly To, PlanTimeframe Timeframe, PlanTotals Totals);

/// <summary>Position on asOf (FinancialPlanPosition): current balances of the scope by Latest rates.</summary>
public sealed record PlanPosition(DateOnly Date, decimal Cash, decimal Reserved, decimal Free);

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
    bool IsBeyondOverdueWindow,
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
    PlanAmount Unscheduled,
    PlanAmount UnscheduledPaid,
    PlanAmount UnscheduledRemaining,
    PlanAmount Overpaid);

/// <summary>Schedule detail (FinancialPlanScheduled, without the calendar aggregates of P1.10).</summary>
public sealed record PlanScheduled(
    IReadOnlyList<PlanScheduleItemResult> Items,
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

/// <summary>A still expected movement of the cash trajectory (FinancialPlanForecastMovement).</summary>
public sealed record PlanForecastMovement(
    PlanScheduleSourceType SourceType,
    PlanDirection Direction,
    PlannedTransactionId? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    LoanId? LoanId,
    int? Position,
    WalletId? WalletId,
    DateOnly OriginalDate,
    DateOnly EffectiveDate,
    DateOnly ProjectionDate,
    bool IsOverdue,
    PlanAmount Amount,
    PlanReserveReleaseStatus ReserveRelease)
{
    /// <summary>Signed converted amount: positive inflow, negative outflow.</summary>
    public decimal SignedConverted => Direction == PlanDirection.Income ? Amount.ConvertedAmount!.Value : -Amount.ConvertedAmount!.Value;
}

/// <summary>A day of the trajectory with the balances at the end of the day (FinancialPlanForecastDay).</summary>
public sealed record PlanForecastDay(
    DateOnly Date,
    decimal Inflow,
    decimal Outflow,
    decimal CashClose,
    decimal ReservedClose,
    decimal FreeClose,
    bool IsCashNegative,
    bool IsFreeNegative);

public sealed record PlanOverdueBeyondWindow(decimal Amount, int ItemCount, IReadOnlyList<PlanScheduleItemResult> Items);

/// <summary>The cash trajectory from asOf to To (FinancialPlanForecast); empty for a past period.</summary>
public sealed record PlanForecast(
    DateOnly? StartDate,
    int OverdueWindowDays,
    IReadOnlyList<PlanForecastMovement> Movements,
    IReadOnlyList<PlanForecastDay> Days,
    PlanOverdueBeyondWindow OverdueBeyondWindow);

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
    IReadOnlyList<PlanExclusion> Exclusions,
    DateOnly LatestRatesAsOfDate,
    string RateSource,
    IReadOnlyList<PlanAppliedRate> Rates,
    IReadOnlyList<string> Assumptions);

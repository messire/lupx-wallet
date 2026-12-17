namespace LupexWallet.Reporting.Api;

// DTO по контракту docs/api/openapi.yaml (схема TotalAmount, дополнена полем excludedWallets —
// кошелёк без курса исключается из суммы с причиной, ADR-0004 §9; ADR-0010 §7 — actualAmount,
// reservedAmount, freeAmount и новые отчёты; этап 2, ADR-0012 — счета: excludedAccounts,
// accounts[] в свободных средствах). Суммы — строки (ADR-0005).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record ExcludedWalletResponse(Guid WalletId, string Reason);

/// <summary>An account left out of a summary for a missing rate (ADR-0012; openapi ExcludedAccount).</summary>
public sealed record ExcludedAccountResponse(Guid WalletId, Guid AccountId, Guid CurrencyId, string Reason);

public sealed record TotalAmountResponse(
    DateOnly? Date,
    MoneyResponse Amount,
    DateOnly RatesAsOfDate,
    IReadOnlyList<ExcludedWalletResponse> ExcludedWallets,
    IReadOnlyList<ExcludedAccountResponse> ExcludedAccounts,
    MoneyResponse ActualAmount,
    MoneyResponse? ReservedAmount,
    MoneyResponse? FreeAmount);

public sealed record AppliedRateResponse(Guid FromCurrencyId, Guid ToCurrencyId, string Rate, DateOnly RateDate, string Source);

public sealed record MissingRateResponse(Guid CurrencyId, string Reason, int ItemCount);

public sealed record AccountFreeFundsResponse(
    Guid AccountId, Guid CurrencyId, bool IsArchived,
    MoneyResponse Balance, MoneyResponse Reserved, MoneyResponse Free, MoneyResponse Deficit);

/// <summary>Sums in the wallet display currency (the deprecated currencyId was removed in 0.9.0, ADR-0014 §7).</summary>
public sealed record WalletFreeFundsResponse(
    Guid WalletId, Guid DisplayCurrencyId, bool IncludeInTotal, bool IsPrimary,
    MoneyResponse Balance, MoneyResponse Reserved, MoneyResponse Free, MoneyResponse Deficit,
    IReadOnlyList<AccountFreeFundsResponse> Accounts,
    IReadOnlyList<Guid> ExcludedAccountIds);

public sealed record FreeFundsResponse(
    MoneyResponse ActualAmount,
    MoneyResponse ReservedAmount,
    MoneyResponse FreeAmount,
    MoneyResponse DeficitAmount,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateResponse> Rates,
    IReadOnlyList<ExcludedWalletResponse> ExcludedWallets,
    IReadOnlyList<ExcludedAccountResponse> ExcludedAccounts,
    IReadOnlyList<WalletFreeFundsResponse> Wallets);

public sealed record UpcomingPaymentResponse(
    string Kind,
    DateOnly Date,
    bool IsOverdue,
    MoneyResponse Amount,
    MoneyResponse? ConvertedAmount,
    Guid? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    Guid? OperationTypeId,
    Guid? WalletId,
    Guid? LoanId,
    string? LoanName,
    Guid? CreditorId,
    string? CreditorName,
    string? ScheduleItemStatus);

public sealed record UpcomingPaymentsResponse(
    DateOnly From,
    DateOnly To,
    MoneyResponse TotalAmount,
    MoneyResponse OverdueAmount,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateResponse> Rates,
    IReadOnlyList<MissingRateResponse> MissingRates,
    IReadOnlyList<UpcomingPaymentResponse> Items,
    ReportCoverageResponse Coverage);

/// <summary>#95: completeness of a legacy report — Complete or Partial with short reasons (a possible loan duplicate).</summary>
public sealed record ReportCoverageResponse(string Status, IReadOnlyList<string> Reasons);

public sealed record ObligationRemainingResponse(
    Guid Id, string Name, Guid CreditorId, string CreditorName, MoneyResponse RemainingAmount, MoneyResponse? ConvertedAmount);

/// <summary>GET /reporting/debts-summary: only the loans block since debts were merged into funds (ADR-0010 B13).</summary>
public sealed record DebtsSummaryReportResponse(
    MoneyResponse TotalLoanRemainingAmount,
    int LoanCount,
    IReadOnlyList<ObligationRemainingResponse> Loans,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateResponse> Rates,
    IReadOnlyList<MissingRateResponse> MissingRates);

public sealed record ForecastMovementResponse(
    string Kind,
    DateOnly Date,
    DateOnly OriginalDate,
    bool IsOverdue,
    MoneyResponse Amount,
    MoneyResponse ConvertedAmount,
    Guid? PlannedTransactionId,
    Guid? WalletId,
    Guid? LoanId,
    string? LoanName);

public sealed record ForecastDayResponse(
    DateOnly Date, MoneyResponse NetChange, MoneyResponse ExpectedBalance, bool IsNegative, IReadOnlyList<ForecastMovementResponse> Movements);

public sealed record NegativePeriodResponse(DateOnly From, DateOnly To);

public sealed record CashFlowForecastResponse(
    DateOnly From,
    DateOnly To,
    int HorizonMonths,
    MoneyResponse StartBalance,
    MoneyResponse EndBalance,
    MoneyResponse MinBalance,
    DateOnly MinBalanceDate,
    DateOnly? FirstNegativeDate,
    IReadOnlyList<NegativePeriodResponse> NegativePeriods,
    IReadOnlyList<ForecastDayResponse> Days,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateResponse> Rates,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<ExcludedWalletResponse> ExcludedWallets,
    IReadOnlyList<MissingRateResponse> MissingRates,
    ReportCoverageResponse Coverage);

// ---- GET /reporting/financial-plan (issue #58, ADR-0017; схемы FinancialPlan* в openapi.yaml) ----
// Перечисления — строки (имена членов), деньги — Money со строковой суммой (ADR-0005).

public sealed record FinancialPlanAmountResponse(MoneyResponse Amount, MoneyResponse? ConvertedAmount, DateOnly? ValuationDate, string RateBasis);

public sealed record FinancialPlanDatedAmountResponse(MoneyResponse? Amount, DateOnly? Date);

public sealed record FinancialPlanMetricCoverageResponse(string Metric, string Status, IReadOnlyList<string> Reasons);

public sealed record FinancialPlanScheduleTotalsResponse(
    MoneyResponse AssignedIncome,
    MoneyResponse AssignedExpense,
    MoneyResponse CancelledIncome,
    MoneyResponse CancelledExpense,
    MoneyResponse LoanOverLimit,
    MoneyResponse ActiveIncome,
    MoneyResponse ActiveExpense,
    MoneyResponse NetPlannedFlow,
    MoneyResponse ExecutedIncome,
    MoneyResponse ExecutedExpense,
    MoneyResponse OverpaidIncome,
    MoneyResponse OverpaidExpense,
    MoneyResponse RemainingIncome,
    MoneyResponse RemainingExpense,
    MoneyResponse OverdueIncome,
    MoneyResponse OverdueExpense);

public sealed record FinancialPlanActualTotalsResponse(
    MoneyResponse Income, MoneyResponse Expense, MoneyResponse IncomeHistorical, MoneyResponse ExpenseHistorical);

public sealed record FinancialPlanForecastTotalsResponse(
    MoneyResponse Income,
    MoneyResponse Expense,
    MoneyResponse BudgetExpense,
    MoneyResponse ExpectedIncome,
    MoneyResponse ExpectedExpense,
    MoneyResponse CarriedOverdueIncome,
    MoneyResponse CarriedOverdueExpense,
    MoneyResponse PlannedReserve,
    MoneyResponse PlannedReserveShortfall);

public sealed record FinancialPlanBalancesResponse(
    string StartBasis,
    string EndBasis,
    MoneyResponse? CashStart,
    MoneyResponse? CashEnd,
    MoneyResponse? ReservedStart,
    MoneyResponse? ReservedEnd,
    MoneyResponse? FreeStart,
    MoneyResponse? FreeEnd,
    MoneyResponse? OtherCashChanges,
    FinancialPlanDatedAmountResponse MinCash,
    FinancialPlanDatedAmountResponse MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate);

public sealed record FinancialPlanTotalsResponse(
    FinancialPlanScheduleTotalsResponse Schedule,
    FinancialPlanActualTotalsResponse Actual,
    FinancialPlanForecastTotalsResponse Forecast,
    FinancialPlanBalancesResponse Balances,
    IReadOnlyList<FinancialPlanMetricCoverageResponse> Coverage);

public sealed record FinancialPlanMonthRowResponse(
    string GroupKind,
    string Direction,
    Guid? OperationTypeId,
    Guid? LoanId,
    Guid? ExpenseCategoryId,
    MoneyResponse Assigned,
    MoneyResponse Executed,
    MoneyResponse Remaining,
    MoneyResponse Actual,
    MoneyResponse Forecast);

public sealed record FinancialPlanMonthResponse(
    string Month, DateOnly From, DateOnly To, string Timeframe, FinancialPlanTotalsResponse Totals, IReadOnlyList<FinancialPlanMonthRowResponse> Rows);

public sealed record FinancialPlanScopeResponse(
    string Kind, IReadOnlyList<Guid> WalletIds, IReadOnlyList<Guid> OutsideWalletIds, bool UsesCurrentInclusionFlags);

public sealed record FinancialPlanPositionResponse(DateOnly Date, MoneyResponse Cash, MoneyResponse Reserved, MoneyResponse Free);

public sealed record FinancialPlanExecutionResponse(Guid OperationId, DateOnly? OperationDate, FinancialPlanAmountResponse Amount, bool IsCounted);

public sealed record FinancialPlanScheduleItemResponse(
    string SourceType,
    string Direction,
    Guid? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    Guid? LoanId,
    string? LoanName,
    int? Position,
    Guid? OperationTypeId,
    Guid? WalletId,
    string ScopeMembership,
    DateOnly? OriginalDate,
    DateOnly? EffectiveDate,
    DateOnly? ProjectionDate,
    string Status,
    string? OriginalStatus,
    bool IsOverdue,
    bool PlanFinished,
    bool IsMoved,
    bool IsAmountChanged,
    FinancialPlanAmountResponse OriginalAmount,
    FinancialPlanAmountResponse Assigned,
    FinancialPlanAmountResponse Executed,
    FinancialPlanAmountResponse Remaining,
    FinancialPlanAmountResponse Cancelled,
    FinancialPlanAmountResponse Overpaid,
    FinancialPlanAmountResponse OverLimit,
    IReadOnlyList<FinancialPlanExecutionResponse> Executions);

public sealed record FinancialPlanScheduleDayResponse(DateOnly Date, FinancialPlanScheduleTotalsResponse Totals, int ItemCount, int ExcludedItemCount);

public sealed record FinancialPlanSchedulePlanTotalsResponse(Guid PlannedTransactionId, FinancialPlanScheduleTotalsResponse Totals, int ExcludedItemCount);

public sealed record FinancialPlanUndatedLoanObligationResponse(
    Guid LoanId,
    string LoanName,
    FinancialPlanAmountResponse Unscheduled,
    FinancialPlanAmountResponse UnscheduledPaid,
    FinancialPlanAmountResponse UnscheduledRemaining,
    FinancialPlanAmountResponse Overpaid);

public sealed record FinancialPlanScheduledResponse(
    IReadOnlyList<FinancialPlanScheduleItemResponse> Items,
    IReadOnlyList<FinancialPlanScheduleDayResponse> Days,
    IReadOnlyList<FinancialPlanSchedulePlanTotalsResponse> ByPlan,
    FinancialPlanScheduleTotalsResponse OutsideScope,
    FinancialPlanScheduleTotalsResponse Unassigned,
    IReadOnlyList<FinancialPlanUndatedLoanObligationResponse> UndatedLoanObligations);

public sealed record FinancialPlanActualItemResponse(
    Guid OperationId,
    string Kind,
    Guid? OperationTypeId,
    DateOnly OperationDate,
    Guid WalletId,
    FinancialPlanAmountResponse Amount,
    FinancialPlanAmountResponse AmountHistorical,
    Guid? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    Guid? LoanId,
    Guid? FundId);

public sealed record FinancialPlanActualResponse(IReadOnlyList<FinancialPlanActualItemResponse> Items);

public sealed record FinancialPlanReserveReleaseItemResponse(Guid FundId, Guid AccountId, FinancialPlanAmountResponse Amount);

public sealed record FinancialPlanReserveReleaseResponse(string Status, IReadOnlyList<FinancialPlanReserveReleaseItemResponse> Releases);

public sealed record FinancialPlanForecastMovementResponse(
    string SourceType,
    string Direction,
    Guid? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    Guid? LoanId,
    int? Position,
    Guid? OperationTypeId,
    Guid? WalletId,
    string ScopeMembership,
    DateOnly OriginalDate,
    DateOnly EffectiveDate,
    DateOnly ProjectionDate,
    bool IsOverdue,
    FinancialPlanAmountResponse Amount,
    FinancialPlanReserveReleaseResponse ReserveRelease);

public sealed record FinancialPlanForecastDayResponse(
    DateOnly Date,
    MoneyResponse Inflow,
    MoneyResponse Outflow,
    MoneyResponse BudgetOutflow,
    MoneyResponse PlannedReserve,
    MoneyResponse CashClose,
    MoneyResponse ReservedClose,
    MoneyResponse FreeClose,
    bool IsCashNegative,
    bool IsFreeNegative,
    MoneyResponse ReserveRelease);

/// <summary>Без окна просрочки (решение 2026-12-06): вся неисполненная просрочка области — на asOf один раз.</summary>
public sealed record FinancialPlanForecastResponse(
    DateOnly? StartDate,
    IReadOnlyList<FinancialPlanForecastMovementResponse> Movements,
    IReadOnlyList<FinancialPlanForecastDayResponse> Days);

public sealed record FinancialPlanReserveFundResponse(
    Guid FundId,
    string Name,
    Guid? LinkedLoanId,
    FinancialPlanAmountResponse Target,
    FinancialPlanAmountResponse RemainingToTarget,
    FinancialPlanAmountResponse Reserved,
    MoneyResponse? ReservedInScope);

public sealed record FinancialPlanUncertainReleaseResponse(
    Guid LoanId, int Position, DateOnly ProjectionDate, IReadOnlyList<Guid> FundIds, MoneyResponse PotentialRelease);

/// <summary>FinancialPlanPlannedReserve — наступление плана резервирования в прогнозе (ADR-0017 §14).</summary>
public sealed record FinancialPlanPlannedReserveResponse(
    Guid ReservePlanId,
    Guid FundId,
    string FundName,
    Guid? AccountId,
    Guid? WalletId,
    DateOnly Date,
    FinancialPlanAmountResponse Amount,
    MoneyResponse? Reserved,
    MoneyResponse? Shortfall,
    string Status)
{
    /// <summary>R3 (ADR-0020 §4): occurrence key (reservePlanId — schedule id), strategy, priority, execution state.</summary>
    public int Revision { get; init; } = 1;

    public DateOnly OriginalDate { get; init; }

    public string Strategy { get; init; } = "Manual";

    public int Priority { get; init; }

    public string OccurrenceStatus { get; init; } = "Planned";
}

/// <summary>Блок резервов (ADR-0017 §7) с наступлениями планов резервирования (§14).</summary>
public sealed record FinancialPlanReservesResponse(
    bool Available,
    IReadOnlyList<FinancialPlanReserveFundResponse> Funds,
    IReadOnlyList<FinancialPlanPlannedReserveResponse> PlannedReserves,
    IReadOnlyList<FinancialPlanUncertainReleaseResponse> UncertainReleases,
    bool ReserveNotReleasedAssumption);

/// <summary>FinancialPlanBudgetCategory — суммы в валюте бюджета (ADR-0017 §13).</summary>
public sealed record FinancialPlanBudgetCategoryResponse(
    Guid ExpenseCategoryId,
    string Name,
    MoneyResponse Limit,
    MoneyResponse Actual,
    MoneyResponse Remaining,
    MoneyResponse? RemainingPlannedExpense,
    bool IsOverspent,
    bool IsPlanAboveRemaining,
    MoneyResponse? Estimate,
    DateOnly? EstimateFrom,
    DateOnly? EstimateTo,
    bool EstimateInForecast,
    MoneyResponse RemainingToSpend,
    MoneyResponse? RemainingPerDay,
    int? RemainingDays,
    bool Necessary,
    bool IsConflict);

public sealed record FinancialPlanBudgetResponse(
    Guid BudgetId,
    Guid CurrencyId,
    IReadOnlyList<FinancialPlanBudgetCategoryResponse> Categories,
    MoneyResponse UnbudgetedActual,
    int ExcludedOperationCount,
    bool IsSelected);

/// <summary>R1b (ADR-0020 §8): выбор бюджетов месяца — явный ли он и есть ли пересечение категорий.</summary>
public sealed record FinancialPlanBudgetMonthSelectionResponse(
    bool IsExplicit, bool IsConflict, IReadOnlyList<Guid> ConflictCategoryIds, IReadOnlyList<Guid> MissingBudgetIds);

public sealed record FinancialPlanBudgetMonthResponse(
    string Month, IReadOnlyList<FinancialPlanBudgetResponse> Budgets, FinancialPlanBudgetMonthSelectionResponse Selection);

public sealed record FinancialPlanBudgetsResponse(IReadOnlyList<FinancialPlanBudgetMonthResponse> Months);

public sealed record FinancialPlanReconciliationLineResponse(string Kind, MoneyResponse Amount, IReadOnlyList<Guid> OperationIds, IReadOnlyList<Guid> AccountIds);

public sealed record FinancialPlanReconciliationResponse(
    DateOnly From,
    DateOnly To,
    MoneyResponse Opening,
    MoneyResponse Closing,
    MoneyResponse Income,
    MoneyResponse Expense,
    IReadOnlyList<FinancialPlanReconciliationLineResponse> Lines);

public sealed record FinancialPlanExclusionResponse(
    string SourceType,
    Guid? BudgetId,
    Guid? ExpenseCategoryId,
    Guid? ReservePlanId,
    Guid? WalletId,
    Guid? AccountId,
    Guid? PlannedTransactionId,
    DateOnly? OccurrenceDate,
    Guid? LoanId,
    int? Position,
    Guid? OperationId,
    Guid? FundId,
    MoneyResponse Amount,
    DateOnly? ValuationDate,
    string Reason,
    IReadOnlyList<string> Metrics);

public sealed record FinancialPlanAppliedRateResponse(
    Guid FromCurrencyId, Guid ToCurrencyId, string Rate, DateOnly RateDate, string Basis, string Source);

public sealed record FinancialPlanResponse(
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    string Timeframe,
    Guid CurrencyId,
    FinancialPlanScopeResponse Scope,
    FinancialPlanPositionResponse Position,
    FinancialPlanTotalsResponse Totals,
    IReadOnlyList<FinancialPlanMonthResponse> Months,
    FinancialPlanScheduledResponse Scheduled,
    FinancialPlanActualResponse Actual,
    FinancialPlanForecastResponse Forecast,
    FinancialPlanReservesResponse Reserves,
    FinancialPlanBudgetsResponse Budgets,
    FinancialPlanReconciliationResponse? Reconciliation,
    IReadOnlyList<FinancialPlanExclusionResponse> Exclusions,
    DateOnly LatestRatesAsOfDate,
    string RateSource,
    IReadOnlyList<FinancialPlanAppliedRateResponse> Rates,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<FinancialPlanTypeBranchResponse> TypeBranches)
{
    /// <summary>#126: the debt queue with the coverage forecast (empty unless a debt repayment item of a saved plan applies).</summary>
    public IReadOnlyList<FinancialPlanDebtForecastResponse> DebtQueue { get; init; } = [];
}

/// <summary>ADR-0018 §2: actual of the period of a type node — own and with all descendants, in the calculation currency.</summary>
public sealed record FinancialPlanTypeBranchResponse(Guid OperationTypeId, Guid? ParentId, string Direction, MoneyResponse Own, MoneyResponse Branch);

// ---- Spending plans (ADR-0019; openapi SpendingPlan*) ----

/// <summary>The plan as in Planning's SpendingPlanResponse (the same fields and formats).</summary>
public sealed record SpendingPlanPlanResponse(
    Guid Id,
    string Name,
    Guid CurrencyId,
    string Amount,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? FinishedOn,
    IReadOnlyList<Guid> WalletIds,
    IReadOnlyList<Guid> OperationTypeIds,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SpendingPlanScopeWalletResponse(Guid Id, string? Name, bool IsDeleted);

public sealed record SpendingPlanScopeTypeResponse(Guid Id, string Name, string Path, bool IsArchived);

public sealed record SpendingPlanScopeResponse(
    IReadOnlyList<SpendingPlanScopeWalletResponse> Wallets, IReadOnlyList<SpendingPlanScopeTypeResponse> OperationTypes);

public sealed record SpendingPlanSummaryResponse(
    SpendingPlanPlanResponse Plan,
    int DaysTotal,
    int DaysCompleted,
    int DaysLeft,
    string DailyLimit,
    string Spent,
    string Remaining,
    string Deficit,
    string PlannedToDate,
    string DeviationToDate,
    string? DynamicLimit,
    string? TodayAverageLimit,
    string? TodaySpent,
    string Coverage,
    SpendingPlanScopeResponse Scope);

public sealed record SpendingPlanSummaryListResponse(DateOnly AsOf, IReadOnlyList<SpendingPlanSummaryResponse> Items);

public sealed record SpendingPlanDayResponse(
    DateOnly Date,
    int Index,
    string State,
    string Plan,
    string PlannedCumulative,
    string? Actual,
    string? ActualCumulative,
    string? DailyDeviation,
    string? CumulativeDeviation,
    string? DynamicLimit,
    bool Partial);

public sealed record SpendingPlanExclusionResponse(Guid OperationId, DateOnly Date, string Amount, Guid CurrencyId, string Reason);

public sealed record SpendingPlanPacingResponse(
    DateOnly AsOf,
    SpendingPlanSummaryResponse Summary,
    IReadOnlyList<SpendingPlanDayResponse> Days,
    IReadOnlyList<SpendingPlanExclusionResponse> Exclusions);

public sealed record SpendingPlanAvailableAmountResponse(
    Guid CurrencyId, string Amount, string Coverage, IReadOnlyList<Guid> ExcludedAccountIds, DateOnly RatesAsOfDate);

/// <summary>FundContribution — open contribution of a fund (R3, ADR-0020 §4); amounts in the account currency.</summary>
public sealed record FundContributionResponse(
    Guid FundId,
    string FundName,
    Guid ScheduleId,
    string ScheduleKind,
    int Revision,
    DateOnly OriginalDate,
    DateOnly Date,
    string Strategy,
    int Priority,
    Guid? AccountId,
    Guid? WalletId,
    MoneyResponse? Required,
    MoneyResponse Executed,
    MoneyResponse? Covered,
    MoneyResponse? Shortfall,
    string Coverage,
    string OccurrenceStatus,
    bool NeedsReconciliation);

/// <summary>FundContributions — GET /reporting/fund-contributions.</summary>
public sealed record FundContributionsResponse(
    DateOnly AsOf,
    DateOnly To,
    IReadOnlyList<FundContributionResponse> Items,
    FinancialPlanMetricCoverageResponse Coverage,
    IReadOnlyList<FundPlanBudgetMonthResponse> PlanBudgetMonths);

/// <summary>Critic M7: a month (yyyy-MM) where a budget item of a saved plan is authoritative for the fund — its own occurrences are superseded.</summary>
public sealed record FundPlanBudgetMonthResponse(Guid FundId, string Month, Guid PlanId, string PlanName, string Kind);

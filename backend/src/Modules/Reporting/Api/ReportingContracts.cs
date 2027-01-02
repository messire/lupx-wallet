using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;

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
    IReadOnlyList<Guid> ExcludedAccountIds)
{
    /// <summary>#160 (additive): reserve pairs without a rate of the wallet coverage.</summary>
    public IReadOnlyList<ReserveMissingRateResponse> ReserveMissingRates { get; init; } = [];
}

/// <summary>#160: a reserve pair without a rate and the unvalued amount (schema ReserveMissingRate; walletId — in free-funds only).</summary>
public sealed record ReserveMissingRateResponse(Guid FromCurrencyId, Guid ToCurrencyId, MoneyResponse Amount)
{
    public Guid? WalletId { get; init; }
}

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
    IReadOnlyList<WalletFreeFundsResponse> Wallets)
{
    /// <summary>#160 (additive): reserve pairs without a rate of the summary wallets.</summary>
    public IReadOnlyList<ReserveMissingRateResponse> ReserveMissingRates { get; init; } = [];
}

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
    Guid Id, string Name, string CreditorName, MoneyResponse RemainingAmount, MoneyResponse? ConvertedAmount);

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

/// <summary>
/// #142 (ADR-0031): a structured coverage reason. <c>Kind</c> — Problem, RateMissing (see <c>ExclusionIds</c>), Derived or
/// Limitation (a regular limit, no action); <c>Scope</c> — Metric or Start (only the value at the start of the period).
/// </summary>
public sealed record FinancialPlanCoverageReasonResponse(
    string Code,
    string Kind,
    string Scope,
    string Text,
    IReadOnlyList<int> ExclusionIds,
    Guid? RateCurrencyId,
    Guid? PlanId,
    Guid? EntryId)
{
    /// <summary>#160 (additive): the other side of a reserve pair without a rate (RateCurrencyId → RateToCurrencyId).</summary>
    public Guid? RateToCurrencyId { get; init; }

    /// <summary>#160 (additive): the amount the missing rate leaves unvalued, in RateCurrencyId.</summary>
    public MoneyResponse? Amount { get; init; }

    public static FinancialPlanCoverageReasonResponse Of(PlanCoverageReason r) => new(
        r.Code, r.Kind.ToString(), r.Scope.ToString(), r.Text, r.ExclusionIds, r.RateCurrencyId?.Value, r.PlanId, r.EntryId)
    {
        RateToCurrencyId = r.RateToCurrencyId?.Value,
        Amount = r.Amount is { } amount && r.RateCurrencyId is { } currency
            ? new MoneyResponse(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), currency.Value)
            : null,
    };

    public static IReadOnlyList<FinancialPlanCoverageReasonResponse> Of(IEnumerable<PlanCoverageReason> reasons) => reasons.Select(Of).ToList();
}

public sealed record FinancialPlanMetricCoverageResponse(string Metric, string Status, IReadOnlyList<string> Reasons)
{
    /// <summary>#142: the structured reasons behind <see cref="Reasons"/> (the same sentences, in the same order).</summary>
    public IReadOnlyList<FinancialPlanCoverageReasonResponse> Details { get; init; } = [];
}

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
    DateOnly? FirstNegativeFreeDate)
{
    /// <summary>#142: why reservedStart and freeStart are null in a period that is not a past one (no reserve history); null otherwise.</summary>
    public FinancialPlanCoverageReasonResponse? ReservedStartReason { get; init; }
}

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

public sealed record FinancialPlanReserveReleaseItemResponse(Guid FundId, Guid AccountId, FinancialPlanAmountResponse Amount)
{
    /// <summary>#160 (additive): the released position and the nominal released in its currency.</summary>
    public Guid? AllocationId { get; init; }

    public MoneyResponse? PositionAmount { get; init; }
}

public sealed record FinancialPlanReserveReleaseResponse(string Status, IReadOnlyList<FinancialPlanReserveReleaseItemResponse> Releases)
{
    /// <summary>#160 (additive): pairs without a rate of the forecast release and the payment amounts — an incomplete estimate.</summary>
    public IReadOnlyList<ReserveMissingRateResponse> MissingRates { get; init; } = [];
}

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

/// <summary>FinancialPlanPlannedReserve — плановый резерв в прогнозе: распределение статьи сохранённого плана (#126/#127; #139).</summary>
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
    /// <summary>reservePlanId — the budget item; originalDate — the first day of its month; strategy — PlanBudget; the fund's priority.</summary>
    public DateOnly OriginalDate { get; init; }

    public string Strategy { get; init; } = "PlanBudget";

    public int Priority { get; init; }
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
    IReadOnlyList<string> Metrics)
{
    /// <summary>#142: the number of the exclusion within the response; coverage reasons refer to it (exclusionIds).</summary>
    public int Id { get; init; }

    /// <summary>#142: the structured reason — always RateMissing.</summary>
    public string ReasonCode { get; init; } = "RateMissing";

    /// <summary>#142: the pair without a rate. <c>Date</c> null — the latest known rate (no date is made up).</summary>
    public FinancialPlanMissingRateResponse? Rate { get; init; }

    public static FinancialPlanExclusionResponse Of(PlanExclusion e, CurrencyId calculationCurrencyId) => new(
        e.Item.SourceType.ToString(), e.Item.BudgetId?.Value, e.Item.ExpenseCategoryId?.Value, e.Item.ReservePlanId, e.Item.WalletId?.Value,
        e.Item.AccountId?.Value, e.Item.PlannedTransactionId?.Value, e.Item.OccurrenceDate, e.Item.LoanId?.Value, e.Item.Position,
        e.Item.OperationId?.Value, e.Item.FundId?.Value,
        new MoneyResponse(e.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture), e.CurrencyId.Value), e.ValuationDate, e.Reason,
        e.Metrics.Select(x => x.ToString()).ToList())
    {
        Id = e.Id,
        Rate = new FinancialPlanMissingRateResponse(e.RateCurrencyId.Value, calculationCurrencyId.Value, e.Basis.ToString(), e.ValuationDate),
    };
}

/// <summary>#142: a missing rate «from → to» of the basis (Latest — <c>Date</c> null; Historical — the rate of <c>Date</c> or the closest earlier).</summary>
public sealed record FinancialPlanMissingRateResponse(Guid FromCurrencyId, Guid ToCurrencyId, string Basis, DateOnly? Date);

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

/// <summary>Critic M7: a month (yyyy-MM) where a budget item of a saved plan is authoritative for the fund — its own occurrences are superseded.</summary>
public sealed record FundPlanBudgetMonthResponse(Guid FundId, string Month, Guid PlanId, string PlanName, string Kind);

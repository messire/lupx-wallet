using System.Globalization;
using LupexWallet.Reporting.Application;

namespace LupexWallet.Reporting.Api;

// DTO по контракту docs/api/openapi.yaml (схема FinancialPlanMatrix, #115/#116, ADR-0025 §1). Суммы — строки decimal или null;
// причина каждого null — в unavailable.

public sealed record FinancialPlanMatrixUnavailableResponse(
    string? Planned, string? Actual, string? Remaining, string? Deviation, string? Forecast, string? ForecastDeviation);

public sealed record FinancialPlanMatrixWithoutPlanUnavailableResponse(string? Actual, string? Forecast);

/// <summary>The fact and the forecast of the rows without a plan of a sum (groups, months, totals; review S3/S4, ADR-0025 §1).</summary>
public sealed record FinancialPlanMatrixWithoutPlanResponse(string? Actual, string? Forecast, FinancialPlanMatrixWithoutPlanUnavailableResponse Unavailable);

public sealed record FinancialPlanMatrixAmountsResponse(
    string? Planned,
    string? Actual,
    string? Remaining,
    string? Deviation,
    string? Forecast,
    string? ForecastDeviation,
    FinancialPlanMatrixUnavailableResponse Unavailable,
    FinancialPlanMatrixWithoutPlanResponse? WithoutPlan);

public sealed record FinancialPlanMatrixDatedAmountResponse(string? Amount, DateOnly? Date);

public sealed record FinancialPlanMatrixBalanceResponse(string? Cash, string? Reserved, string? Free);

public sealed record FinancialPlanMatrixDetailResponse(string Type, DateOnly? Date, string? Amount, string? Status, Guid? OperationId, string? Label);

public sealed record FinancialPlanMatrixItemResponse(
    string Kind,
    Guid SourceId,
    string Name,
    string Direction,
    string Group,
    FinancialPlanMatrixAmountsResponse Amounts,
    string? EffectiveAssigned,
    string Status,
    string? Reason,
    IReadOnlyList<FinancialPlanMatrixDetailResponse> Details,
    FinancialPlanItemRefResponse? IncludedIn,
    bool HasOverride,
    bool Excluded,
    bool Closed,
    FinancialPlanFundBudgetResponse? FundBudget = null);

/// <summary>#126/#127: the breakdown of a debt repayment / goal saving item of a month (amounts in its currency; repaid — plan currency).</summary>
public sealed record FinancialPlanFundBudgetResponse(
    Guid CurrencyId,
    string Planned,
    string? Actual,
    string? Distributed,
    string? Unallocated,
    string Status,
    IReadOnlyList<FinancialPlanFundBudgetAllocationResponse> Allocations,
    string? Repaid,
    IReadOnlyList<string> Warnings);

/// <summary>#126: the part of a budget item one fund got (item currency and fund currency) and what is left to provide after it.</summary>
public sealed record FinancialPlanFundBudgetAllocationResponse(
    Guid FundId, string Name, int Priority, Guid FundCurrencyId, string? Amount, string? AmountInFundCurrency, string? LeftToProvide, string Status);

/// <summary>#126: the coverage forecast of a queued debt (fund currency); coveredMonth — yyyy-MM, null beyond the horizon or unknown.</summary>
public sealed record FinancialPlanDebtForecastResponse(
    Guid FundId,
    string Name,
    int Priority,
    Guid CurrencyId,
    string Remaining,
    string? LeftToProvide,
    string? CoveredMonth,
    bool BeyondHorizon,
    bool RateMissing,
    DateOnly? TargetDate,
    bool Overdue,
    bool OverdueRisk,
    string Status);

public sealed record FinancialPlanMatrixCoverageResponse(string Status, IReadOnlyList<string> Reasons)
{
    /// <summary>#142: the structured reasons behind <see cref="Reasons"/>.</summary>
    public IReadOnlyList<FinancialPlanCoverageReasonResponse> Details { get; init; } = [];

    public static FinancialPlanMatrixCoverageResponse Of(PlanCoverageStatus status, IReadOnlyList<PlanCoverageReason> details) =>
        new(status.ToString(), details.Select(d => d.Text).ToList()) { Details = FinancialPlanCoverageReasonResponse.Of(details) };
}

public sealed record FinancialPlanMatrixGroupResponse(string Group, FinancialPlanMatrixAmountsResponse Amounts, string? EffectiveAssigned);

public sealed record FinancialPlanMatrixOffPlanLineResponse(FinancialPlanMatrixAmountsResponse Amounts, IReadOnlyList<FinancialPlanMatrixDetailResponse> Details);

public sealed record FinancialPlanMatrixOffPlanResponse(FinancialPlanMatrixOffPlanLineResponse Income, FinancialPlanMatrixOffPlanLineResponse Expense);

public sealed record FinancialPlanMatrixReserveOutsidePlanResponse(string? Amount, IReadOnlyList<FinancialPlanMatrixDetailResponse> Details);

public sealed record FinancialPlanMatrixReconciliationResponse(
    string? ActualIncome, string? ActualExpense, string Status, IReadOnlyList<string> Reasons, FinancialPlanMatrixReserveOutsidePlanResponse ReserveOutsidePlan);

public sealed record FinancialPlanMatrixMonthResponse(
    string Month,
    string Timeframe,
    bool Closed,
    DateOnly? ActualAsOf,
    FinancialPlanMatrixBalanceResponse Opening,
    FinancialPlanMatrixBalanceResponse Closing,
    FinancialPlanMatrixAmountsResponse Income,
    FinancialPlanMatrixAmountsResponse Expense,
    FinancialPlanMatrixAmountsResponse Reserve,
    IReadOnlyList<FinancialPlanMatrixGroupResponse> Groups,
    FinancialPlanMatrixOffPlanResponse OffPlan,
    string? EffectiveAssigned,
    string? Unallocated,
    string FactIncome,
    string FactExpense,
    FinancialPlanMatrixReconciliationResponse Reconciliation,
    FinancialPlanMatrixDatedAmountResponse MinCash,
    FinancialPlanMatrixDatedAmountResponse MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    string? Deficit,
    string ReserveShortfall,
    FinancialPlanMatrixCoverageResponse Coverage,
    IReadOnlyList<FinancialPlanMatrixItemResponse> Items)
{
    /// <summary>#142: the completeness of closing.free itself (the month coverage is not carried onto it).</summary>
    public FinancialPlanMatrixCoverageResponse ClosingFreeCoverage { get; init; } = new("Complete", []);
}

public sealed record FinancialPlanMatrixClosedMonthsUnavailableResponse(string? Income, string? Expense, string? Reserve);

public sealed record FinancialPlanMatrixClosedMonthsResponse(
    int Count, string? Income, string? Expense, string? Reserve, string Status, IReadOnlyList<string> Reasons,
    FinancialPlanMatrixClosedMonthsUnavailableResponse Unavailable);

public sealed record FinancialPlanMatrixCurrentMonthResponse(string Month, DateOnly ActualAsOf);

public sealed record FinancialPlanMatrixTotalsResponse(
    FinancialPlanMatrixAmountsResponse Income,
    FinancialPlanMatrixAmountsResponse Expense,
    FinancialPlanMatrixAmountsResponse Reserve,
    IReadOnlyList<FinancialPlanMatrixGroupResponse> Groups,
    string? EffectiveAssigned,
    string? Unallocated,
    string FactIncome,
    string FactExpense,
    FinancialPlanMatrixClosedMonthsResponse ClosedMonths,
    FinancialPlanMatrixCurrentMonthResponse? CurrentMonth,
    FinancialPlanMatrixBalanceResponse Opening,
    FinancialPlanMatrixBalanceResponse Closing,
    FinancialPlanMatrixDatedAmountResponse MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    string? Deficit,
    string ReserveShortfall);

public sealed record FinancialPlanMatrixRowTemplateResponse(string State, string? Amount);

public sealed record FinancialPlanMatrixEditActionResponse(string Action, string? Reason, Guid? SourceCurrencyId);

public sealed record FinancialPlanMatrixRowEditActionsResponse(FinancialPlanMatrixEditActionResponse Template, FinancialPlanMatrixEditActionResponse Month);

public sealed record FinancialPlanMatrixRowResponse(
    string Kind,
    Guid SourceId,
    string Name,
    string Group,
    string Direction,
    bool Necessary,
    string? SecondaryLabel,
    string? UnavailableReason,
    FinancialPlanMatrixRowTemplateResponse Template,
    FinancialPlanMatrixRowEditActionsResponse EditAction);

public sealed record FinancialPlanMatrixPlanRefResponse(Guid PlanId, string Name);

public sealed record FinancialPlanMatrixApplicabilityResponse(string Month, string Status, IReadOnlyList<FinancialPlanMatrixPlanRefResponse> ConflictingPlans);

public sealed record FinancialPlanMatrixMainPageResponse(
    string Status,
    string? Month,
    string? MatrixFreeEnd,
    string? FreeEnd,
    string? AvailableToMonthEnd,
    Guid? CurrencyId,
    bool? Matches,
    string? Reason);

public sealed record FinancialPlanMatrixResponse(
    Guid PlanId,
    string Name,
    string Status,
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    Guid CurrencyId,
    string Scope,
    DateOnly RatesAsOfDate,
    string RateSource,
    bool IsEmpty,
    FinancialPlanMatrixCoverageResponse Coverage,
    IReadOnlyList<FinancialPlanMatrixMonthResponse> Months,
    FinancialPlanMatrixTotalsResponse Totals,
    IReadOnlyList<FinancialPlanMatrixRowResponse> Rows,
    IReadOnlyList<FinancialPlanMatrixApplicabilityResponse> Applicability,
    FinancialPlanMatrixMainPageResponse MainPage)
{
    /// <summary>#126: the debt queue with the coverage forecast over the plan period (empty without a debt repayment item).</summary>
    public IReadOnlyList<FinancialPlanDebtForecastResponse> DebtQueue { get; init; } = [];

    /// <summary>#142: the amounts left out of the projection for a missing rate (the rate reasons of the coverage refer to them).</summary>
    public IReadOnlyList<FinancialPlanExclusionResponse> Exclusions { get; init; } = [];
}

internal static class FinancialPlanMatrixResponseMapper
{
    private static string? N(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string S(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string M(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static FinancialPlanMatrixAmountsResponse A(MatrixAmounts a) => new(
        N(a.Planned), N(a.Actual), N(a.Remaining), N(a.Deviation), N(a.Forecast), N(a.ForecastDeviation),
        new FinancialPlanMatrixUnavailableResponse(
            a.Unavailable.Planned, a.Unavailable.Actual, a.Unavailable.Remaining, a.Unavailable.Deviation, a.Unavailable.Forecast,
            a.Unavailable.ForecastDeviation),
        a.WithoutPlan is { } w
            ? new FinancialPlanMatrixWithoutPlanResponse(
                N(w.Actual.Amount), N(w.Forecast.Amount),
                new FinancialPlanMatrixWithoutPlanUnavailableResponse(
                    w.Actual.Amount is null ? w.Actual.Reason ?? MatrixReason.Partial : null,
                    w.Forecast.Amount is null ? w.Forecast.Reason ?? MatrixReason.Partial : null))
            : null);

    private static FinancialPlanMatrixBalanceResponse B(MatrixBalance b) => new(N(b.Cash), N(b.Reserved), N(b.Free));

    private static FinancialPlanMatrixDatedAmountResponse D(PlanDatedAmount d) => new(N(d.Amount), d.Date);

    private static IReadOnlyList<FinancialPlanMatrixDetailResponse> Details(IEnumerable<MatrixDetail> details) =>
        details.Select(d => new FinancialPlanMatrixDetailResponse(d.Type, d.Date, N(d.Amount), d.Status, d.OperationId, d.Label)).ToList();

    private static IReadOnlyList<FinancialPlanMatrixGroupResponse> G(IEnumerable<MatrixGroupAmounts> groups) =>
        groups.Select(g => new FinancialPlanMatrixGroupResponse(g.Group, A(g.Amounts), N(g.EffectiveAssigned))).ToList();

    public static FinancialPlanMatrixResponse ToResponse(FinancialPlanMatrix m) => new(
        m.PlanId, m.Name, m.Status, m.AsOf, m.From, m.To, m.CurrencyId.Value, m.Scope.ToString(), m.RatesAsOfDate, m.RateSource, m.IsEmpty,
        FinancialPlanMatrixCoverageResponse.Of(m.CoverageStatus, m.CoverageDetails),
        m.Months.Select(month => new FinancialPlanMatrixMonthResponse(
            M(month.Month), month.Timeframe.ToString(), month.Closed, month.ActualAsOf, B(month.Opening), B(month.Closing),
            A(month.Income), A(month.Expense), A(month.Reserve), G(month.Groups),
            new FinancialPlanMatrixOffPlanResponse(
                new FinancialPlanMatrixOffPlanLineResponse(A(month.OffPlan.Income.Amounts), Details(month.OffPlan.Income.Details)),
                new FinancialPlanMatrixOffPlanLineResponse(A(month.OffPlan.Expense.Amounts), Details(month.OffPlan.Expense.Details))),
            N(month.EffectiveAssigned), N(month.Unallocated), S(month.FactIncome), S(month.FactExpense),
            new FinancialPlanMatrixReconciliationResponse(
                N(month.Reconciliation.ActualIncome), N(month.Reconciliation.ActualExpense), month.Reconciliation.Status.ToString(),
                month.Reconciliation.Reasons,
                new FinancialPlanMatrixReserveOutsidePlanResponse(
                    N(month.Reconciliation.ReserveOutsidePlan.Amount), Details(month.Reconciliation.ReserveOutsidePlan.Details))),
            D(month.MinCash), D(month.MinFree), month.FirstNegativeCashDate, month.FirstNegativeFreeDate, N(month.Deficit),
            S(month.ReserveShortfall), FinancialPlanMatrixCoverageResponse.Of(month.CoverageStatus, month.CoverageDetails),
            month.Items.Select(i => new FinancialPlanMatrixItemResponse(
                i.Kind.ToString(), i.SourceId, i.Name, i.Direction, i.Group, A(i.Amounts), N(i.EffectiveAssigned), i.Status, i.Reason,
                Details(i.Details), FinancialPlanItemRefResponse.Of(i.IncludedIn), i.HasOverride, i.Excluded, i.Closed,
                i.FundBudget is { } b ? FundBudget(b) : null)).ToList())
            {
                ClosingFreeCoverage = FinancialPlanMatrixCoverageResponse.Of(month.ClosingFreeCoverage.Status, month.ClosingFreeCoverage.Details),
            })
            .ToList(),
        new FinancialPlanMatrixTotalsResponse(
            A(m.Totals.Income), A(m.Totals.Expense), A(m.Totals.Reserve), G(m.Totals.Groups), N(m.Totals.EffectiveAssigned),
            N(m.Totals.Unallocated), S(m.Totals.FactIncome), S(m.Totals.FactExpense),
            new FinancialPlanMatrixClosedMonthsResponse(
                m.Totals.ClosedMonths.Count, N(m.Totals.ClosedMonths.Income), N(m.Totals.ClosedMonths.Expense), N(m.Totals.ClosedMonths.Reserve),
                m.Totals.ClosedMonths.Status, m.Totals.ClosedMonths.Reasons,
                new FinancialPlanMatrixClosedMonthsUnavailableResponse(
                    m.Totals.ClosedMonths.Unavailable.Income, m.Totals.ClosedMonths.Unavailable.Expense, m.Totals.ClosedMonths.Unavailable.Reserve)),
            m.Totals.CurrentMonth is { } current ? new FinancialPlanMatrixCurrentMonthResponse(M(current.Month), current.ActualAsOf) : null,
            B(m.Totals.Opening), B(m.Totals.Closing), D(m.Totals.MinFree),
            m.Totals.FirstNegativeCashDate, m.Totals.FirstNegativeFreeDate, N(m.Totals.Deficit), S(m.Totals.ReserveShortfall)),
        m.Rows.Select(r => new FinancialPlanMatrixRowResponse(
            r.Kind.ToString(), r.SourceId, r.Name, r.Group, r.Direction, r.Necessary, r.SecondaryLabel, r.UnavailableReason,
            new FinancialPlanMatrixRowTemplateResponse(r.Template.State, N(r.Template.Amount)),
            new FinancialPlanMatrixRowEditActionsResponse(
                new FinancialPlanMatrixEditActionResponse(r.EditAction.Template.Action, r.EditAction.Template.Reason, r.EditAction.Template.SourceCurrencyId?.Value),
                new FinancialPlanMatrixEditActionResponse(r.EditAction.Month.Action, r.EditAction.Month.Reason, r.EditAction.Month.SourceCurrencyId?.Value)))).ToList(),
        m.Applicability.Select(a => new FinancialPlanMatrixApplicabilityResponse(
            M(a.Month), a.Status, a.ConflictingPlans.Select(p => new FinancialPlanMatrixPlanRefResponse(p.PlanId, p.Name)).ToList())).ToList(),
        new FinancialPlanMatrixMainPageResponse(
            m.MainPage.Status.ToString(), m.MainPage.Month is { } mainMonth ? M(mainMonth) : null, N(m.MainPage.MatrixFreeEnd),
            N(m.MainPage.FreeEnd), N(m.MainPage.AvailableToMonthEnd), m.MainPage.CurrencyId?.Value, m.MainPage.Matches, m.MainPage.Reason))
    {
        DebtQueue = DebtQueue(m.DebtQueue),
        Exclusions = m.Exclusions.Select(e => FinancialPlanExclusionResponse.Of(e, m.CurrencyId)).ToList(),
    };

    public static FinancialPlanFundBudgetResponse FundBudget(MatrixFundBudget b) => new(
        b.CurrencyId, S(b.Planned), N(b.Actual), N(b.Distributed), N(b.Unallocated), b.Status,
        b.Allocations.Select(a => new FinancialPlanFundBudgetAllocationResponse(
            a.FundId.Value, a.Name, a.Priority, a.FundCurrencyId.Value, N(a.Amount), N(a.AmountInFundCurrency), N(a.LeftToProvide), a.Status.ToString())).ToList(),
        N(b.Repaid), b.Warnings);

    public static IReadOnlyList<FinancialPlanDebtForecastResponse> DebtQueue(IEnumerable<PlanDebtForecast> queue) =>
        queue.Select(d => new FinancialPlanDebtForecastResponse(
            d.FundId.Value, d.Name, d.Priority, d.CurrencyId.Value, S(d.Remaining), N(d.LeftToProvide),
            d.CoveredMonth is { } month ? M(month) : null, d.BeyondHorizon, d.RateMissing, d.TargetDate, d.Overdue, d.OverdueRisk, d.Status)).ToList();
}

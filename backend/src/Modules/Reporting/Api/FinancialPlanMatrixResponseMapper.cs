using System.Globalization;
using LupexWallet.Reporting.Application;

namespace LupexWallet.Reporting.Api;

// DTO по контракту docs/api/openapi.yaml (схема FinancialPlanMatrix, R5, ADR-0020 §5–6). Суммы — строки decimal или null.

public sealed record FinancialPlanMatrixAmountsResponse(
    string? Baseline, string? Planned, string? Actual, string? Remaining, string? Forecast, string? Deviation);

public sealed record FinancialPlanMatrixDatedAmountResponse(string? Amount, DateOnly? Date);

public sealed record FinancialPlanMatrixBalanceResponse(string? Cash, string? Reserved, string? Free);

public sealed record FinancialPlanMatrixDetailResponse(string Type, DateOnly? Date, string? Amount, string? Status, Guid? OperationId);

public sealed record FinancialPlanMatrixItemResponse(
    string Kind,
    Guid SourceId,
    string Name,
    string Direction,
    FinancialPlanMatrixAmountsResponse Amounts,
    string Status,
    string? Reason,
    IReadOnlyList<FinancialPlanMatrixDetailResponse> Details,
    FinancialPlanItemRefResponse? IncludedIn);

public sealed record FinancialPlanMatrixCoverageResponse(string Status, IReadOnlyList<string> Reasons);

public sealed record FinancialPlanMatrixMonthResponse(
    string Month,
    string Timeframe,
    bool Closed,
    FinancialPlanMatrixBalanceResponse Opening,
    FinancialPlanMatrixBalanceResponse Closing,
    FinancialPlanMatrixAmountsResponse Income,
    FinancialPlanMatrixAmountsResponse Assigned,
    string? UnallocatedBaseline,
    string? Unallocated,
    string FactIncome,
    string FactExpense,
    FinancialPlanMatrixDatedAmountResponse MinCash,
    FinancialPlanMatrixDatedAmountResponse MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    string? Deficit,
    string ReserveShortfall,
    FinancialPlanMatrixCoverageResponse Coverage,
    IReadOnlyList<FinancialPlanMatrixItemResponse> Items);

public sealed record FinancialPlanMatrixTotalsResponse(
    FinancialPlanMatrixAmountsResponse Income,
    FinancialPlanMatrixAmountsResponse Assigned,
    string? UnallocatedBaseline,
    string? Unallocated,
    string FactIncome,
    string FactExpense,
    FinancialPlanMatrixBalanceResponse Opening,
    FinancialPlanMatrixBalanceResponse Closing,
    FinancialPlanMatrixDatedAmountResponse MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    string? Deficit,
    string ReserveShortfall);

public sealed record FinancialPlanMatrixBaselineResponse(int Number, DateTimeOffset ApprovedAt, DateOnly AsOf, DateOnly RatesAsOfDate);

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
    FinancialPlanMatrixBaselineResponse? Baseline,
    FinancialPlanMatrixCoverageResponse Coverage,
    IReadOnlyList<FinancialPlanMatrixMonthResponse> Months,
    FinancialPlanMatrixTotalsResponse Totals,
    FinancialPlanMatrixMainPageResponse MainPage);

internal static class FinancialPlanMatrixResponseMapper
{
    private static string? N(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string S(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static FinancialPlanMatrixAmountsResponse A(MatrixAmounts a) =>
        new(N(a.Baseline), N(a.Planned), N(a.Actual), N(a.Remaining), N(a.Forecast), N(a.Deviation));

    private static FinancialPlanMatrixBalanceResponse B(MatrixBalance b) => new(N(b.Cash), N(b.Reserved), N(b.Free));

    private static FinancialPlanMatrixDatedAmountResponse D(PlanDatedAmount d) => new(N(d.Amount), d.Date);

    public static FinancialPlanMatrixResponse ToResponse(FinancialPlanMatrix m) => new(
        m.PlanId, m.Name, m.Status, m.AsOf, m.From, m.To, m.CurrencyId.Value, m.Scope.ToString(), m.RatesAsOfDate, m.RateSource,
        m.Baseline is { } b ? new FinancialPlanMatrixBaselineResponse(b.Number, b.ApprovedAt, b.AsOf, b.RatesAsOfDate) : null,
        new FinancialPlanMatrixCoverageResponse(m.CoverageStatus.ToString(), m.CoverageReasons),
        m.Months.Select(month => new FinancialPlanMatrixMonthResponse(
            $"{month.Month:yyyy-MM}", month.Timeframe.ToString(), month.Closed, B(month.Opening), B(month.Closing),
            A(month.Income), A(month.Assigned), N(month.UnallocatedBaseline), N(month.Unallocated), S(month.FactIncome), S(month.FactExpense),
            D(month.MinCash), D(month.MinFree), month.FirstNegativeCashDate, month.FirstNegativeFreeDate, N(month.Deficit),
            S(month.ReserveShortfall), new FinancialPlanMatrixCoverageResponse(month.CoverageStatus.ToString(), month.CoverageReasons),
            month.Items.Select(i => new FinancialPlanMatrixItemResponse(
                i.Kind.ToString(), i.SourceId, i.Name, i.Direction, A(i.Amounts), i.Status, i.Reason,
                i.Details.Select(d => new FinancialPlanMatrixDetailResponse(d.Type, d.Date, N(d.Amount), d.Status, d.OperationId)).ToList(),
                FinancialPlanItemRefResponse.Of(i.IncludedIn))).ToList()))
            .ToList(),
        new FinancialPlanMatrixTotalsResponse(
            A(m.Totals.Income), A(m.Totals.Assigned), N(m.Totals.UnallocatedBaseline), N(m.Totals.Unallocated),
            S(m.Totals.FactIncome), S(m.Totals.FactExpense), B(m.Totals.Opening), B(m.Totals.Closing), D(m.Totals.MinFree),
            m.Totals.FirstNegativeCashDate, m.Totals.FirstNegativeFreeDate, N(m.Totals.Deficit), S(m.Totals.ReserveShortfall)),
        new FinancialPlanMatrixMainPageResponse(
            m.MainPage.Status.ToString(), m.MainPage.Month is { } month ? $"{month:yyyy-MM}" : null, N(m.MainPage.MatrixFreeEnd),
            N(m.MainPage.FreeEnd), N(m.MainPage.AvailableToMonthEnd), m.MainPage.CurrencyId?.Value, m.MainPage.Matches, m.MainPage.Reason));
}

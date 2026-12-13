using System.Globalization;
using LupexWallet.Planning.Application;

namespace LupexWallet.Reporting.Api;

// DTO по контракту docs/api/openapi.yaml (схема FinancialPlanExpansion, ADR-0020 §5, R4): та же форма, что у ревизии плана.

public sealed record FinancialPlanExpansionItemResponse(
    string Kind, Guid SourceId, string Name, string Direction, string? Amount, string Status, string? Reason);

public sealed record FinancialPlanExpansionMonthResponse(
    string Month, bool Closed, string? Income, string? Assigned, string? Unallocated, IReadOnlyList<FinancialPlanExpansionItemResponse> Items);

public sealed record FinancialPlanExpansionCoverageContract(string Status, IReadOnlyList<string> Reasons);

public sealed record FinancialPlanRollingForecastResponse(
    DateOnly AsOf,
    Guid CurrencyId,
    DateOnly RatesAsOfDate,
    string RateSource,
    FinancialPlanExpansionCoverageContract Coverage,
    IReadOnlyList<FinancialPlanExpansionMonthResponse> Months);

internal static class FinancialPlanRollingResponseMapper
{
    private static string? Amount(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    public static FinancialPlanRollingForecastResponse ToResponse(FinancialPlanExpansionView view) => new(
        view.AsOf, view.CurrencyId.Value, view.RatesAsOfDate, view.RateSource,
        new FinancialPlanExpansionCoverageContract(view.CoverageStatus, view.CoverageReasons),
        view.Months.Select(m => new FinancialPlanExpansionMonthResponse(
            $"{m.Month:yyyy-MM}", m.Closed, Amount(m.Income), Amount(m.Assigned), Amount(m.Unallocated),
            m.Items.Select(i => new FinancialPlanExpansionItemResponse(
                i.Kind.ToString(), i.SourceId, i.Name, i.Direction, Amount(i.Amount), i.Status, i.Reason)).ToList())).ToList());
}

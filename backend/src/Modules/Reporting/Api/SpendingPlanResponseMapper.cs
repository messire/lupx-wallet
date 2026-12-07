using System.Globalization;
using LupexWallet.Reporting.Application;

namespace LupexWallet.Reporting.Api;

/// <summary>Maps the spending-plan read model to the contract (openapi SpendingPlanSummary, SpendingPlanPacing).</summary>
internal static class SpendingPlanResponseMapper
{
    public static SpendingPlanSummaryListResponse ToResponse(SpendingPlanListView view) =>
        new(view.AsOf, view.Items.Select(Summary).ToList());

    public static SpendingPlanPacingResponse ToResponse(SpendingPlanDetailView view) => new(
        view.AsOf,
        Summary(view.Plan),
        view.Plan.Pacing.Days.Select(d => new SpendingPlanDayResponse(
            d.Date, d.Index, d.State.ToString(), F(d.Plan), F(d.PlannedCumulative), F(d.Actual), F(d.ActualCumulative),
            F(d.DailyDeviation), F(d.CumulativeDeviation), F(d.DynamicLimit), d.Partial)).ToList(),
        view.Plan.Pacing.Exclusions.Select(e => new SpendingPlanExclusionResponse(
            e.OperationId.Value, e.Date, F(e.Amount), e.CurrencyId.Value, e.Reason)).ToList());

    public static SpendingPlanAvailableAmountResponse ToResponse(SpendingPlanAvailableAmountDto dto) => new(
        dto.CurrencyId, F(dto.Amount), dto.Partial ? "Partial" : "Complete", dto.ExcludedAccountIds, dto.RatesAsOfDate);

    private static SpendingPlanSummaryResponse Summary(SpendingPlanPacingView view)
    {
        var p = view.Pacing.Plan;
        var s = view.Pacing.Summary;
        return new SpendingPlanSummaryResponse(
            new SpendingPlanPlanResponse(
                p.Id.Value, p.Name, p.CurrencyId.Value, F(p.Amount), p.StartDate, p.EndDate, p.FinishedOn,
                p.WalletIds, p.OperationTypeIds, s.Status.ToString(), p.CreatedAt, p.UpdatedAt),
            s.DaysTotal,
            s.DaysCompleted,
            s.DaysLeft,
            F(s.DailyLimit),
            F(s.Spent),
            F(s.Remaining),
            F(s.Deficit),
            F(s.PlannedToDate),
            F(s.DeviationToDate),
            F(s.DynamicLimit),
            F(s.TodayAverageLimit),
            F(s.TodaySpent),
            s.Partial ? "Partial" : "Complete",
            new SpendingPlanScopeResponse(
                view.Scope.Wallets.Select(w => new SpendingPlanScopeWalletResponse(w.Id, w.Name, w.IsDeleted)).ToList(),
                view.Scope.OperationTypes.Select(t => new SpendingPlanScopeTypeResponse(t.Id, t.Name, t.Path, t.IsArchived)).ToList()));
    }

    private static string F(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? F(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
}

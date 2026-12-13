using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Expansion of a saved plan into planned amounts by month (ADR-0020 §5, R4) over the shared projection: one
/// <see cref="GetFinancialPlanQuery"/> of the plan period, currency and scope with the plan's own assignments, then a pure
/// mapping (<see cref="Map"/>). Implements Planning's reverse port <see cref="IFinancialPlanExpansion"/> (the baseline of an
/// approved revision) and serves the rolling forecast of a plan. Creates nothing.
/// </summary>
public sealed class FinancialPlanExpansionService(ISender sender, IBusinessDateProvider businessDate) : IFinancialPlanExpansion
{
    public async Task<FinancialPlanExpansionView> ExpandAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken)
    {
        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var result = await sender.Send(
            new GetFinancialPlanQuery(plan.From, plan.To, plan.CurrencyId.Value, scope, []) { SavedPlan = plan }, cancellationToken);
        if (result.View is not { } view)
        {
            var reason = result.PrimaryWalletMissing ? "Нет основного кошелька" : result.ValidationError ?? "Прогноз недоступен";
            return new FinancialPlanExpansionView(asOf, plan.CurrencyId, asOf, "", "Unavailable", [reason], []);
        }

        return Map(plan, view.Plan);
    }

    /// <summary>The pure part: a calculated projection of the plan period mapped to the plan's entries by month.</summary>
    public static FinancialPlanExpansionView Map(FinancialPlanDefinitionView plan, FinancialPlanResult result)
    {
        var asOf = result.AsOf;
        var assignments = result.Assignments?.Items ?? [];
        var directions = result.Scheduled.Items
            .Where(i => i.PlannedTransactionId is not null)
            .GroupBy(i => i.PlannedTransactionId!.Value.Value)
            .ToDictionary(g => g.Key, g => g.First().Direction);
        var months = new List<FinancialPlanExpandedMonth>();
        foreach (var month in plan.Months.OrderBy(m => m.Month))
        {
            var monthEnd = month.Month.AddMonths(1).AddDays(-1);
            var closed = monthEnd < asOf;
            var items = new List<FinancialPlanExpandedItem>();
            foreach (var entry in month.Entries)
            {
                var name = entry.Name ?? string.Empty;
                if (entry.UnavailableReason is { } unavailable)
                {
                    items.Add(new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, Direction(entry, directions), null, "Unavailable", unavailable));
                    continue;
                }

                items.Add(entry.Kind switch
                {
                    FinancialPlanEntryKind.PlannedTransaction => Scheduled(
                        entry, name, Direction(entry, directions),
                        result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence
                                                          && i.PlannedTransactionId?.Value == entry.SourceId
                                                          && i.EffectiveDate >= month.Month && i.EffectiveDate <= monthEnd).ToList()),
                    FinancialPlanEntryKind.Loan => Scheduled(
                        entry, name, "Expense",
                        result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem
                                                          && i.LoanId?.Value == entry.SourceId
                                                          && i.EffectiveDate >= month.Month && i.EffectiveDate <= monthEnd).ToList()),
                    FinancialPlanEntryKind.Fund => Fund(entry, name, closed, result.Reserves.PlannedReserves
                        .Where(r => r.FundId.Value == entry.SourceId && r.Date >= month.Month && r.Date <= monthEnd).ToList()),
                    _ => Assignment(entry, name, assignments.FirstOrDefault(a => a.Month == month.Month && a.SourceId == entry.SourceId)),
                });
            }

            var rateMissing = items.Any(i => i.Status == "RateMissing");
            var counted = items.Where(i => i.Amount is not null && i.Status is "Ok" or "Conflict").ToList();
            decimal? income = rateMissing ? null : counted.Where(i => i.Direction == "Income").Sum(i => i.Amount!.Value);
            decimal? assigned = rateMissing ? null : counted.Where(i => i.Direction != "Income").Sum(i => i.Amount!.Value);
            months.Add(new FinancialPlanExpandedMonth(
                month.Month, closed, income, assigned, rateMissing ? null : income - assigned, items));
        }

        var all = months.SelectMany(m => m.Items).ToList();
        var reasons = new List<string>();
        var missing = all.Count(i => i.Status == "RateMissing");
        if (missing > 0)
        {
            reasons.Add($"Без курса: {missing}");
        }

        var unavailableCount = all.Where(i => i.Status == "Unavailable").Select(i => (i.Kind, i.SourceId)).Distinct().Count();
        if (unavailableCount > 0)
        {
            reasons.Add($"Недоступные источники: {unavailableCount}");
        }

        return new FinancialPlanExpansionView(
            asOf, plan.CurrencyId, result.LatestRatesAsOfDate, result.RateSource, reasons.Count > 0 ? "Partial" : "Complete", reasons, months);
    }

    private static string Direction(FinancialPlanEntryView entry, IReadOnlyDictionary<Guid, PlanDirection> directions) => entry.Kind switch
    {
        FinancialPlanEntryKind.PlannedTransaction => directions.TryGetValue(entry.SourceId, out var d) && d == PlanDirection.Income ? "Income" : "Expense",
        FinancialPlanEntryKind.Loan => "Expense",
        FinancialPlanEntryKind.Fund => "Reserve",
        _ => "Limit",
    };

    /// <summary>Planned transaction or loan: the assigned (planned) amounts of the month's items of the scope.</summary>
    private static FinancialPlanExpandedItem Scheduled(
        FinancialPlanEntryView entry, string name, string direction, IReadOnlyList<PlanScheduleItemResult> items)
    {
        if (items.Count > 0 && items.All(i => i.ScopeMembership != PlanScopeMembership.InScope))
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, direction, null, "OutsideScope", "Источник вне области плана");
        }

        var inScope = items.Where(i => i.ScopeMembership == PlanScopeMembership.InScope).ToList();
        if (inScope.Any(i => !i.IsValued))
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, direction, null, "RateMissing", "Нет курса");
        }

        return new FinancialPlanExpandedItem(
            entry.Kind, entry.SourceId, name, direction, inScope.Sum(i => i.Assigned.ConvertedAmount!.Value), "Ok", null);
    }

    /// <summary>Fund contributions of the month from asOf on (a closed month is not expanded — no history of the forecast).</summary>
    private static FinancialPlanExpandedItem Fund(FinancialPlanEntryView entry, string name, bool closed, IReadOnlyList<PlanPlannedReserve> reserves)
    {
        if (closed)
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, "Reserve", null, "NotForecast", "Взносы прошлого месяца не прогнозируются");
        }

        if (reserves.Any(r => r.Amount.ConvertedAmount is null))
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, "Reserve", null, "RateMissing", "Нет курса");
        }

        return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, "Reserve", reserves.Sum(r => r.Amount.ConvertedAmount!.Value), "Ok", null);
    }

    /// <summary>An everyday assignment or a budget link: its limit in the month (plan currency).</summary>
    private static FinancialPlanExpandedItem Assignment(FinancialPlanEntryView entry, string name, PlanAssignmentResult? assignment)
    {
        if (assignment is null)
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, "Limit", entry.Amount, "Ok", null);
        }

        var status = assignment.Status switch
        {
            PlanAssignmentStatus.Ok or PlanAssignmentStatus.Closed => "Ok",
            PlanAssignmentStatus.NoBudget => "NoBudget",
            PlanAssignmentStatus.Conflict => "Conflict",
            _ => "RateMissing",
        };
        var label = entry.Kind == FinancialPlanEntryKind.BudgetCategory && name.Length == 0 ? assignment.Name : name;
        return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, label, "Limit", assignment.Limit, status, assignment.Reason);
    }
}

/// <summary>GET /reporting/financial-plans/{id}/rolling-forecast: the expansion of a saved plan on the current data.</summary>
public sealed record GetFinancialPlanRollingForecastQuery(Guid Id) : IRequest<FinancialPlanExpansionView?>, ISnapshotQuery<FinancialPlanExpansionView?>;

public sealed class GetFinancialPlanRollingForecastQueryHandler(IFinancialPlansSource plans, FinancialPlanExpansionService expansion)
    : IRequestHandler<GetFinancialPlanRollingForecastQuery, FinancialPlanExpansionView?>
{
    public async Task<FinancialPlanExpansionView?> Handle(GetFinancialPlanRollingForecastQuery request, CancellationToken cancellationToken) =>
        await plans.GetWithSourcesAsync(request.Id, cancellationToken) is { } plan
            ? await expansion.ExpandAsync(plan, cancellationToken)
            : null;
}

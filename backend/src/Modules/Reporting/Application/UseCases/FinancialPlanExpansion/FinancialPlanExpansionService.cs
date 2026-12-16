using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Expansion of a saved plan into planned amounts by month (ADR-0020 §5, R4) over the shared projection: one
/// <see cref="GetFinancialPlanQuery"/> of the plan period, currency and scope with the plan's own assignments, then a pure
/// mapping (<see cref="Map"/>) — the rolling forecast of a plan (effective assignments on the current data). Implements
/// Planning's reverse port <see cref="IFinancialPlanExpansion"/>: the nominal intents of the open months for the background
/// capture (ADR-0024 §3, §5; <see cref="Capture"/>). Creates nothing.
/// </summary>
public sealed class FinancialPlanExpansionService(
    ISender sender, IBusinessDateProvider businessDate, SavedPlanFundFacts fundFacts, IFundReservePlansSource fundPlans)
    : IFinancialPlanExpansion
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

        return Map(plan, view.Plan, await fundFacts.ListAsync(plan, asOf, cancellationToken));
    }

    public async Task<FinancialPlanIntentCapture> CaptureIntentsAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken)
    {
        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var result = await sender.Send(
            new GetFinancialPlanQuery(plan.From, plan.To, plan.CurrencyId.Value, scope, []) { SavedPlan = plan }, cancellationToken);
        if (result.View is not { } view)
        {
            // Nothing is captured without the projection: the next pass or signal retries (no row is written as 0).
            throw new InvalidOperationException(
                $"Фиксация намерения плана {plan.Id} не выполнена: {(result.PrimaryWalletMissing ? "нет основного кошелька" : result.ValidationError ?? "прогноз недоступен")}");
        }

        var monthStart = new DateOnly(asOf.Year, asOf.Month, 1);
        var hasFunds = plan.Months.Any(m => m.Entries.Any(e => e.Kind == FinancialPlanEntryKind.Fund));
        var records = hasFunds ? await fundFacts.ListRecordsAsync(plan, cancellationToken) : [];
        var schedules = hasFunds
            ? await fundPlans.ListSchedulesAsync(monthStart > plan.From ? monthStart : plan.From, plan.To, cancellationToken)
            : [];
        return Capture(plan, view.Plan, records, schedules);
    }

    /// <summary>
    /// The pure part of the capture (ADR-0024 §5): the nominal intents of every reference of the open months (last day ≥ asOf),
    /// in the currency of the source. Planned transaction — the planned amount of each occurrence of the scope by its effective
    /// date (key — the occurrence date; skipped — 0); loan — the amount of each schedule item by its due date; budget link — the
    /// limit of the category in the chosen budget of the month (key yyyy-MM; no budget — no occurrence; two budgets — unknown);
    /// fund with a nominal — its execution records of the month (the planned amount; a cancelled remainder — the executed amount),
    /// the still expected occurrences of the projection (executed + still needed; no rate — unknown) and the schedule dates of the
    /// month already passed without a record (unknown: they passed before the capture, ADR-0024 §5 «взнос до начала фиксации»);
    /// Surplus / Manual without a plan — not applicable.
    /// </summary>
    public static FinancialPlanIntentCapture Capture(
        FinancialPlanDefinitionView plan,
        FinancialPlanResult result,
        IReadOnlyList<MatrixFundRecord> records,
        IReadOnlyList<FundScheduleView> schedules)
    {
        var asOf = result.AsOf;
        var sources = new List<FinancialPlanCapturedSource>();
        foreach (var month in plan.Months.Where(m => m.Month.AddMonths(1).AddDays(-1) >= asOf))
        {
            var monthEnd = month.Month.AddMonths(1).AddDays(-1);
            bool InMonth(DateOnly? date) => date is { } d && d >= month.Month && d <= monthEnd;
            // #126/#127: a budget item keeps its planned amount in the plan itself (template versions by month) — nothing to capture.
            foreach (var entry in month.Entries
                         .Where(e => e.Kind is not (FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving))
                         .DistinctBy(e => (e.Kind, e.SourceId)))
            {
                var occurrences = new List<FinancialPlanCapturedOccurrence>();
                var notApplicable = false;
                switch (entry.Kind)
                {
                    case FinancialPlanEntryKind.PlannedTransaction:
                        foreach (var item in result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence
                                                                               && i.PlannedTransactionId?.Value == entry.SourceId
                                                                               && i.ScopeMembership == PlanScopeMembership.InScope
                                                                               && InMonth(i.EffectiveDate)))
                        {
                            occurrences.Add(new FinancialPlanCapturedOccurrence(
                                Key(item.OccurrenceDate ?? item.OriginalDate ?? item.EffectiveDate!.Value), item.EffectiveDate,
                                item.Status == PlanItemStatus.Skipped ? 0m : item.Assigned.Amount, item.CurrencyId));
                        }

                        break;
                    case FinancialPlanEntryKind.Loan:
                        foreach (var item in result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem
                                                                               && i.LoanId?.Value == entry.SourceId
                                                                               && i.ScopeMembership == PlanScopeMembership.InScope
                                                                               && InMonth(i.EffectiveDate)))
                        {
                            occurrences.Add(new FinancialPlanCapturedOccurrence(
                                Key(item.OriginalDate ?? item.EffectiveDate!.Value), item.EffectiveDate, item.Assigned.Amount, item.CurrencyId));
                        }

                        break;
                    case FinancialPlanEntryKind.BudgetCategory:
                    {
                        var label = month.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                        var limits = result.Budgets.FirstOrDefault(b => b.Month == label)?.Budgets
                            .Where(b => b.IsSelected)
                            .SelectMany(b => b.Categories.Where(c => c.ExpenseCategoryId.Value == entry.SourceId).Select(c => (b.CurrencyId, c)))
                            .ToList() ?? [];
                        if (limits.Count == 1 && !limits[0].c.IsConflict)
                        {
                            occurrences.Add(new FinancialPlanCapturedOccurrence(label, month.Month, limits[0].c.Limit, limits[0].CurrencyId));
                        }
                        else if (limits.Count > 1 || limits.Any(l => l.c.IsConflict))
                        {
                            occurrences.Add(new FinancialPlanCapturedOccurrence(label, month.Month, null, null));
                        }

                        break;
                    }

                    case FinancialPlanEntryKind.Fund:
                    {
                        var schedule = schedules.FirstOrDefault(s => s.FundId.Value == entry.SourceId);
                        if (schedule is { HasPlannedAmount: false })
                        {
                            notApplicable = true;
                            break;
                        }

                        var covered = new HashSet<(Guid, DateOnly)>();
                        foreach (var record in records.Where(r => r.FundId == entry.SourceId && InMonth(r.OriginalDate) && r.PlannedAmount is not null))
                        {
                            occurrences.Add(new FinancialPlanCapturedOccurrence(
                                record.Key, record.OriginalDate, record.RemainderCancelled ? record.ExecutedAmount : record.PlannedAmount,
                                record.CurrencyId, Executed: true));
                            covered.Add((record.ScheduleId, record.OriginalDate));
                        }

                        foreach (var reserve in result.Reserves.PlannedReserves.Where(r => r.FundId.Value == entry.SourceId && r.BudgetEntryId is null && InMonth(r.OriginalDate)))
                        {
                            if (!covered.Add((reserve.ReservePlanId, reserve.OriginalDate)))
                            {
                                continue;
                            }

                            occurrences.Add(new FinancialPlanCapturedOccurrence(
                                $"{reserve.ReservePlanId}:{reserve.Revision}:{Key(reserve.OriginalDate)}", reserve.OriginalDate,
                                reserve.Required is { } required ? reserve.ExecutedAmount + required : null, reserve.CurrencyId));
                        }

                        foreach (var date in schedule?.Dates.Where(d => InMonth(d.Date) && d.Date < asOf) ?? [])
                        {
                            if (covered.Add((date.ScheduleId, date.Date)))
                            {
                                occurrences.Add(new FinancialPlanCapturedOccurrence($"{date.ScheduleId}:{date.Revision}:{Key(date.Date)}", date.Date, null, null));
                            }
                        }

                        break;
                    }
                }

                sources.Add(new FinancialPlanCapturedSource(month.Month, entry.Kind, entry.SourceId, notApplicable, occurrences));
            }
        }

        return new FinancialPlanIntentCapture(asOf, sources);
    }

    private static string Key(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The pure part: a calculated projection of the plan period mapped to the plan's entries by month, with the executed fund
    /// contributions of the plan scope (<paramref name="fundFacts"/>, plan currency, by occurrence date).
    /// <para>Release blocker #98 — every assignment once: a planned transaction or loan of the month whose operation type is one of
    /// a limit's of the same month (everyday assignment or budget category link) is inside that cap (<c>IncludedIn</c>); the limit
    /// is assigned max(cap, the scheduled amounts inside it) and the items inside it do not add to the month. A fund is assigned
    /// what was executed for the occurrences of the month plus what is still expected in it, so an execution does not free the
    /// assignment. A planned transaction whose direction cannot be read is <c>Unknown</c> — neither income nor an assignment.</para>
    /// </summary>
    public static FinancialPlanExpansionView Map(
        FinancialPlanDefinitionView plan, FinancialPlanResult result, IReadOnlyList<MatrixFundFact>? fundFacts = null)
    {
        var asOf = result.AsOf;
        var facts = fundFacts ?? [];
        var assignments = result.AppliedPlans.FirstOrDefault(p => p.PlanId == plan.Id)?.Items ?? [];
        var directions = result.Scheduled.Items
            .Where(i => i.PlannedTransactionId is not null)
            .GroupBy(i => i.PlannedTransactionId!.Value.Value)
            .ToDictionary(g => g.Key, g => g.First().Direction);
        var months = new List<FinancialPlanExpandedMonth>();
        var unknownDirections = new HashSet<Guid>();
        foreach (var month in plan.Months.OrderBy(m => m.Month))
        {
            var monthEnd = month.Month.AddMonths(1).AddDays(-1);
            var closed = monthEnd < asOf;
            var items = new List<FinancialPlanExpandedItem>();
            foreach (var entry in month.Entries)
            {
                var name = entry.Name ?? string.Empty;
                var direction = Direction(entry, directions);
                if (direction == UnknownDirection)
                {
                    unknownDirections.Add(entry.SourceId);
                }

                if (entry.UnavailableReason is { } unavailable)
                {
                    items.Add(new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, direction, null, "Unavailable", unavailable));
                    continue;
                }

                items.Add(entry.Kind switch
                {
                    FinancialPlanEntryKind.PlannedTransaction => Scheduled(
                        entry, name, direction,
                        result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence
                                                          && i.PlannedTransactionId?.Value == entry.SourceId
                                                          && i.EffectiveDate >= month.Month && i.EffectiveDate <= monthEnd).ToList()),
                    FinancialPlanEntryKind.Loan => Scheduled(
                        entry, name, "Expense",
                        result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem
                                                          && i.LoanId?.Value == entry.SourceId
                                                          && i.EffectiveDate >= month.Month && i.EffectiveDate <= monthEnd).ToList()),
                    FinancialPlanEntryKind.Fund => Fund(
                        entry, name,
                        facts.Where(f => f.FundId == entry.SourceId && f.Date >= month.Month && f.Date <= monthEnd).ToList(),
                        result.Reserves.PlannedReserves.Where(r => r.FundId.Value == entry.SourceId && r.BudgetEntryId is null && r.Date >= month.Month && r.Date <= monthEnd).ToList()),
                    FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving => FundBudget(entry, name, month.Month, result),
                    _ => Assignment(entry, name, assignments.FirstOrDefault(a => a.Month == month.Month && a.SourceId == entry.SourceId)),
                });
            }

            items = SavedPlanLimitAttribution.Apply(month.Month, items, assignments, result);
            var rateMissing = items.Any(i => i.Status == "RateMissing");
            var counted = items.Where(i => i.Amount is not null && i.Status is "Ok" or "Conflict" && i.IncludedIn is null).ToList();
            decimal? income = rateMissing ? null : counted.Where(i => i.Direction == "Income").Sum(i => i.Amount!.Value);
            decimal? assigned = rateMissing ? null : counted.Where(i => SavedPlanLimitAttribution.IsAssignment(i.Direction)).Sum(i => i.Amount!.Value);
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

        if (unknownDirections.Count > 0)
        {
            reasons.Add($"Неизвестное направление: {unknownDirections.Count}");
        }

        return new FinancialPlanExpansionView(
            asOf, plan.CurrencyId, result.LatestRatesAsOfDate, result.RateSource, reasons.Count > 0 ? "Partial" : "Complete", reasons, months);
    }

    /// <summary>Direction of a planned transaction whose source cannot tell it (deleted): never an expense by default (#98).</summary>
    public const string UnknownDirection = "Unknown";

    private static string Direction(FinancialPlanEntryView entry, IReadOnlyDictionary<Guid, PlanDirection> directions) => entry.Kind switch
    {
        FinancialPlanEntryKind.PlannedTransaction => entry.Direction is "Income" or "Expense"
            ? entry.Direction
            : directions.TryGetValue(entry.SourceId, out var d)
                ? d == PlanDirection.Income ? "Income" : "Expense"
                : UnknownDirection,
        FinancialPlanEntryKind.Loan => "Expense",
        FinancialPlanEntryKind.Fund or FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving => "Reserve",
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

    /// <summary>
    /// Fund contributions of the month (#98): executed for the occurrences of the month (fact) plus still expected in it (an open
    /// remainder of an earlier occurrence is dated asOf by Funds, so it is counted once). An unknown amount — no rate — is
    /// unknown, never 0.
    /// </summary>
    private static FinancialPlanExpandedItem Fund(
        FinancialPlanEntryView entry, string name, IReadOnlyList<MatrixFundFact> facts, IReadOnlyList<PlanPlannedReserve> reserves)
    {
        if (facts.Any(f => f.Amount is null) || reserves.Any(r => r.Amount.ConvertedAmount is null))
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, name, "Reserve", null, "RateMissing", "Нет курса");
        }

        return new FinancialPlanExpandedItem(
            entry.Kind, entry.SourceId, name, "Reserve",
            facts.Sum(f => f.Amount!.Value) + reserves.Sum(r => r.Amount.ConvertedAmount!.Value), "Ok", null);
    }

    /// <summary>
    /// #126/#127: a debt repayment / goal saving item of the month — the contributions made in the month plus what is still
    /// distributed to its funds (capacity-limited), in the plan currency by Latest; unknown (no rate) — RateMissing, never 0.
    /// </summary>
    private static FinancialPlanExpandedItem FundBudget(FinancialPlanEntryView entry, string name, DateOnly month, FinancialPlanResult result)
    {
        var budget = result.FundBudgets.FirstOrDefault(b => b.EntryId == entry.SourceId && b.Month == month);
        var label = entry.Kind == FinancialPlanEntryKind.DebtRepayment && name.Length == 0 ? "Погашение долгов" : name;
        if (budget is null)
        {
            return new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, label, "Reserve", null, "Unavailable", "Нет расчёта");
        }

        return budget.ForecastConverted is { } forecast
            ? new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, label, "Reserve", forecast, "Ok", null)
            : new FinancialPlanExpandedItem(entry.Kind, entry.SourceId, label, "Reserve", null, "RateMissing", "Нет курса");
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

/// <summary>
/// Release blocker #98 (ADR-0020 §2 «Бюджет — лимит, не дополнительный платёж»; ADR-0025): which limit of a month a planned
/// transaction or a loan payment is inside of. A limit — an everyday assignment or a budget category link of the month with a
/// known amount (Ok or Conflict) — covers the operation types of the assignment (<see cref="PlanAssignmentResult.OperationTypeIds"/>);
/// a planned transaction is inside it by its operation type, a loan by its expense type (R1b). The first such limit of the month
/// (entry order) wins. Pure.
/// </summary>
public static class SavedPlanLimitAttribution
{
    /// <summary>Directions that are assignments of the month (Unknown is neither income nor an assignment).</summary>
    public static bool IsAssignment(string direction) => direction is "Expense" or "Reserve" or "Limit";

    /// <summary>The limits of a month with their operation types.</summary>
    public static IReadOnlyList<(FinancialPlanItemRef Ref, IReadOnlySet<OperationTypeId> Types)> Caps(
        DateOnly month, IEnumerable<FinancialPlanExpandedItem> items, IReadOnlyList<PlanAssignmentResult> assignments) =>
        items
            .Where(i => i.Direction == "Limit" && i.Amount is not null && i.Status is "Ok" or "Conflict")
            .Select(i => (
                Ref: new FinancialPlanItemRef(i.Kind, i.SourceId),
                Types: (IReadOnlySet<OperationTypeId>)(assignments.FirstOrDefault(a => a.Month == month && a.SourceId == i.SourceId)?.OperationTypeIds
                                                        ?? []).ToHashSet()))
            .Where(c => c.Types.Count > 0)
            .ToList();

    /// <summary>The operation type a planned transaction or loan is attributed by; null — none (not a planned expense or unmapped loan).</summary>
    public static OperationTypeId? TypeOf(FinancialPlanEntryKind kind, Guid sourceId, FinancialPlanResult result) => kind switch
    {
        FinancialPlanEntryKind.PlannedTransaction => result.Scheduled.Items
            .FirstOrDefault(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence && i.PlannedTransactionId?.Value == sourceId
                                 && i.Direction == PlanDirection.Expense)?.OperationTypeId,
        FinancialPlanEntryKind.Loan => result.LoanExpenseTypes.TryGetValue(new LoanId(sourceId), out var type) ? type : null,
        _ => null,
    };

    /// <summary>The limit a planned transaction / loan of the month is inside of, or null.</summary>
    public static FinancialPlanItemRef? CapOf(
        FinancialPlanEntryKind kind, Guid sourceId, IReadOnlyList<(FinancialPlanItemRef Ref, IReadOnlySet<OperationTypeId> Types)> caps, FinancialPlanResult result) =>
        TypeOf(kind, sourceId, result) is { } type ? caps.Where(c => c.Types.Contains(type)).Select(c => c.Ref).FirstOrDefault() : null;

    /// <summary>
    /// Marks the expense items of a month inside a limit and assigns each limit max(cap, the scheduled amounts inside it).
    /// Only valued items of the scope are inside (an unknown amount keeps the month unknown anyway).
    /// </summary>
    public static List<FinancialPlanExpandedItem> Apply(
        DateOnly month, IReadOnlyList<FinancialPlanExpandedItem> items, IReadOnlyList<PlanAssignmentResult> assignments, FinancialPlanResult result)
    {
        var caps = Caps(month, items, assignments);
        if (caps.Count == 0)
        {
            return items.ToList();
        }

        var inside = new Dictionary<FinancialPlanItemRef, decimal>();
        var mapped = new List<FinancialPlanExpandedItem>(items.Count);
        foreach (var item in items)
        {
            if (item.Kind is FinancialPlanEntryKind.PlannedTransaction or FinancialPlanEntryKind.Loan
                && item.Direction == "Expense" && item.Status == "Ok" && item.Amount is { } amount
                && CapOf(item.Kind, item.SourceId, caps, result) is { } cap)
            {
                inside[cap] = inside.GetValueOrDefault(cap) + amount;
                mapped.Add(item with { IncludedIn = cap });
                continue;
            }

            mapped.Add(item);
        }

        for (var i = 0; i < mapped.Count; i++)
        {
            var item = mapped[i];
            if (item.Direction == "Limit" && item.Amount is { } limit && inside.TryGetValue(new FinancialPlanItemRef(item.Kind, item.SourceId), out var scheduled))
            {
                mapped[i] = item with { Amount = Math.Max(limit, scheduled) };
            }
        }

        return mapped;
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

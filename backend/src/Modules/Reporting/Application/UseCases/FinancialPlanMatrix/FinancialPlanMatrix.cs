using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

// ---- Model of GET /reporting/financial-plans/{id}/matrix (FinancialPlanMatrix in docs/api/openapi.yaml, R5) ----

/// <summary>
/// The amounts of a cell of the matrix in the plan currency (R5, ADR-0020 §5–6), kept apart: <see cref="Baseline"/> — of the
/// approved revision (frozen at approval); <see cref="Planned"/> — the working plan on the current data (rolling); <see cref="Actual"/> —
/// the fact; <see cref="Remaining"/> = Planned − Actual (negative — overrun); <see cref="Forecast"/> — the rolling forecast of
/// the month: the fact plus what is still expected (a closed month — the fact only); <see cref="Deviation"/> = Forecast − Baseline.
/// Null — unknown (no rate, no revision, a source not in the plan of that month), never 0.
/// </summary>
public sealed record MatrixAmounts(
    decimal? Baseline, decimal? Planned, decimal? Actual, decimal? Remaining, decimal? Forecast, decimal? Deviation)
{
    public static MatrixAmounts Of(decimal? baseline, decimal? planned, decimal? actual, decimal? forecast) => new(
        baseline, planned, actual,
        planned is { } p && actual is { } a ? p - a : null,
        forecast,
        forecast is { } f && baseline is { } b ? f - b : null);
}

/// <summary>Balances of the scope at a point (null — unknown: a historical reserve has no history, ADR-0017 §7).</summary>
public sealed record MatrixBalance(decimal? Cash, decimal? Reserved, decimal? Free);

/// <summary>
/// A drill-down line of an item: <c>Scheduled</c> (a planned occurrence / loan payment by its effective date), <c>Execution</c>
/// (an operation or an executed contribution), <c>Forecast</c> (a still expected movement or contribution by its projection
/// date), <c>Limit</c>/<c>Planned</c>/<c>Estimate</c> (of an assignment). Amounts in the plan currency.
/// </summary>
public sealed record MatrixDetail(string Type, DateOnly? Date, decimal? Amount, string? Status, Guid? OperationId);

/// <summary>
/// A plan entry in a month: its source (kind + id, ADR-0020 §5 — the API names the source), name, direction, the amounts and
/// their state. <see cref="Status"/> — of the working plan (Ok, Unavailable, RateMissing, OutsideScope, NoBudget, Conflict,
/// NotForecast) or <c>NotInPlan</c> — only in the baseline (removed or excluded later).
/// </summary>
public sealed record MatrixItem(
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string Name,
    string Direction,
    MatrixAmounts Amounts,
    string Status,
    string? Reason,
    IReadOnlyList<MatrixDetail> Details)
{
    /// <summary>
    /// Release blocker #98: the limit of the month this planned transaction / loan is inside of (its operation type is one of the
    /// limit's): the item shows its own amounts, but they are already part of the limit's row and do not add to the month sums.
    /// </summary>
    public FinancialPlanItemRef? IncludedIn { get; init; }
}

/// <summary>
/// A month of the matrix. Opening/closing balances come from the shared projection (the closing of a month is the opening of
/// the next one; reserved separately); income and assigned are the sums of the plan items (Income vs Expense/Reserve/Limit);
/// unallocated = income − assigned of the plan (baseline and working), not cash or free; fact income/expense — every
/// operation of the scope in the month (Latest basis), planned or not. Cash gap: the lowest cash/free of the month and the first
/// day below zero; deficit = max(0, −lowest free) of a current or future month; reserve shortfall — the uncovered part of the
/// planned contributions.
/// </summary>
public sealed record MatrixMonth(
    DateOnly Month,
    PlanTimeframe Timeframe,
    bool Closed,
    MatrixBalance Opening,
    MatrixBalance Closing,
    MatrixAmounts Income,
    MatrixAmounts Assigned,
    decimal? UnallocatedBaseline,
    decimal? Unallocated,
    decimal FactIncome,
    decimal FactExpense,
    PlanDatedAmount MinCash,
    PlanDatedAmount MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    decimal? Deficit,
    decimal ReserveShortfall,
    PlanCoverageStatus CoverageStatus,
    IReadOnlyList<string> CoverageReasons,
    IReadOnlyList<MatrixItem> Items);

/// <summary>Totals of the period: sums of the months (null when a month is unknown), first opening and last closing.</summary>
public sealed record MatrixTotals(
    MatrixAmounts Income,
    MatrixAmounts Assigned,
    decimal? UnallocatedBaseline,
    decimal? Unallocated,
    decimal FactIncome,
    decimal FactExpense,
    MatrixBalance Opening,
    MatrixBalance Closing,
    PlanDatedAmount MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    decimal? Deficit,
    decimal ReserveShortfall);

/// <summary>The approved revision used as the baseline.</summary>
public sealed record MatrixBaseline(int Number, DateTimeOffset ApprovedAt, DateOnly AsOf, DateOnly RatesAsOfDate);

/// <summary>Status of the reconciliation with the main page (ADR-0020 §3, issue #81; #114, ADR-0025 §3).</summary>
public enum MatrixMainPageStatus
{
    /// <summary>
    /// The plan is applicable (Applied) in the month of asOf in SpendableIncluded, same currency and asOf: the main page is
    /// calculated with it, the numbers must be equal.
    /// </summary>
    Comparable,

    /// <summary>The plan does not cover the month of asOf.</summary>
    MonthNotCovered,

    /// <summary>The main page has no primary wallet (setup needed).</summary>
    NoPrimaryWallet,

    /// <summary>The plan scope is not SpendableIncluded.</summary>
    ScopeMismatch,

    /// <summary>The plan currency is not the display currency of the primary wallet.</summary>
    CurrencyMismatch,

    /// <summary>Open plans of SpendableIncluded overlap in the month of asOf (legacy): the main page applies none of them.</summary>
    Conflict,

    /// <summary>The plan is archived: the main page is calculated without it.</summary>
    Archived,
}

/// <summary>
/// «Свободно на конец месяца» of the matrix (closing free of the month of asOf) next to the main page's freeEnd and the rest for
/// life («Доступно до конца месяца», a separate metric) of the main page. <see cref="Matches"/> — only when comparable.
/// </summary>
public sealed record MatrixMainPage(
    MatrixMainPageStatus Status,
    DateOnly? Month,
    decimal? MatrixFreeEnd,
    decimal? FreeEnd,
    decimal? AvailableToMonthEnd,
    CurrencyId? CurrencyId,
    bool? Matches,
    string? Reason);

/// <summary>The plan/fact matrix of a saved plan (R5): every month of its period, the totals and the reconciliation with the main page.</summary>
public sealed record FinancialPlanMatrix(
    Guid PlanId,
    string Name,
    string Status,
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    CurrencyId CurrencyId,
    FinancialPlanScopeKind Scope,
    DateOnly RatesAsOfDate,
    string RateSource,
    MatrixBaseline? Baseline,
    PlanCoverageStatus CoverageStatus,
    IReadOnlyList<string> CoverageReasons,
    IReadOnlyList<MatrixMonth> Months,
    MatrixTotals Totals,
    MatrixMainPage MainPage);

/// <summary>An executed fund contribution valued in the plan currency (null — no rate).</summary>
public sealed record MatrixFundFact(Guid FundId, DateOnly Date, decimal? Amount);

/// <summary>
/// An execution record of a fund contribution of the plan scope (#115, ADR-0025 §2): the key (<c>scheduleId:revision:date</c>),
/// the account currency amounts (planned — null for Surplus; executed) and the same in the plan currency (null — no rate), and
/// whether the rest of the occurrence was cancelled.
/// </summary>
public sealed record MatrixFundRecord(
    Guid FundId,
    Guid ScheduleId,
    string Key,
    DateOnly OriginalDate,
    CurrencyId CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    decimal? Planned,
    decimal? Executed,
    bool RemainderCancelled);

/// <summary>
/// The main page numbers for the reconciliation: null <see cref="Daily"/> with <see cref="PrimaryWalletMissing"/> — no primary
/// wallet; null both — the plan does not cover the month of asOf (the main page was not read).
/// </summary>
public sealed record MatrixDailyInput(DailyFinanceResult? Daily, bool PrimaryWalletMissing);

/// <summary>
/// Pure builder of the plan/fact matrix (R5, ADR-0020 §5–6) over one calculated projection of the plan period with the plan's own
/// assignments (<see cref="FinancialPlanResult"/>), its rolling expansion (<see cref="FinancialPlanExpansionService.Map"/>) and the
/// baseline revision. No second formula of balances: opening/closing, lowest balances and the cash gap are those of the
/// projection months; items read the schedule, the facts, the forecast movements, the planned reserves and the assignments of the
/// same result.
/// </summary>
public static class FinancialPlanMatrixBuilder
{
    public static FinancialPlanMatrix Build(
        FinancialPlanDefinitionView plan,
        FinancialPlanResult result,
        FinancialPlanBaselineView? baseline,
        IReadOnlyList<MatrixFundFact> fundFacts,
        MatrixDailyInput? daily)
    {
        var asOf = result.AsOf;
        var rolling = FinancialPlanExpansionService.Map(plan, result, fundFacts);
        var assignments = result.AppliedPlans.FirstOrDefault(p => p.PlanId == plan.Id)?.Items ?? [];
        var months = new List<MatrixMonth>();
        var reasons = new List<string>(rolling.CoverageReasons);
        foreach (var month in rolling.Months)
        {
            var monthEnd = month.Month.AddMonths(1).AddDays(-1);
            var closed = month.Closed;
            var baselineMonth = baseline?.Expansion.Months.FirstOrDefault(m => m.Month == month.Month);
            var caps = SavedPlanLimitAttribution.Caps(month.Month, month.Items, assignments);

            // The rows of the month: the working plan, then the sources only in the baseline (removed or excluded later) — they
            // stay visible: the baseline is never rewritten. A working row of an unknown direction (deleted source) keeps the
            // direction of the baseline (#98: the baseline keeps its original meaning).
            var rows = new List<(FinancialPlanExpandedItem Item, FinancialPlanExpandedItem? Baseline, bool NotInPlan, FinancialPlanItemRef? IncludedIn)>();
            foreach (var item in month.Items)
            {
                var baselineItem = baselineMonth?.Items.FirstOrDefault(b => b.Kind == item.Kind && b.SourceId == item.SourceId);
                var row = item.Direction == FinancialPlanExpansionService.UnknownDirection && baselineItem is { Direction: var known }
                                                                                            && known != FinancialPlanExpansionService.UnknownDirection
                    ? item with { Direction = known }
                    : item;
                rows.Add((row, baselineItem, false, item.IncludedIn));
            }

            foreach (var removed in baselineMonth?.Items.Where(b => month.Items.All(i => i.Kind != b.Kind || i.SourceId != b.SourceId)) ?? [])
            {
                // #98: a removed planned transaction / loan of a limit type stays inside the limit of the working month, so its
                // still expected rest (in the limit's planned expenses) is not counted twice.
                var cap = removed.Direction == "Expense" ? SavedPlanLimitAttribution.CapOf(removed.Kind, removed.SourceId, caps, result) : null;
                rows.Add((removed, removed, true, cap));
            }

            // #98: every operation once — an operation linked to a planned transaction / loan row of the month belongs to that row;
            // a limit counts the operations of its types except those of rows outside it, plus those of rows inside it.
            var owners = new Dictionary<OperationId, (PlanActualItem Fact, FinancialPlanItemRef? IncludedIn)>();
            foreach (var row in rows.Where(r => r.Item.Kind is FinancialPlanEntryKind.PlannedTransaction or FinancialPlanEntryKind.Loan))
            {
                var loan = row.Item.Kind == FinancialPlanEntryKind.Loan;
                foreach (var fact in result.Actual.Where(a => (loan ? a.LoanId?.Value : a.PlannedTransactionId?.Value) == row.Item.SourceId
                                                              && a.OperationDate >= month.Month && a.OperationDate <= monthEnd))
                {
                    owners.TryAdd(fact.OperationId, (fact, row.IncludedIn));
                }
            }

            var items = new List<MatrixItem>();
            // Items whose amounts are absent on purpose (a source not assigned in this month): they add nothing to the sums,
            // while any other unknown measured amount makes the sum unknown (review of PR #91).
            var absent = new HashSet<MatrixItem>(ReferenceEqualityComparer.Instance);
            foreach (var (item, baselineItem, notInPlan, includedIn) in rows)
            {
                var (actual, expected, details, notAssigned) = Measure(
                    item.Kind, item.SourceId, month.Month, monthEnd, closed, result, assignments, fundFacts, owners);
                var forecast = closed ? actual : actual is { } a && expected is { } e ? a + e : null;
                var matrixItem = new MatrixItem(
                    item.Kind, item.SourceId, item.Name, item.Direction,
                    MatrixAmounts.Of(baselineItem?.Amount, notInPlan ? null : item.Amount, actual, forecast),
                    notInPlan ? "NotInPlan" : item.Status, notInPlan ? "Нет в рабочем плане месяца" : item.Reason, details)
                {
                    IncludedIn = includedIn,
                };
                items.Add(matrixItem);
                if (notAssigned)
                {
                    absent.Add(matrixItem);
                }
            }

            var projected = result.Months.FirstOrDefault(m => m.From <= month.Month && m.To >= month.Month);
            months.Add(BuildMonth(month, closed, projected, items, baselineMonth, absent));
        }

        foreach (var reason in months.SelectMany(m => m.CoverageReasons))
        {
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        var totals = Totals(months);
        var matrixBaseline = baseline is null
            ? null
            : new MatrixBaseline(baseline.Number, baseline.ApprovedAt, baseline.AsOf, baseline.Expansion.RatesAsOfDate);
        return new FinancialPlanMatrix(
            plan.Id, plan.Name, plan.Status, asOf, plan.From, plan.To, plan.CurrencyId, plan.Scope,
            result.LatestRatesAsOfDate, result.RateSource, matrixBaseline,
            reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reasons,
            months, totals, MainPage(plan, asOf, months, daily));
    }

    /// <summary>
    /// The fact of a source in the month and what is still expected of it (null — unknown, no rate), with the drill-down lines.
    /// Planned transaction / loan: the operations linked to it (operation date in the month) and its forecast movements of the scope
    /// (projection date in the month; an overdue rest is carried to asOf once). Fund: its executed contributions (occurrence date)
    /// and planned contributions. Everyday / budget link (#98): the fact of its types without the operations of the planned
    /// transactions / loans outside it and with those of the ones inside it (<paramref name="owners"/>); still expected — the planned
    /// expenses of its types and its residual estimate, i.e. the limit with what is inside it.
    /// </summary>
    private static (decimal? Actual, decimal? Expected, IReadOnlyList<MatrixDetail> Details, bool NotAssigned) Measure(
        FinancialPlanEntryKind kind,
        Guid sourceId,
        DateOnly monthStart,
        DateOnly monthEnd,
        bool closed,
        FinancialPlanResult result,
        IReadOnlyList<PlanAssignmentResult> assignments,
        IReadOnlyList<MatrixFundFact> fundFacts,
        IReadOnlyDictionary<OperationId, (PlanActualItem Fact, FinancialPlanItemRef? IncludedIn)> owners)
    {
        bool InMonth(DateOnly? date) => date is { } d && d >= monthStart && d <= monthEnd;
        var details = new List<MatrixDetail>();
        switch (kind)
        {
            case FinancialPlanEntryKind.PlannedTransaction:
            case FinancialPlanEntryKind.Loan:
            {
                var loan = kind == FinancialPlanEntryKind.Loan;
                bool Matches(PlannedTransactionId? planId, LoanId? loanId) =>
                    loan ? loanId?.Value == sourceId : planId?.Value == sourceId;

                foreach (var scheduled in result.Scheduled.Items.Where(i =>
                             i.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                             && Matches(i.PlannedTransactionId, i.LoanId) && InMonth(i.EffectiveDate)
                             && i.ScopeMembership == PlanScopeMembership.InScope))
                {
                    details.Add(new MatrixDetail("Scheduled", scheduled.EffectiveDate, scheduled.Assigned.ConvertedAmount, scheduled.Status.ToString(), null));
                }

                decimal? actual = 0m;
                foreach (var fact in result.Actual.Where(a => Matches(a.PlannedTransactionId, a.LoanId) && InMonth(a.OperationDate)))
                {
                    details.Add(new MatrixDetail("Execution", fact.OperationDate, fact.Amount.ConvertedAmount, null, fact.OperationId.Value));
                    actual = actual is { } sum && fact.Amount.ConvertedAmount is { } value ? sum + value : null;
                }

                decimal? expected = 0m;
                if (!closed)
                {
                    foreach (var movement in result.Forecast.Movements.Where(m =>
                                 m.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                                 && Matches(m.PlannedTransactionId, m.LoanId) && InMonth(m.ProjectionDate)
                                 && m.ScopeMembership == PlanScopeMembership.InScope))
                    {
                        details.Add(new MatrixDetail("Forecast", movement.ProjectionDate, movement.Amount.ConvertedAmount, movement.IsOverdue ? "Overdue" : null, null));
                        expected = expected is { } sum && movement.Amount.ConvertedAmount is { } value ? sum + value : null;
                    }

                    // Review of PR #106: a payment without a rate is left out of the forecast movements, so it would add 0 —
                    // what is still expected of it in this month is unknown, not free.
                    if (result.Scheduled.Items.Any(i =>
                            i.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                            && Matches(i.PlannedTransactionId, i.LoanId) && InMonth(i.ProjectionDate)
                            && i.ScopeMembership == PlanScopeMembership.InScope
                            && !i.IsValued && i.Remaining.Amount > 0m))
                    {
                        expected = null;
                    }
                }

                return (actual, expected, details, false);
            }

            case FinancialPlanEntryKind.Fund:
            {
                decimal? actual = 0m;
                foreach (var fact in fundFacts.Where(f => f.FundId == sourceId && InMonth(f.Date)))
                {
                    details.Add(new MatrixDetail("Execution", fact.Date, fact.Amount, null, null));
                    actual = actual is { } sum && fact.Amount is { } value ? sum + value : null;
                }

                decimal? expected = 0m;
                if (!closed)
                {
                    foreach (var reserve in result.Reserves.PlannedReserves.Where(r => r.FundId.Value == sourceId && InMonth(r.Date)))
                    {
                        details.Add(new MatrixDetail("Forecast", reserve.Date, reserve.Amount.ConvertedAmount, reserve.Status.ToString(), null));
                        expected = expected is { } sum && reserve.Amount.ConvertedAmount is { } value ? sum + value : null;
                    }
                }

                return (actual, expected, details, false);
            }

            default:
            {
                var assignment = assignments.FirstOrDefault(a => a.Month == monthStart && a.SourceId == sourceId);
                if (assignment is null)
                {
                    return (null, null, details, true);
                }

                details.Add(new MatrixDetail("Limit", null, assignment.Limit, assignment.Status.ToString(), null));
                if (assignment.Planned is { } planned)
                {
                    details.Add(new MatrixDetail("Planned", null, planned, null, null));
                }

                if (assignment.Estimate is { } estimate)
                {
                    details.Add(new MatrixDetail("Estimate", null, estimate, null, null));
                }

                // Every operation once: the operations of the rows inside this limit whose type is not one of its own are added,
                // the operations of its types owned by rows outside it are left to those rows.
                var self = new FinancialPlanItemRef(kind, sourceId);
                var types = assignment.OperationTypeIds.ToHashSet();
                decimal? actual = assignment.Actual;
                foreach (var (fact, includedIn) in owners.Values.Where(o => o.Fact.Kind == PlanDirection.Expense))
                {
                    var ofType = fact.OperationTypeId is { } t && types.Contains(t);
                    var inside = includedIn == self;
                    if (inside == ofType)
                    {
                        continue;
                    }

                    actual = actual is { } sum && fact.Amount.ConvertedAmount is { } value ? inside ? sum + value : sum - value : null;
                }

                return assignment.Status switch
                {
                    PlanAssignmentStatus.NoBudget => (0m, 0m, details, false),
                    PlanAssignmentStatus.RateMissing => (actual, null, details, false),
                    // What is still expected of a limit (#98): the planned expenses of its types — the items inside it are part of
                    // the limit and do not add to the month — and the residual estimate above them.
                    _ => (actual, closed ? 0m : (assignment.Planned ?? 0m) + (assignment.Estimate ?? 0m), details, false),
                };
            }
        }
    }

    private static MatrixMonth BuildMonth(
        FinancialPlanExpandedMonth month,
        bool closed,
        PlanMonth? projected,
        IReadOnlyList<MatrixItem> items,
        FinancialPlanExpandedMonth? baselineMonth,
        IReadOnlySet<MatrixItem> absent)
    {
        decimal? Sum(IEnumerable<MatrixItem> source, Func<MatrixAmounts, decimal?> pick)
        {
            decimal total = 0m;
            foreach (var item in source.Where(i => i.IncludedIn is null))
            {
                // Items inside a limit (#98) are part of the limit's row. Unavailable / outside the scope / without a budget / in conflict / not assigned in the month contribute nothing;
                // any other unknown amount (no rate — whatever the status of the working plan, e.g. a closed month or a fund
                // that is not forecast) makes the sum unknown.
                if (pick(item.Amounts) is { } value)
                {
                    total += value;
                }
                else if (!absent.Contains(item) && item.Status is not ("Unavailable" or "OutsideScope" or "NoBudget" or "Conflict"))
                {
                    return null;
                }
            }

            return total;
        }

        MatrixAmounts Group(IEnumerable<MatrixItem> source, decimal? baseline, decimal? planned)
        {
            var list = source.ToList();
            return MatrixAmounts.Of(baseline, planned, Sum(list, a => a.Actual), Sum(list, a => a.Forecast));
        }

        var income = Group(items.Where(i => i.Direction == "Income"), baselineMonth?.Income, month.Income);
        var assigned = Group(items.Where(i => SavedPlanLimitAttribution.IsAssignment(i.Direction)), baselineMonth?.Assigned, month.Assigned);

        var balances = projected?.Totals.Balances;
        var reasons = new List<string>();
        var status = PlanCoverageStatus.Complete;
        foreach (var coverage in projected?.Totals.Coverage ?? [])
        {
            if (coverage.Metric is PlanMetric.Reconciliation or PlanMetric.ActualHistorical or PlanMetric.Schedule)
            {
                continue;
            }

            if (coverage.Status != PlanCoverageStatus.Complete)
            {
                status = PlanCoverageStatus.Partial;
                reasons.AddRange(coverage.Reasons.Where(r => !reasons.Contains(r)));
            }
        }

        foreach (var item in items.Where(i => i.Status is "RateMissing" or "Unavailable"
                                              || i.Direction == FinancialPlanExpansionService.UnknownDirection))
        {
            status = PlanCoverageStatus.Partial;
            var reason = $"«{item.Name}»: {(item.Direction == FinancialPlanExpansionService.UnknownDirection && item.Reason is null ? "направление неизвестно" : item.Reason)}";
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        var minFree = balances?.MinFree ?? new PlanDatedAmount(null, null);
        decimal? deficit = closed || minFree.Amount is not { } lowest ? null : Math.Max(0m, -lowest);
        return new MatrixMonth(
            month.Month,
            projected?.Timeframe ?? (closed ? PlanTimeframe.Past : PlanTimeframe.Future),
            closed,
            new MatrixBalance(balances?.CashStart, balances?.ReservedStart, balances?.FreeStart),
            new MatrixBalance(balances?.CashEnd, balances?.ReservedEnd, balances?.FreeEnd),
            income,
            assigned,
            baselineMonth?.Unallocated,
            month.Unallocated,
            projected?.Totals.Actual.Income ?? 0m,
            projected?.Totals.Actual.Expense ?? 0m,
            balances?.MinCash ?? new PlanDatedAmount(null, null),
            minFree,
            balances?.FirstNegativeCashDate,
            balances?.FirstNegativeFreeDate,
            deficit,
            closed ? 0m : projected?.Totals.Forecast.PlannedReserveShortfall ?? 0m,
            status,
            reasons,
            items);
    }

    private static MatrixTotals Totals(IReadOnlyList<MatrixMonth> months)
    {
        decimal? Sum(Func<MatrixMonth, decimal?> pick)
        {
            decimal total = 0m;
            foreach (var month in months)
            {
                if (pick(month) is not { } value)
                {
                    return null;
                }

                total += value;
            }

            return total;
        }

        MatrixAmounts Amounts(Func<MatrixMonth, MatrixAmounts> group) => MatrixAmounts.Of(
            Sum(m => group(m).Baseline), Sum(m => group(m).Planned), Sum(m => group(m).Actual), Sum(m => group(m).Forecast));

        var open = months.Where(m => m.MinFree.Amount is not null).ToList();
        var lowest = open.Count == 0 ? null : open.MinBy(m => m.MinFree.Amount!.Value);
        var deficits = months.Where(m => m.Deficit is not null).ToList();
        return new MatrixTotals(
            Amounts(m => m.Income),
            Amounts(m => m.Assigned),
            Sum(m => m.UnallocatedBaseline),
            Sum(m => m.Unallocated),
            months.Sum(m => m.FactIncome),
            months.Sum(m => m.FactExpense),
            months.Count > 0 ? months[0].Opening : new MatrixBalance(null, null, null),
            months.Count > 0 ? months[^1].Closing : new MatrixBalance(null, null, null),
            lowest?.MinFree ?? new PlanDatedAmount(null, null),
            months.Select(m => m.FirstNegativeCashDate).FirstOrDefault(d => d is not null),
            months.Select(m => m.FirstNegativeFreeDate).FirstOrDefault(d => d is not null),
            deficits.Count == 0 ? null : deficits.Max(m => m.Deficit),
            months.Sum(m => m.ReserveShortfall));
    }

    private static MatrixMainPage MainPage(FinancialPlanDefinitionView plan, DateOnly asOf, IReadOnlyList<MatrixMonth> months, MatrixDailyInput? daily)
    {
        var month = new DateOnly(asOf.Year, asOf.Month, 1);
        var current = months.FirstOrDefault(m => m.Month == month);
        if (current is null || daily is null)
        {
            return new MatrixMainPage(MatrixMainPageStatus.MonthNotCovered, null, null, null, null, null, null, "План не охватывает текущий месяц");
        }

        if (daily.Daily is not { } main)
        {
            return new MatrixMainPage(MatrixMainPageStatus.NoPrimaryWallet, month, current.Closing.Free, null, null, null, null, "Нет основного кошелька");
        }

        // #114: comparable only when the main page applies this very plan in the month of asOf (applicability, not a status).
        var (status, reason) = plan.Status == "Archived"
            ? (MatrixMainPageStatus.Archived, "План в архиве — главная считает без него")
            : plan.Scope != FinancialPlanScopeKind.SpendableIncluded
                ? (MatrixMainPageStatus.ScopeMismatch, "Область плана — весь баланс, главная считает доступные счета")
                : plan.CurrencyId != main.CurrencyId
                    ? (MatrixMainPageStatus.CurrencyMismatch, "Валюта плана отличается от валюты главной")
                    : main.AssignedBudget.Status == DailyAssignedBudgetStatus.Conflict
                        ? (MatrixMainPageStatus.Conflict, main.AssignedBudget.Reasons.FirstOrDefault() ?? "Пересекаются планы — главная считает без них")
                        : main.AssignedBudget.PlanId != plan.Id
                            ? (MatrixMainPageStatus.Conflict, "Главная считает без этого плана")
                            : (MatrixMainPageStatus.Comparable, (string?)null);
        return new MatrixMainPage(
            status, month, current.Closing.Free, main.FreeEnd, main.AvailableToMonthEnd, main.CurrencyId,
            status == MatrixMainPageStatus.Comparable ? current.Closing.Free == main.FreeEnd : null, reason);
    }
}

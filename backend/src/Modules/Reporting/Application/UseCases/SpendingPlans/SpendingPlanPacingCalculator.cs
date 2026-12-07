using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Computed status of a spending plan (ADR-0019 §8).</summary>
public enum SpendingPlanPacingStatus
{
    Future,
    Active,
    Completed,
}

/// <summary>State of a day of the plan relative to asOf (ADR-0019 §6).</summary>
public enum SpendingPlanDayState
{
    Completed,
    Current,
    Future,
}

/// <summary>A day of the plan (contract SpendingPlanDay); actual values are null for a Future day.</summary>
public sealed record SpendingPlanDayResult(
    DateOnly Date,
    int Index,
    SpendingPlanDayState State,
    decimal Plan,
    decimal PlannedCumulative,
    decimal? Actual,
    decimal? ActualCumulative,
    decimal? DailyDeviation,
    decimal? CumulativeDeviation,
    decimal? DynamicLimit,
    bool Partial);

/// <summary>A fact left out of the totals for a missing rate (contract SpendingPlanExclusion): its source amount, never zero.</summary>
public sealed record SpendingPlanExclusionResult(OperationId OperationId, DateOnly Date, decimal Amount, CurrencyId CurrencyId, string Reason);

/// <summary>Totals of a plan as of asOf (contract SpendingPlanSummary, without the scope).</summary>
public sealed record SpendingPlanPacingSummary(
    SpendingPlanPacingStatus Status,
    int DaysTotal,
    int DaysCompleted,
    int DaysLeft,
    decimal DailyLimit,
    decimal Spent,
    decimal Remaining,
    decimal Deficit,
    decimal PlannedToDate,
    decimal DeviationToDate,
    decimal? DynamicLimit,
    decimal? TodayAverageLimit,
    decimal? TodaySpent,
    bool Partial);

public sealed record SpendingPlanPacingResult(
    SpendingPlanParameters Plan,
    SpendingPlanPacingSummary Summary,
    IReadOnlyList<SpendingPlanDayResult> Days,
    IReadOnlyList<SpendingPlanExclusionResult> Exclusions);

/// <summary>
/// Pure calculator of a spending plan (ADR-0019 §4–§6): everything is computed on read from the ledger, the current type
/// tree and the rates — nothing is stored. <c>asOf</c> is an argument, never the clock. Money is decimal without rounding
/// (ADR-0005); every cumulative value is computed from the unrounded L = B/N.
/// <list type="bullet">
/// <item>Counted: non-deleted transactions of Kind = Expense with OperationDate in [StartDate, min(EndDate, FinishedOn, asOf)],
/// matching the wallet scope (the wallet of the primary posting — a spill stays inside one wallet, ADR-0012 §2) and the type
/// scope (each selected node with all its descendants by the current tree). Each transaction once, by OperationId, with the
/// transaction amount (not the postings).</item>
/// <item>A fact in another currency is valued at the historical rate of its date; without a rate it goes to the exclusions
/// with its source amount and the day and the plan become partial — it is never counted as zero.</item>
/// </list>
/// </summary>
public static class SpendingPlanPacingCalculator
{
    public static SpendingPlanPacingStatus StatusOf(SpendingPlanParameters plan, DateOnly asOf) =>
        plan.FinishedOn is not null || plan.EndDate < asOf
            ? SpendingPlanPacingStatus.Completed
            : plan.StartDate > asOf ? SpendingPlanPacingStatus.Future : SpendingPlanPacingStatus.Active;

    /// <summary>Last day of the facts window, or null when the plan has none yet (a future plan).</summary>
    public static DateOnly? FactsTo(SpendingPlanParameters plan, DateOnly asOf)
    {
        var to = Min(LastShownDay(plan), asOf);
        return to < plan.StartDate ? null : to;
    }

    /// <summary>
    /// The fact windows [StartDate, FactsTo] of the plans merged into disjoint ascending intervals (overlapping or adjacent
    /// windows join), so the ledger is read only for the covered days, not for the whole span between distant plans (R3).
    /// </summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> FactWindows(IEnumerable<SpendingPlanParameters> plans, DateOnly asOf)
    {
        var merged = new List<(DateOnly From, DateOnly To)>();
        var windows = plans
            .Select(p => (From: p.StartDate, To: FactsTo(p, asOf)))
            .Where(w => w.To is not null)
            .Select(w => (w.From, To: w.To!.Value))
            .OrderBy(w => w.From);
        foreach (var window in windows)
        {
            if (merged.Count > 0 && window.From.DayNumber <= merged[^1].To.DayNumber + 1)
            {
                var last = merged[^1];
                merged[^1] = (last.From, window.To > last.To ? window.To : last.To);
                continue;
            }

            merged.Add(window);
        }

        return merged;
    }

    /// <summary>The last day shown: FinishedOn for an early finished plan, otherwise EndDate.</summary>
    public static DateOnly LastShownDay(SpendingPlanParameters plan) => plan.FinishedOn is { } finished ? Min(finished, plan.EndDate) : plan.EndDate;

    /// <summary>The selected types with all their descendants by the current tree; empty — every expense.</summary>
    public static HashSet<OperationTypeId> ExpandTypes(IReadOnlyCollection<Guid> selected, IReadOnlyList<OperationTypeTreeNode> tree)
    {
        var result = new HashSet<OperationTypeId>();
        if (selected.Count == 0)
        {
            return result;
        }

        var children = tree.Where(n => n.ParentId is not null).ToLookup(n => n.ParentId!.Value, n => n.Id);
        var queue = new Queue<OperationTypeId>(selected.Select(id => new OperationTypeId(id)));
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!result.Add(id))
            {
                continue;
            }

            foreach (var child in children[id])
            {
                queue.Enqueue(child);
            }
        }

        return result;
    }

    public static SpendingPlanPacingResult Calculate(
        SpendingPlanParameters plan,
        DateOnly asOf,
        IReadOnlyList<OperationFact> ledger,
        IReadOnlyList<OperationTypeTreeNode> tree,
        PlanRateTable rates)
    {
        if (rates.TargetCurrencyId != plan.CurrencyId)
        {
            throw new ArgumentException("The rate table must target the plan currency.", nameof(rates));
        }

        var status = StatusOf(plan, asOf);
        var daysTotal = plan.EndDate.DayNumber - plan.StartDate.DayNumber + 1;
        var b = plan.Amount;
        var limit = b / daysTotal;
        var lastShown = LastShownDay(plan);

        // ---- Facts by day ----
        var spentByDay = new Dictionary<DateOnly, decimal>();
        var partialDays = new HashSet<DateOnly>();
        var exclusions = new List<SpendingPlanExclusionResult>();
        if (FactsTo(plan, asOf) is { } factsTo)
        {
            var wallets = plan.WalletIds.Select(id => new WalletId(id)).ToHashSet();
            var types = ExpandTypes(plan.OperationTypeIds, tree);
            var valuation = new PlanValuation(rates);

            var facts = ledger
                .Where(f => !f.IsDeleted && f.Kind == OperationKind.Expense)
                .Where(f => f.OperationDate >= plan.StartDate && f.OperationDate <= factsTo)
                .Where(f => wallets.Count == 0 || (f.Postings.Count > 0 && wallets.Contains(f.PrimaryPosting.WalletId)))
                .Where(f => types.Count == 0 || (f.OperationTypeId is { } typeId && types.Contains(typeId)))
                .GroupBy(f => f.OperationId)
                .Select(g => g.First())
                .OrderBy(f => f.OperationDate);

            foreach (var fact in facts)
            {
                var value = valuation.Value(fact.Amount, fact.CurrencyId, PlanRateBasis.Historical, fact.OperationDate);
                if (value.ConvertedAmount is { } converted)
                {
                    spentByDay[fact.OperationDate] = spentByDay.GetValueOrDefault(fact.OperationDate) + converted;
                    continue;
                }

                partialDays.Add(fact.OperationDate);
                exclusions.Add(new SpendingPlanExclusionResult(
                    fact.OperationId, fact.OperationDate, fact.Amount, fact.CurrencyId,
                    $"Курс валюты {rates.CodeOf(fact.CurrencyId)} на дату {fact.OperationDate:yyyy-MM-dd} недоступен."));
            }
        }

        // ---- Days ----
        var days = new List<SpendingPlanDayResult>();
        var cumulative = 0m;
        var daysCompleted = 0;
        var spentCompleted = 0m;
        decimal? todaySpent = null;
        // Iterate by day number: date.AddDays(1) after DateOnly.MaxValue (a plan ending 9999-12-31) would throw.
        for (var dayNumber = plan.StartDate.DayNumber; dayNumber <= lastShown.DayNumber; dayNumber++)
        {
            var date = DateOnly.FromDayNumber(dayNumber);
            var k = date.DayNumber - plan.StartDate.DayNumber + 1;
            var planned = k * limit;
            // An early finished plan has no current day: every shown day up to FinishedOn (even FinishedOn = asOf) is
            // completed (ADR-0019 §6, §8).
            var state = date < asOf || (plan.FinishedOn is not null && date <= asOf) ? SpendingPlanDayState.Completed
                : date == asOf ? SpendingPlanDayState.Current
                : SpendingPlanDayState.Future;

            if (state == SpendingPlanDayState.Future)
            {
                days.Add(new SpendingPlanDayResult(date, k, state, limit, planned, null, null, null, null, null, false));
                continue;
            }

            var actual = spentByDay.GetValueOrDefault(date);
            cumulative += actual;
            decimal? dynamicLimit = null;
            if (state == SpendingPlanDayState.Completed)
            {
                daysCompleted = k;
                spentCompleted = cumulative;
                dynamicLimit = daysTotal - k == 0 ? null : (b - cumulative) / (daysTotal - k);
            }
            else
            {
                todaySpent = actual;
            }

            days.Add(new SpendingPlanDayResult(
                date, k, state, limit, planned, actual, cumulative, limit - actual, planned - cumulative, dynamicLimit,
                partialDays.Contains(date)));
        }

        // ---- Summary ----
        var remaining = b - cumulative;
        var isActive = status == SpendingPlanPacingStatus.Active;
        var daysLeft = status switch
        {
            SpendingPlanPacingStatus.Future => daysTotal,
            SpendingPlanPacingStatus.Active => daysTotal - daysCompleted,
            _ => 0,
        };
        var summary = new SpendingPlanPacingSummary(
            status,
            daysTotal,
            daysCompleted,
            daysLeft,
            limit,
            cumulative,
            remaining,
            remaining < 0m ? -remaining : 0m,
            daysCompleted * limit,
            daysCompleted * limit - spentCompleted,
            daysCompleted > 0 && daysTotal - daysCompleted > 0 ? (b - spentCompleted) / (daysTotal - daysCompleted) : null,
            isActive ? Math.Max(0m, remaining) / (daysTotal - daysCompleted) : null,
            isActive ? todaySpent ?? 0m : null,
            exclusions.Count > 0);

        return new SpendingPlanPacingResult(plan, summary, days, exclusions);
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}

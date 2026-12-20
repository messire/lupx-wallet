using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Planning.Application;

/// <summary>
/// What triggered a capture (ADR-0024 §5): the startup pass, the daily pass or a post-commit signal of a source.
/// </summary>
public enum FinancialPlanIntentTrigger
{
    Startup,
    Daily,
    Signal,
}

/// <summary>
/// Captures the planned intents of the open months of one plan (ADR-0024 §5, #114 for #115). Sent only by the background
/// capture of Planning (System actor, own scope and transaction per plan); never by a command of the plan or of a source.
/// <paramref name="ExplicitFundIds"/> — the funds whose planning was changed explicitly (their open months are replaced in full).
/// </summary>
public sealed record CaptureFinancialPlanIntentsCommand(Guid PlanId, FinancialPlanIntentTrigger Trigger, IReadOnlyCollection<Guid> ExplicitFundIds)
    : IRequest<int>, ICommand<int>;

/// <summary>
/// Handler: the definition of the plan, the nominal intents of its open months from Reporting (reverse port
/// <see cref="IFinancialPlanExpansion.CaptureIntentsAsync"/>) and the write rules <see cref="FinancialPlanIntentRules"/>. Returns
/// the number of rows written or removed.
/// </summary>
public sealed class CaptureFinancialPlanIntentsCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    IFinancialPlanExpansion expansion,
    IBusinessDateProvider businessDate) : IRequestHandler<CaptureFinancialPlanIntentsCommand, int>
{
    public async Task<int> Handle(CaptureFinancialPlanIntentsCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        if (await repository.GetAsync(new FinancialPlanId(request.PlanId), cancellationToken) is not { } plan
            || plan.PeriodTo < clock.Today)
        {
            return 0;
        }

        var definition = await references.DefinitionAsync(plan, withSources: false, cancellationToken);
        var capture = await expansion.CaptureIntentsAsync(definition, cancellationToken);
        var openFrom = FinancialPlan.MonthStart(clock.Today);
        var existing = await repository.ListIntentsForCaptureAsync(plan.Id, openFrom, cancellationToken);
        var changes = FinancialPlanIntentRules.Apply(
            plan.Id, plan.ResolveAll(), existing, capture, request.ExplicitFundIds.ToHashSet(), clock.Today, clock.UtcNow);
        foreach (var added in changes.Added)
        {
            repository.AddIntent(added);
        }

        foreach (var removed in changes.Removed)
        {
            repository.RemoveIntent(removed);
        }

        if (changes.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return changes.Count;
    }
}

/// <summary>The rows the capture adds, rewrites in place (already tracked) and removes.</summary>
public sealed record FinancialPlanIntentChanges(
    IReadOnlyList<FinancialPlanIntent> Added, int Updated, IReadOnlyList<FinancialPlanIntent> Removed)
{
    public int Count => Added.Count + Updated + Removed.Count;
}

/// <summary>
/// The write rules of the capture (ADR-0024 §5), pure. Only open months (last day ≥ asOf) are written; rows of a closed month are
/// never touched — that is the fixation.
/// <list type="bullet">
/// <item>Planned transaction, loan, budget limit: full replacement of the keys of the month by the current source (a key no longer
/// there → <c>Removed</c>) and the marker <c>*</c>/<c>Captured</c>.</item>
/// <item>Fund with a nominal (Fixed, Deadline, Manual with a reserve plan): with an explicit signal of this fund — full replacement
/// by the current schedule (a key with an execution record is never <c>Removed</c>; a nominal that cannot be computed keeps the
/// previous <c>Known</c>); otherwise only the missing keys are inserted, <c>Known</c> is never rewritten. A nominal that cannot be
/// established is an <c>Unknown</c> row (never a silent 0 under the marker). Marker in both cases.</item>
/// <item>Surplus or Manual without a plan: a single <c>NotApplicable</c> row under the marker key.</item>
/// <item>#139: a fund (no contribution schedule since #139, the capture says <c>NotApplicable</c>) — its keys dated from asOf are
/// deleted, the keys of the passed dates of the month stay; marker <c>Captured</c> while one is left, otherwise <c>NotApplicable</c>.</item>
/// <item>A reference that is no longer in an open month (removed from the plan or excluded in the month): only its rows dated
/// on or after asOf are deleted (review S3/S4, R2); the rows of the passed dates and the marker stay, so the known intent of a
/// passed date (a missed contribution of 100) survives an exclusion and a later inclusion; the matrix reads the intents only of
/// the references of the month.</item>
/// <item>An explicit replacement of a fund (and the closure / deletion of a fund, review S3/S4, R3) never marks a key of a passed
/// date <c>Removed</c>: a past obligation is changed only by the cancellation of the remainder (an execution record).</item>
/// <item>A fund key <c>Unknown</c> whose nominal can now be computed and whose date is on or after asOf becomes <c>Known</c> (the
/// first capture of the nominal, review S3/S4, R1); a <c>Known</c> key is never rewritten without an explicit signal.</item>
/// <item>Everyday assignments and category limits (#143) are not captured (their versions of closed months are kept by the plan
/// itself); the rows of a category link captured before #143 stay as stored and are read by nothing.</item>
/// </list>
/// </summary>
public static class FinancialPlanIntentRules
{
    public static FinancialPlanIntentChanges Apply(
        FinancialPlanId planId,
        IReadOnlyList<FinancialPlanMonth> months,
        IReadOnlyList<FinancialPlanIntent> existing,
        FinancialPlanIntentCapture capture,
        IReadOnlySet<Guid> explicitFundIds,
        DateOnly asOf,
        DateTimeOffset now)
    {
        var added = new List<FinancialPlanIntent>();
        var removed = new List<FinancialPlanIntent>();
        var updated = 0;
        var byRef = existing.GroupBy(i => (i.Month, i.Kind, i.SourceId)).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var month in months.Where(m => !FinancialPlan.IsClosed(m.Month, asOf)))
        {
            // #143: a category limit keeps its amount in the plan itself, as an everyday assignment — nothing to capture.
            var references = month.Entries
                .Where(e => e.Kind is not (FinancialPlanItemKind.Everyday or FinancialPlanItemKind.BudgetCategory))
                .Select(e => e.Key).Distinct().ToHashSet();
            // The rows of a category link captured before #143 are the source of the migration PlanCategoryLimitAmounts: they
            // are never deleted here (a future month included), so the amounts a plan showed stay recoverable.
            foreach (var (key, rows) in byRef.Where(r => r.Key.Month == month.Month && r.Key.Kind != FinancialPlanItemKind.BudgetCategory
                                                         && !references.Contains((r.Key.Kind, r.Key.SourceId))))
            {
                removed.AddRange(rows.Where(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey && r.OccurrenceDate is { } d && d >= asOf));
            }

            foreach (var (kind, sourceId) in references)
            {
                var rows = byRef.GetValueOrDefault((month.Month, kind, sourceId)) ?? [];
                var captured = capture.Sources.FirstOrDefault(s => s.Month == month.Month && (int)s.Kind == (int)kind && s.SourceId == sourceId);
                var occurrences = captured?.Occurrences ?? [];
                var write = new Writer(planId, month.Month, kind, sourceId, rows, added, removed, asOf, now);

                if (captured is { NotApplicable: true } && kind == FinancialPlanItemKind.Fund)
                {
                    write.EndSchedule();
                }
                else if (captured is { NotApplicable: true })
                {
                    write.OnlyNotApplicable();
                }
                else if (kind != FinancialPlanItemKind.Fund)
                {
                    write.Replace(occurrences, keepExecuted: false);
                }
                else if (explicitFundIds.Contains(sourceId) || rows.Any(r => r.State == FinancialPlanIntentState.NotApplicable))
                {
                    // An explicit change of the fund (or a strategy that got a nominal) — the current schedule in full.
                    write.Replace(occurrences, keepExecuted: true);
                }
                else
                {
                    write.InsertMissing(occurrences);
                }

                updated += write.Updated;
            }
        }

        return new FinancialPlanIntentChanges(added, updated, removed);
    }

    private sealed class Writer(
        FinancialPlanId planId,
        DateOnly month,
        FinancialPlanItemKind kind,
        Guid sourceId,
        List<FinancialPlanIntent> rows,
        List<FinancialPlanIntent> added,
        List<FinancialPlanIntent> removed,
        DateOnly asOf,
        DateTimeOffset now)
    {
        public int Updated { get; private set; }

        public void OnlyNotApplicable()
        {
            foreach (var row in rows.Where(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey))
            {
                removed.Add(row);
            }

            Upsert(FinancialPlanIntent.MarkerKey, null, null, null, FinancialPlanIntentState.NotApplicable);
        }

        /// <summary>
        /// #139: a fund has no contribution schedule any more — the keys dated from asOf (and undated) are deleted, the keys of the
        /// passed dates stay as the intent of their month; the marker is <c>Captured</c> while such a key is left, otherwise
        /// <c>NotApplicable</c> (no planned amount of its own).
        /// </summary>
        public void EndSchedule()
        {
            foreach (var row in rows.Where(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey && (r.OccurrenceDate is not { } d || d >= asOf)).ToList())
            {
                removed.Add(row);
                rows.Remove(row);
            }

            var passed = rows.Any(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey);
            Upsert(
                FinancialPlanIntent.MarkerKey, null, null, null,
                passed ? FinancialPlanIntentState.Captured : FinancialPlanIntentState.NotApplicable);
        }

        public void Replace(IReadOnlyList<FinancialPlanCapturedOccurrence> occurrences, bool keepExecuted)
        {
            var wanted = occurrences.Where(o => o.Key != FinancialPlanIntent.MarkerKey).DistinctBy(o => o.Key).ToList();
            foreach (var occurrence in wanted)
            {
                var row = rows.FirstOrDefault(r => r.OccurrenceKey == occurrence.Key);
                if (occurrence.Amount is { } amount)
                {
                    Upsert(occurrence.Key, occurrence.Date, amount, occurrence.CurrencyId?.Value, FinancialPlanIntentState.Known);
                }
                else if (!keepExecuted || row is not { State: FinancialPlanIntentState.Known })
                {
                    // A fund nominal that cannot be computed keeps the previous known amount (C4); other sources are fully
                    // replaced (a limit that became a conflict is unknown, not the obsolete amount); without one — unknown, not 0.
                    Upsert(occurrence.Key, occurrence.Date, null, null, FinancialPlanIntentState.Unknown);
                }
            }

            foreach (var row in rows.Where(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey
                                                && wanted.All(o => o.Key != r.OccurrenceKey)
                                                && r.State != FinancialPlanIntentState.Removed))
            {
                if (keepExecuted && (occurrences.Any(o => o.Key == row.OccurrenceKey && o.Executed)
                                     || (row.OccurrenceDate is { } date && date < asOf)))
                {
                    // A fund: an executed key, or a key of a passed date — the past obligation is not cancelled by the change.
                    continue;
                }

                Updated += row.Set(row.OccurrenceDate, null, null, FinancialPlanIntentState.Removed, now, asOf) ? 1 : 0;
            }

            Upsert(FinancialPlanIntent.MarkerKey, null, null, null, FinancialPlanIntentState.Captured);
        }

        public void InsertMissing(IReadOnlyList<FinancialPlanCapturedOccurrence> occurrences)
        {
            foreach (var occurrence in occurrences.Where(o => o.Key != FinancialPlanIntent.MarkerKey).DistinctBy(o => o.Key))
            {
                var row = rows.FirstOrDefault(r => r.OccurrenceKey == occurrence.Key);
                if (row is { State: FinancialPlanIntentState.Unknown } && occurrence.Amount is { } amount && occurrence.Date is { } date && date >= asOf)
                {
                    // The first nominal of the key (e.g. the rate came back): not a rewrite of a known intent.
                    Updated += row.Set(occurrence.Date, amount, occurrence.CurrencyId?.Value, FinancialPlanIntentState.Known, now, asOf) ? 1 : 0;
                    continue;
                }

                if (row is not null)
                {
                    continue;
                }

                Add(occurrence.Key, occurrence.Date, occurrence.Amount, occurrence.CurrencyId?.Value,
                    occurrence.Amount is null ? FinancialPlanIntentState.Unknown : FinancialPlanIntentState.Known);
            }

            if (rows.All(r => r.OccurrenceKey != FinancialPlanIntent.MarkerKey))
            {
                Add(FinancialPlanIntent.MarkerKey, null, null, null, FinancialPlanIntentState.Captured);
            }
        }

        private void Upsert(string key, DateOnly? date, decimal? amount, Guid? currencyId, FinancialPlanIntentState state)
        {
            var row = rows.FirstOrDefault(r => r.OccurrenceKey == key);
            if (row is null)
            {
                Add(key, date, amount, currencyId, state);
                return;
            }

            Updated += row.Set(date, amount, currencyId, state, now, asOf) ? 1 : 0;
        }

        private void Add(string key, DateOnly? date, decimal? amount, Guid? currencyId, FinancialPlanIntentState state)
        {
            var row = FinancialPlanIntent.Create(planId, month, kind, sourceId, key, date, amount, currencyId, state, now, asOf);
            rows.Add(row);
            added.Add(row);
        }
    }
}

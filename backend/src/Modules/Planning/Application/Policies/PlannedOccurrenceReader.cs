using LupexWallet.Operations.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Computes occurrences of plans with the current facts of their execution operations, read through
/// Operations' IOperationFactsLookup (soft-deleted included). Deriving executed amounts on read keeps
/// deletion, restoration and edits of the operation in effect without event syncing (ADR-0010 §6).
/// </summary>
public sealed class PlannedOccurrenceReader(IOperationFactsLookup operationFactsLookup, IBusinessDateProvider businessDateProvider)
{
    /// <summary>The business date (ADR-0020 §1): «overdue» means before today in the user's time zone.</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await businessDateProvider.GetAsync(cancellationToken)).Today;

    public async Task<IReadOnlyList<(PlannedTransaction Plan, PlannedOccurrence Occurrence)>> ProjectAsync(
        IReadOnlyCollection<PlannedTransaction> plans, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await ProjectAsync(plans, from, to, await TodayAsync(cancellationToken), keepSkippedOfFinishedPlans: false, cancellationToken);

    /// <summary>
    /// The same projection with «today» passed in (issue #58, ADR-0017 §2): overdue occurrences are those before
    /// <paramref name="asOf"/>, the clock is not read. <paramref name="keepSkippedOfFinishedPlans"/> — see
    /// <see cref="OccurrenceProjector.Project(PlannedTransaction, DateOnly, DateOnly, DateOnly, IReadOnlyDictionary{OperationId, ExecutionOperationFact}, bool)"/>.
    /// </summary>
    public async Task<IReadOnlyList<(PlannedTransaction Plan, PlannedOccurrence Occurrence)>> ProjectAsync(
        IReadOnlyCollection<PlannedTransaction> plans,
        DateOnly from,
        DateOnly to,
        DateOnly asOf,
        bool keepSkippedOfFinishedPlans,
        CancellationToken cancellationToken)
    {
        var facts = await LoadFactsAsync(plans, cancellationToken);

        return plans
            .SelectMany(plan => OccurrenceProjector.Project(plan, from, to, asOf, facts, keepSkippedOfFinishedPlans).Select(o => (plan, o)))
            .OrderBy(x => x.o.EffectiveDate)
            .ThenBy(x => x.plan.CreatedAt)
            .ThenBy(x => x.o.OccurrenceDate)
            .ToList();
    }

    public async Task<PlannedOccurrence> ProjectOneAsync(PlannedTransaction plan, DateOnly occurrenceDate, CancellationToken cancellationToken)
    {
        if (!plan.IsOccurrence(occurrenceDate))
        {
            throw new PlannedOccurrenceNotFoundException(occurrenceDate);
        }

        var facts = await LoadFactsAsync([plan], cancellationToken);
        return OccurrenceProjector.ProjectOne(plan, occurrenceDate, await TodayAsync(cancellationToken), facts);
    }

    private async Task<IReadOnlyDictionary<OperationId, ExecutionOperationFact>> LoadFactsAsync(
        IEnumerable<PlannedTransaction> plans, CancellationToken cancellationToken)
    {
        var planByOperation = plans
            .SelectMany(p => p.Executions.Select(e => (e.OperationId, Plan: p)))
            .GroupBy(x => x.OperationId)
            .ToDictionary(g => g.Key, g => g.First().Plan);
        if (planByOperation.Count == 0)
        {
            return new Dictionary<OperationId, ExecutionOperationFact>();
        }

        var facts = await operationFactsLookup.GetByIdsAsync(planByOperation.Keys.ToList(), cancellationToken);

        // An operation edited after execution into another currency or another kind (e.g. a type of the opposite
        // behaviour) no longer fulfils the plan: it is treated like a deleted one, so the occurrence becomes expected
        // again; editing it back counts it again (ADR-0010 §6, ADR-0014 §4).
        return facts.ToDictionary(
            f => f.OperationId,
            f => new ExecutionOperationFact(f.Amount, f.IsDeleted || !FulfilsPlan(f, planByOperation[f.OperationId])));
    }

    /// <summary>
    /// The operation executes the plan while its kind matches the plan direction and its currency is the plan currency
    /// (ADR-0014 §4: the meaning of a fact is its <see cref="OperationFact.Kind"/>, never the sign of a delta). Transfers,
    /// delta adjustments and stated-balance corrections never fulfil a plan.
    /// </summary>
    public static bool FulfilsPlan(OperationFact fact, PlannedTransaction plan) =>
        FulfilsPlan(fact, plan.Direction, plan.CurrencyId);

    /// <summary>То же правило по направлению и валюте плана (без загрузки агрегата).</summary>
    public static bool FulfilsPlan(OperationFact fact, PlannedDirection direction, CurrencyId currencyId) =>
        fact.Kind == ExpectedKind(direction) && fact.CurrencyId == currencyId;

    public static OperationKind ExpectedKind(PlannedDirection direction) =>
        direction == PlannedDirection.Expense ? OperationKind.Expense : OperationKind.Income;
}

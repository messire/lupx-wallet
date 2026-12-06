using LupexWallet.Planning.Application;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// IPlanScheduleSource for Reporting's financial plan (issue #58, ADR-0017 §8): all plans are read in one query with
/// their deviations and executions, the execution facts in one batch (PlannedOccurrenceReader) — no N+1.
/// </summary>
public sealed class PlanScheduleSource(IPlannedTransactionRepository repository, PlanScheduleReader reader) : IPlanScheduleSource
{
    public async Task<IReadOnlyList<PlanScheduleItem>> ListScheduleAsync(
        DateOnly from, DateOnly to, DateOnly asOf, CancellationToken cancellationToken)
    {
        var plans = await repository.ListAllAsync(onlyId: null, cancellationToken);
        return await reader.ListScheduleAsync(plans, from, to, asOf, cancellationToken);
    }

    public async Task<IReadOnlyList<PlanScheduleItem>> ListOutstandingBeforeAsync(
        DateOnly before, DateOnly asOf, CancellationToken cancellationToken)
    {
        var plans = await repository.ListAllAsync(onlyId: null, cancellationToken);
        return await reader.ListOutstandingBeforeAsync(plans, before, asOf, cancellationToken);
    }
}

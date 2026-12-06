using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// IPlanScheduleSource for Reporting's financial plan (issue #58, ADR-0017 §8): all plans are read in one query with
/// their deviations and executions, the execution facts in one batch (PlannedOccurrenceReader) — no N+1.
/// </summary>
public sealed class PlanScheduleSource(
    IPlannedTransactionRepository repository, PlanScheduleReader reader, PlanningDbContext dbContext) : IPlanScheduleSource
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

    public async Task<IReadOnlyList<PlanExecutionLink>> ListExecutionLinksAsync(
        IReadOnlyCollection<OperationFact> operations, CancellationToken cancellationToken)
    {
        // Всегда один запрос (и при пустом входе): число запросов плана не зависит от данных. Факты операций уже прочитаны
        // вызывающим, поэтому засчитанность (не удалена, вид и валюта плана) проверяется по ним без второго чтения.
        var facts = operations.GroupBy(o => o.OperationId).ToDictionary(g => g.Key, g => g.First());
        var ids = facts.Keys.ToList();
        var rows = await dbContext.Set<OccurrenceExecution>().AsNoTracking()
            .Where(e => ids.Contains(e.OperationId))
            .Join(
                dbContext.PlannedTransactions.AsNoTracking(),
                e => EF.Property<PlannedTransactionId>(e, PlannedTransactionConfiguration.ForeignKey),
                p => p.Id,
                (e, p) => new { e.OperationId, PlanId = p.Id, e.OccurrenceDate, p.Direction, p.CurrencyId })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => facts[r.OperationId] is var fact && !fact.IsDeleted
                        && PlannedOccurrenceReader.FulfilsPlan(fact, r.Direction, r.CurrencyId))
            .Select(r => new PlanExecutionLink(r.OperationId, r.PlanId, r.OccurrenceDate))
            .ToList();
    }
}

using LupexWallet.Planning.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// ADR-0018 §4, ADR-0001 §2 (way d): Planning implementation of the ReferenceData port — the plans of an operation type
/// (finished included) for the usage and the previews, and re-pointing them on a merge (amounts, schedule, executions
/// and their links to the facts are untouched; the direction is the same because the merged types share a behavior).
/// </summary>
public sealed class PlanningOperationTypePort(PlanningDbContext dbContext) : IOperationTypePlansPort
{
    public async Task<IReadOnlyList<OperationTypePlanReference>> ListAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken)
    {
        var ids = operationTypeIds.Distinct().ToList();
        var rows = await dbContext.PlannedTransactions.AsNoTracking()
            .Where(p => ids.Contains(p.OperationTypeId))
            .Select(p => new { p.Id, p.OperationTypeId, p.Description, p.StartDate, p.Status, p.CreatedAt })
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(p => p.StartDate)
            .ThenBy(p => p.CreatedAt)
            .Select(p => new OperationTypePlanReference(
                p.Id.Value,
                p.OperationTypeId,
                string.IsNullOrWhiteSpace(p.Description) ? $"План с {p.StartDate:dd.MM.yyyy}" : p.Description!,
                p.Status == PlannedTransactionStatus.Active))
            .ToList();
    }

    /// <summary>
    /// Re-points the planned transactions (their number is returned — movedPlans of the merge) and, in the same transaction,
    /// the filters of spending plans (ADR-0019 §9, deleted ones included): source → target in place, duplicates dropped,
    /// the first position of each id kept. The set of counted facts of a plan does not change.
    /// </summary>
    public async Task<int> ReassignAsync(OperationTypeId sourceId, OperationTypeId targetId, CancellationToken cancellationToken)
    {
        var moved = await dbContext.PlannedTransactions
            .Where(p => p.OperationTypeId == sourceId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.OperationTypeId, targetId), cancellationToken);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE planning.spending_plans
             SET operation_type_ids = ARRAY(
                 SELECT t.id
                 FROM unnest(array_replace(operation_type_ids, {sourceId.Value}, {targetId.Value})) WITH ORDINALITY AS t(id, position)
                 GROUP BY t.id
                 ORDER BY min(t.position))
             WHERE {sourceId.Value} = ANY(operation_type_ids)
             """,
            cancellationToken);
        return moved;
    }
}

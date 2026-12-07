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

    public Task<int> ReassignAsync(OperationTypeId sourceId, OperationTypeId targetId, CancellationToken cancellationToken) =>
        dbContext.PlannedTransactions
            .Where(p => p.OperationTypeId == sourceId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.OperationTypeId, targetId), cancellationToken);
}

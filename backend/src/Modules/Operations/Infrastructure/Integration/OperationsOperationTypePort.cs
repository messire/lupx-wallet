using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0018 §4, ADR-0001 §2 (way d): Operations implementation of the ReferenceData port — counts and re-points the
/// transactions of an operation type. Soft-deleted transactions are included; only <c>operation_type_id</c> changes —
/// amounts, dates, postings and balances stay as they are. While the pre-#46 table <c>operations.operations</c> exists
/// (ADR-0014 §8), its rows are re-pointed too, so no reference to the merged source is left behind.
/// </summary>
public sealed class OperationsOperationTypePort(OperationsDbContext dbContext) : IOperationTypeOperationsPort
{
    public async Task<IReadOnlyDictionary<OperationTypeId, OperationTypeOperationCount>> CountAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken)
    {
        // Callers pass one or two ids (usage, merge preview): two targeted counts per id, sequentially (one connection).
        var result = new Dictionary<OperationTypeId, OperationTypeOperationCount>();
        foreach (var id in operationTypeIds.Distinct())
        {
            OperationTypeId? typeId = id;
            var active = await dbContext.Operations.CountAsync(o => o.OperationTypeId == typeId && o.DeletedAt == null, cancellationToken);
            var deleted = await dbContext.Operations.CountAsync(o => o.OperationTypeId == typeId && o.DeletedAt != null, cancellationToken);
            result[id] = new OperationTypeOperationCount(active, deleted);
        }

        return result;
    }

    public async Task<int> ReassignAsync(OperationTypeId sourceId, OperationTypeId targetId, CancellationToken cancellationToken)
    {
        OperationTypeId? source = sourceId;
        OperationTypeId? target = targetId;
        var moved = await dbContext.Operations
            .Where(o => o.OperationTypeId == source)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.OperationTypeId, target), cancellationToken);

        var legacyTableExists = await dbContext.Database
            .SqlQuery<bool>($"SELECT to_regclass('operations.operations') IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (legacyTableExists)
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE operations.operations SET operation_type_id = {targetId.Value} WHERE operation_type_id = {sourceId.Value}",
                cancellationToken);
        }

        return moved;
    }
}

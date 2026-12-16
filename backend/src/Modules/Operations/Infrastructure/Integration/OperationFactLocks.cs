using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// <see cref="IOperationFactLocks"/>: <c>SELECT … FOR SHARE</c> on operations.transactions in ascending id order (a stable
/// order — two callers never wait on each other in a cycle), then the facts with the same mapping as <see cref="OperationFactsLookup"/>.
/// Edits, soft deletes and restores update the row (wallet advisory lock first, then the row), so they wait for the share
/// lock; the share lock never waits on a wallet advisory lock (ADR-0026 §6, deadlock analysis).
/// </summary>
public sealed class OperationFactLocks(OperationsDbContext dbContext) : IOperationFactLocks
{
    public async Task<IReadOnlyList<OperationFact>> GetByIdsForShareAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken)
    {
        if (operationIds.Count == 0)
        {
            return [];
        }

        var ids = operationIds.Select(x => x.Value).Distinct().OrderBy(x => x).ToArray();
        // The lock node is above the sort: rows are locked one by one in ascending id order.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM operations.transactions WHERE id = ANY({ids}) ORDER BY id FOR SHARE", cancellationToken);

        var typed = ids.Select(x => new OperationId(x)).ToList();
        var rows = await dbContext.Operations.AsNoTracking()
            .Where(x => typed.Contains(x.Id))
            .ToListAsync(cancellationToken);
        return rows.Select(OperationFactsLookup.ToFact).ToList();
    }
}

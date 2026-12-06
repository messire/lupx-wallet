using LupexWallet.Operations.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>The ledger of a date range for Reporting (ADR-0017 §8): every kind, with postings, soft-deleted rows excluded.</summary>
public sealed class OperationLedgerLookup(OperationsDbContext dbContext) : IOperationLedgerLookup
{
    public async Task<IReadOnlyList<OperationFact>> ListLedgerAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var rows = await dbContext.Operations.AsNoTracking()
            .Where(x => x.OperationDate >= from && x.OperationDate <= to && x.DeletedAt == null)
            .OrderBy(x => x.OperationDate).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(OperationFactsLookup.ToFact).ToList();
    }
}

using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

public sealed class WalletOperationsLookup(OperationsDbContext dbContext) : IWalletOperationsLookup
{
    private const string AppliedDeltaField = "_appliedDeltaAmount";

    /// <summary>
    /// ADR-0013 §3, §8: the daily deltas of one account — AppliedDelta of the non-deleted operations on the account
    /// (balance corrections and transfer legs included) plus the spill parts taken from it by non-deleted operations,
    /// all in the account currency. Grouped in memory: EF.Property on the private backing field (_appliedDeltaAmount) translates reliably in a
    /// plain SELECT projection, not necessarily combined with GroupBy/Sum on the Postgres side; the volume is small.
    /// </summary>
    public async Task<IReadOnlyList<DailyOperationsDelta>> GetDailyAccountDeltasUpToAsync(
        AccountId accountId, DateOnly throughDate, CancellationToken cancellationToken)
    {
        var operations = dbContext.Operations
            .AsNoTracking()
            .Where(x => x.OperationDate <= throughDate && x.DeletedAt == null);

        var own = await operations
            .Where(x => x.AccountId == accountId)
            .Select(x => new { x.OperationDate, Amount = EF.Property<decimal>(x, AppliedDeltaField) })
            .ToListAsync(cancellationToken);

        var parts = await operations
            .SelectMany(x => x.SpillParts.Where(p => p.AccountId == accountId).Select(p => new { x.OperationDate, p.Amount }))
            .ToListAsync(cancellationToken);

        return own.Concat(parts)
            .GroupBy(x => x.OperationDate)
            .Select(g => new DailyOperationsDelta(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.OperationDate)
            .ToList();
    }
}

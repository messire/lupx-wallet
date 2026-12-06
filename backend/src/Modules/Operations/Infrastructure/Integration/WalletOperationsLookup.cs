using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

public sealed class WalletOperationsLookup(OperationsDbContext dbContext) : IWalletOperationsLookup
{
    /// <summary>
    /// ADR-0013 §3, §8, ADR-0014 §1: the daily sums of the postings on one account of the non-deleted transactions (every
    /// kind, corrections included), in the account currency. Grouped in memory; the volume is small.
    /// </summary>
    public async Task<IReadOnlyList<DailyOperationsDelta>> GetDailyAccountDeltasUpToAsync(
        AccountId accountId, DateOnly throughDate, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Operations
            .AsNoTracking()
            .Where(x => x.OperationDate <= throughDate && x.DeletedAt == null)
            .SelectMany(x => x.Postings.Where(p => p.AccountId == accountId).Select(p => new { x.OperationDate, p.Amount }))
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.OperationDate)
            .Select(g => new DailyOperationsDelta(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.OperationDate)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<AccountId, IReadOnlyList<DailyOperationsDelta>>> GetDailyDeltasOfAccountsUpToAsync(
        IReadOnlyCollection<AccountId> accountIds, DateOnly throughDate, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return new Dictionary<AccountId, IReadOnlyList<DailyOperationsDelta>>();
        }

        var ids = accountIds.Distinct().ToList();
        var rows = await dbContext.Operations
            .AsNoTracking()
            .Where(x => x.OperationDate <= throughDate && x.DeletedAt == null)
            .SelectMany(x => x.Postings.Where(p => ids.Contains(p.AccountId)).Select(p => new { p.AccountId, x.OperationDate, p.Amount }))
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.AccountId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<DailyOperationsDelta>)g
                    .GroupBy(x => x.OperationDate)
                    .Select(d => new DailyOperationsDelta(d.Key, d.Sum(x => x.Amount)))
                    .OrderBy(x => x.OperationDate)
                    .ToList());
    }
}

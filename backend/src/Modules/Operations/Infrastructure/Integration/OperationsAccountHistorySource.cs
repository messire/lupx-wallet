using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0013 §3, К8 — the only implementation of Wallets.Application.IAccountHistorySource: true if a posting of a
/// transaction other than a stated-balance correction is on the account (account C, a spill, either side of a transfer).
/// Soft-deleted transactions count (restoration must stay possible); corrections do not (system rows, ADR-0002, §1).
/// Registered in AddOperationsModule.
/// </summary>
public sealed class OperationsAccountHistorySource(OperationsDbContext dbContext) : IAccountHistorySource
{
    public Task<bool> HasHistoryAsync(AccountId accountId, CancellationToken cancellationToken) =>
        dbContext.Operations.AnyAsync(
            x => x.Kind != OperationKind.StatedBalanceCorrection && x.Postings.Any(p => p.AccountId == accountId), cancellationToken);

    public async Task<IReadOnlySet<AccountId>> GetAccountsWithHistoryAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken)
    {
        var ids = accountIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new HashSet<AccountId>();
        }

        var found = await dbContext.Operations.AsNoTracking()
            .Where(x => x.Kind != OperationKind.StatedBalanceCorrection)
            .SelectMany(x => x.Postings)
            .Where(p => ids.Contains(p.AccountId))
            .Select(p => p.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return found.ToHashSet();
    }
}

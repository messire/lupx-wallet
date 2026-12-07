using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.BalanceHistory.Infrastructure;

public sealed class BalanceSnapshotRepository(BalanceHistoryDbContext dbContext) : IBalanceSnapshotRepository
{
    public void Add(BalanceSnapshot snapshot) => dbContext.BalanceSnapshots.Add(snapshot);

    public Task<BalanceSnapshot?> GetAsync(AccountId accountId, DateOnly snapshotDate, CancellationToken cancellationToken) =>
        dbContext.BalanceSnapshots.FirstOrDefaultAsync(
            x => x.AccountId == accountId && x.SnapshotDate == snapshotDate, cancellationToken);

    public async Task<IReadOnlyList<BalanceSnapshot>> GetRangeAsync(
        AccountId accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await dbContext.BalanceSnapshots
            .Where(x => x.AccountId == accountId && x.SnapshotDate >= from && x.SnapshotDate <= to)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BalanceSnapshot>> GetForAccountsOnDatesAsync(
        IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0 || dates.Count == 0)
        {
            return [];
        }

        var ids = accountIds.Distinct().ToList();
        var days = dates.Distinct().ToList();
        return await dbContext.BalanceSnapshots
            .AsNoTracking()
            .Where(x => ids.Contains(x.AccountId) && days.Contains(x.SnapshotDate))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BalanceSnapshot>> GetAllForWalletAsync(WalletId walletId, CancellationToken cancellationToken) =>
        await dbContext.BalanceSnapshots
            .Where(x => x.WalletId == walletId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BalanceSnapshot>> GetAllForAccountAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await dbContext.BalanceSnapshots
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

    public void Remove(BalanceSnapshot snapshot) => dbContext.BalanceSnapshots.Remove(snapshot);


    /// <summary>
    /// Order (snapshot_date, account_id). The tail of the cursor date is read separately and filtered in memory:
    /// a strongly-typed id behind a value converter has no translatable "greater than", and PostgreSQL orders uuid
    /// exactly as the ordinal order of the canonical lowercase string, which is what the filter compares.
    /// </summary>
    public async Task<BalanceSnapshotPageResult> ListAsync(
        WalletId walletId,
        AccountId? accountId,
        DateOnly from,
        DateOnly to,
        BalanceSnapshotCursor? afterCursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = dbContext.BalanceSnapshots
            .Where(x => x.WalletId == walletId && x.SnapshotDate >= from && x.SnapshotDate <= to);

        if (accountId is { } account)
        {
            query = query.Where(x => x.AccountId == account);
        }

        var items = new List<BalanceSnapshot>();

        if (afterCursor is not null)
        {
            var cursorDate = afterCursor.SnapshotDate;
            if (afterCursor.AccountId is { } cursorAccount)
            {
                var cursorKey = cursorAccount.Value.ToString("D");
                var sameDate = await query
                    .Where(x => x.SnapshotDate == cursorDate)
                    .ToListAsync(cancellationToken);

                items.AddRange(sameDate
                    .Where(x => string.CompareOrdinal(x.AccountId.Value.ToString("D"), cursorKey) > 0)
                    .OrderBy(x => x.AccountId.Value.ToString("D"), StringComparer.Ordinal));
            }

            query = query.Where(x => x.SnapshotDate > cursorDate);
        }

        if (items.Count <= limit)
        {
            items.AddRange(await query
                .OrderBy(x => x.SnapshotDate)
                .ThenBy(x => x.AccountId)
                .Take(limit + 1 - items.Count)
                .ToListAsync(cancellationToken));
        }

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveRange(limit, items.Count - limit);
        }

        return new BalanceSnapshotPageResult(items, hasMore);
    }
}

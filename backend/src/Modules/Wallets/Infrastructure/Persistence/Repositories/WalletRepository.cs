using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>Accounts are loaded with the wallet (AutoInclude, WalletConfiguration).</summary>
public sealed class WalletRepository(WalletsDbContext dbContext) : IWalletRepository
{
    public void Add(Wallet wallet) => dbContext.Wallets.Add(wallet);

    public void Remove(Wallet wallet) => dbContext.Wallets.Remove(wallet);

    public Task<Wallet?> GetByIdAsync(WalletId id, CancellationToken cancellationToken) =>
        dbContext.Wallets.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);

    public Task<Wallet?> GetByAccountIdAsync(AccountId accountId, CancellationToken cancellationToken) =>
        dbContext.Wallets.FirstOrDefaultAsync(w => w.Accounts.Any(a => a.Id == accountId), cancellationToken);

    public Task<Wallet?> GetSnapshotByIdAsync(WalletId id, CancellationToken cancellationToken) =>
        dbContext.Wallets.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, cancellationToken);

    public Task<Wallet?> GetSnapshotByAccountIdAsync(AccountId accountId, CancellationToken cancellationToken) =>
        dbContext.Wallets.AsNoTracking().FirstOrDefaultAsync(w => w.Accounts.Any(a => a.Id == accountId), cancellationToken);

    public async Task<Wallet?> GetCurrentByIdAsync(WalletId id, CancellationToken cancellationToken)
    {
        // EF Core identity resolution returns an already tracked instance as is, without the values committed by other
        // transactions since it was read; such a copy is reloaded in place (the same instance stays valid for holders).
        var tracked = dbContext.Wallets.Local.FirstOrDefault(w => w.Id == id);
        if (tracked is not null)
        {
            await ReloadUnchangedAsync(tracked, cancellationToken);
        }

        // Also picks up accounts added since (tracking query fix-up into the wallet's collection).
        return await dbContext.Wallets.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
    }

    public async Task<Wallet?> GetCurrentByAccountIdAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var walletIds = await dbContext.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => a.WalletId)
            .Take(1)
            .ToListAsync(cancellationToken);
        return walletIds.Count == 0 ? null : await GetCurrentByIdAsync(walletIds[0], cancellationToken);
    }

    private async Task ReloadUnchangedAsync(Wallet wallet, CancellationToken cancellationToken)
    {
        var walletEntry = dbContext.Entry(wallet);
        if (walletEntry.State == EntityState.Unchanged && wallet.DomainEvents.Count == 0)
        {
            await walletEntry.ReloadAsync(cancellationToken);
        }

        foreach (var account in wallet.Accounts.ToList())
        {
            var accountEntry = dbContext.Entry(account);
            if (accountEntry.State == EntityState.Unchanged)
            {
                await accountEntry.ReloadAsync(cancellationToken);
            }
        }
    }

    public Task<bool> AnyExistsAsync(CancellationToken cancellationToken) =>
        dbContext.Wallets.AnyAsync(cancellationToken);

    public Task<Wallet?> GetCurrentPrimaryAsync(CancellationToken cancellationToken) =>
        dbContext.Wallets.FirstOrDefaultAsync(w => w.IsPrimary, cancellationToken);

    public async Task<WalletPageResult> ListAsync(
        bool includeArchived,
        WalletCursor? afterCursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Wallets.AsQueryable();

        if (!includeArchived)
        {
            query = query.Where(w => !w.IsArchived);
        }

        if (afterCursor is not null)
        {
            var cursorDisplayOrder = afterCursor.DisplayOrder;
            var cursorCreatedAt = afterCursor.CreatedAt;
            query = query.Where(w =>
                w.DisplayOrder > cursorDisplayOrder ||
                (w.DisplayOrder == cursorDisplayOrder && w.CreatedAt > cursorCreatedAt));
        }

        var items = await query
            .OrderBy(w => w.DisplayOrder)
            .ThenBy(w => w.CreatedAt)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new WalletPageResult(items, hasMore);
    }
}

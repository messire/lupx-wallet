using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

public sealed class WalletDirectory(WalletsDbContext dbContext) : IWalletDirectory
{
    public async Task<IReadOnlyList<WalletId>> GetAllWalletIdsAsync(CancellationToken cancellationToken) =>
        await dbContext.Wallets.IgnoreAutoIncludes().Select(w => w.Id).ToListAsync(cancellationToken);

    /// <summary>All accounts of all wallets, archived ones included (snapshots are kept per account, ADR-0013 §8).</summary>
    public async Task<IReadOnlyList<WalletAccountRef>> GetAllAccountsAsync(CancellationToken cancellationToken)
    {
        var rows = await dbContext.Accounts
            .AsNoTracking()
            .OrderBy(a => a.CreatedAt)
            .Select(a => new { a.WalletId, a.Id })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new WalletAccountRef(r.WalletId, r.Id)).ToList();
    }
}

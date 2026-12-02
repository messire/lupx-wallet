using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// Implementation of IWalletTotalsSource (Reporting) — CurrentBalance/Money is a
/// computed aggregate property that EF Core cannot translate into a SQL projection, so
/// wallets are materialized in full (the set is small; unlike ListWalletsQuery/GET
/// /wallets, no pagination is needed).
/// </summary>
public sealed class WalletTotalsSource(WalletsDbContext dbContext) : IWalletTotalsSource
{
    public async Task<IReadOnlyList<WalletTotalInfo>> GetAllAsync(CancellationToken cancellationToken)
    {
        var wallets = await dbContext.Wallets.AsNoTracking().ToListAsync(cancellationToken);

        return wallets
            .Select(w => new WalletTotalInfo(w.Id, w.CurrencyId, w.CurrentBalance.Amount, w.IncludeInTotal, w.IsPrimary))
            .ToList();
    }

    // W0 stub (ADR-0013 §3): implemented in W1 (BE-A, Wallets).
    public Task<IReadOnlyList<WalletAccountsTotalInfo>> GetAllWithAccountsAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletTotalsSource.GetAllWithAccountsAsync.");
}

using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// Implementation of IWalletTotalsSource (Reporting). Balances are computed properties of the aggregate
/// (Money) that EF Core cannot translate into a SQL projection, so wallets are materialized in full with their
/// accounts (the set is small; unlike GET /wallets, no pagination is needed).
/// </summary>
public sealed class WalletTotalsSource(WalletsDbContext dbContext) : IWalletTotalsSource
{
    /// <summary>
    /// Pre-stage-2 contract (kept during W1): one row per wallet with the balance of its compatibility account
    /// (Wallet.DefaultAccount — for a single-account wallet, that account).
    /// </summary>
    public async Task<IReadOnlyList<WalletTotalInfo>> GetAllAsync(CancellationToken cancellationToken)
    {
        var wallets = await dbContext.Wallets.AsNoTracking().ToListAsync(cancellationToken);

        return wallets
            .Select(w =>
            {
                var account = w.DefaultAccount;
                return new WalletTotalInfo(w.Id, account.CurrencyId, account.CurrentBalance.Amount, w.IncludeInTotal, w.IsPrimary);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<WalletAccountsTotalInfo>> GetAllWithAccountsAsync(CancellationToken cancellationToken)
    {
        var wallets = await dbContext.Wallets.AsNoTracking().ToListAsync(cancellationToken);

        return wallets
            .Select(w => new WalletAccountsTotalInfo(
                w.Id,
                w.DisplayCurrencyId,
                w.IncludeInTotal,
                w.IsPrimary,
                w.IsArchived,
                w.Accounts
                    .Select(a => new AccountTotalInfo(a.Id, a.CurrencyId, a.CurrentBalance.Amount, a.IsArchived))
                    .ToList()))
            .ToList();
    }
}

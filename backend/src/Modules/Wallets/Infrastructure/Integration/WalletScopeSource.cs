using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// Implementation of IWalletScopeSource (ADR-0017 §8). Balances are computed properties of the aggregate (Money), so
/// wallets are materialized with their accounts, as in <see cref="WalletTotalsSource"/> (the set is small).
/// </summary>
public sealed class WalletScopeSource(WalletsDbContext dbContext) : IWalletScopeSource
{
    public async Task<IReadOnlyList<WalletScopeView>> GetWalletsWithAccountsAsync(CancellationToken cancellationToken)
    {
        var wallets = await dbContext.Wallets.AsNoTracking()
            .OrderBy(w => w.DisplayOrder).ThenBy(w => w.CreatedAt)
            .ToListAsync(cancellationToken);

        return wallets
            .Select(w => new WalletScopeView(
                w.Id,
                w.Name,
                w.DisplayCurrencyId,
                w.IncludeInTotal,
                w.IsPrimary,
                w.IsArchived,
                w.Accounts
                    .Select(a => new AccountScopeView(
                        a.Id, a.CurrencyId, a.InitialBalance.Amount, a.CurrentBalance.Amount, a.AccountingStartDate, a.IsArchived))
                    .ToList()))
            .ToList();
    }
}

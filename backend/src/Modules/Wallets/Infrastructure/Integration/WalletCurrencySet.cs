using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// IWalletCurrencySet for ExchangeRates (ADR-0004 §5, §9; stage 2 — ADR-0013 §3): the primary currency is the
/// display currency of the primary wallet (question 10, A); the set is the currencies of all accounts (archived
/// included) ∪ the display currencies of all wallets; the earliest date — among accounts and wallets.
/// </summary>
public sealed class WalletCurrencySet(WalletsDbContext dbContext) : IWalletCurrencySet
{
    public Task<CurrencyId?> GetPrimaryCurrencyIdAsync(CancellationToken cancellationToken) =>
        dbContext.Wallets
            .IgnoreAutoIncludes()
            .Where(w => w.IsPrimary)
            .Select(w => (CurrencyId?)w.DisplayCurrencyId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<WalletCurrencySetResult> GetAsync(CancellationToken cancellationToken)
    {
        var primaryCurrencyId = await GetPrimaryCurrencyIdAsync(cancellationToken);

        var accountCurrencyIds = await dbContext.Accounts
            .Select(a => a.CurrencyId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var displayCurrencyIds = await dbContext.Wallets
            .IgnoreAutoIncludes()
            .Select(w => w.DisplayCurrencyId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var earliestWalletDate = await dbContext.Wallets
            .IgnoreAutoIncludes()
            .Select(w => (DateOnly?)w.AccountingStartDate)
            .MinAsync(cancellationToken);

        var earliestAccountDate = await dbContext.Accounts
            .Select(a => (DateOnly?)a.AccountingStartDate)
            .MinAsync(cancellationToken);

        var earliest = (earliestWalletDate, earliestAccountDate) switch
        {
            ({ } w, { } a) => w < a ? w : a,
            ({ } w, null) => w,
            (null, { } a) => a,
            _ => (DateOnly?)null,
        };

        return new WalletCurrencySetResult(
            primaryCurrencyId,
            accountCurrencyIds.Union(displayCurrencyIds).ToList(),
            earliest);
    }
}

using LupexWallet.BalanceHistory.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Implementation of IAccountClosingBalancesLookup (ADR-0017 §8): the accounts come from IWalletScopeSource (one query),
/// the balances from <see cref="AccountBalanceOnDateCalculator.GetManyAsync"/> (at most two more) — no N+1.
/// </summary>
public sealed class AccountClosingBalancesLookup(
    IWalletScopeSource walletScopeSource,
    AccountBalanceOnDateCalculator balanceCalculator) : IAccountClosingBalancesLookup
{
    public async Task<IReadOnlyList<AccountClosingBalance>> GetClosingBalancesAsync(
        IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0 || dates.Count == 0)
        {
            return [];
        }

        var requested = accountIds.ToHashSet();
        var accounts = (await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken))
            .SelectMany(w => w.Accounts
                .Where(a => requested.Contains(a.AccountId))
                .Select(a => new AccountBalanceInfo(
                    a.AccountId,
                    w.WalletId,
                    a.CurrencyId,
                    new Money(a.InitialBalance, a.CurrencyId),
                    new Money(a.CurrentBalance, a.CurrencyId),
                    a.AccountingStartDate,
                    a.IsArchived,
                    w.IsArchived)))
            .ToList();

        var balances = await balanceCalculator.GetManyAsync(accounts, dates, cancellationToken);
        return balances
            .Select(b => new AccountClosingBalance(b.Key.AccountId, b.Key.Date, b.Value))
            .OrderBy(b => b.Date).ThenBy(b => b.AccountId.Value)
            .ToList();
    }
}

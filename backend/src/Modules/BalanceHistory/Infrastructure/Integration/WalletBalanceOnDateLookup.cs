using LupexWallet.BalanceHistory.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Implementation of IWalletBalanceOnDateLookup (Reporting) — delegates to AccountBalanceOnDateCalculator,
/// the same algorithm GET /wallets/{id}/balance uses for an account on a date.
/// </summary>
public sealed class WalletBalanceOnDateLookup(
    IWalletBalanceGateway walletGateway,
    AccountBalanceOnDateCalculator balanceCalculator) : IWalletBalanceOnDateLookup
{
    public async Task<decimal?> GetBalanceOnDateAsync(WalletId walletId, DateOnly date, CancellationToken cancellationToken)
    {
        var accounts = await walletGateway.GetAccountsAsync(walletId, cancellationToken);
        if (accounts.Count == 0)
        {
            return null;
        }

        return await balanceCalculator.GetAsync(accounts[0], date, cancellationToken);
    }

    public async Task<decimal?> GetAccountBalanceOnDateAsync(AccountId accountId, DateOnly date, CancellationToken cancellationToken)
    {
        var account = await walletGateway.GetAccountAsync(accountId, cancellationToken);
        if (account is null)
        {
            return null;
        }

        return await balanceCalculator.GetAsync(account, date, cancellationToken);
    }
}

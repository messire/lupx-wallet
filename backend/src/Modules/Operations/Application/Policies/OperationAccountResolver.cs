using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Finds the account an operation or a transfer leg lands on (ADR-0012 §1–§3): the wallet's account of the currency,
/// created when missing (М9, М15; question 8, К1, К7) and returned from the archive when archived (К10 «Б»,
/// <see cref="ArchivedAccountRules"/>). The currency of a new account must be active (ADR-0004 §7).
/// </summary>
public sealed class OperationAccountResolver(IWalletBalanceGateway walletBalanceGateway, ICurrencyLookup currencyLookup)
{
    /// <summary>All accounts of the wallet; throws <see cref="WalletReferenceNotFoundException"/> when the wallet does not exist.</summary>
    public async Task<IReadOnlyList<AccountBalanceInfo>> GetWalletAccountsAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        return accounts.Count == 0 ? throw new WalletReferenceNotFoundException(walletId.Value) : accounts;
    }

    /// <summary>
    /// The account of <paramref name="currencyId"/> ready to take a new entry, and the wallet's accounts including it
    /// (in its current state).
    /// </summary>
    public async Task<(AccountBalanceInfo Account, IReadOnlyList<AccountBalanceInfo> WalletAccounts)> PrepareAsync(
        WalletId walletId, IReadOnlyList<AccountBalanceInfo> walletAccounts, CurrencyId currencyId, CancellationToken cancellationToken)
    {
        AccountBalanceInfo account;
        var existing = walletAccounts.FirstOrDefault(a => a.CurrencyId == currencyId);
        if (existing is not null)
        {
            account = await ArchivedAccountRules.PrepareForNewEntryAsync(walletBalanceGateway, existing, cancellationToken);
        }
        else
        {
            if (await currencyLookup.GetAsync(currencyId, cancellationToken) is null)
            {
                throw new CurrencyReferenceNotFoundException(currencyId.Value);
            }

            account = await walletBalanceGateway.EnsureAccountAsync(walletId, currencyId, cancellationToken);
        }

        var accounts = walletAccounts.Where(a => a.Id != account.Id).Append(account).ToList();
        return (account, accounts);
    }
}

using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// ADR-0010 §4, B7 (ADR-0012 М3, М10): a new or increased allocation must fit into the account's free funds =
/// current balance of the account − allocations of all active funds on the account, in the account currency.
/// A collection invariant over all funds (like PrimaryWalletPolicy in Wallets). The caller holds the lock of the
/// account's wallet (IFundsUnitOfWork.AcquireWalletLockAsync), so two reserves on one account cannot both pass.
/// </summary>
public sealed class ReservationPolicy(IFundRepository repository)
{
    public async Task ReserveAsync(Fund fund, AccountBalanceInfo account, decimal amount, CancellationToken cancellationToken)
    {
        fund.EnsureCanReserve(amount);

        if (account.IsWalletArchived)
        {
            throw new FundWalletArchivedException();
        }

        if (account.IsArchived)
        {
            throw new FundAccountArchivedException();
        }

        var reserved = await repository.GetReservedOnAccountAsync(account.Id, cancellationToken);
        var free = ReservationCoverage.Free(account.CurrentBalance.Amount, reserved);
        if (amount > free)
        {
            throw new FundInsufficientFreeFundsException(Math.Max(free, 0m));
        }

        fund.Reserve(account.WalletId, account.Id, account.CurrencyId, amount);
    }
}

/// <summary>
/// Resolves the account of a reserve or release request (ADR-0013 §10): the account itself, or — the deprecated form —
/// the only account of the wallet (400 account-required for a wallet with several accounts).
/// </summary>
public sealed class FundAccountResolver(IWalletBalanceGateway walletBalanceGateway)
{
    public async Task<AccountBalanceInfo> ResolveAsync(Guid? accountId, Guid? walletId, CancellationToken cancellationToken)
    {
        if (accountId is { } id)
        {
            var account = await walletBalanceGateway.GetAccountAsync(new AccountId(id), cancellationToken)
                ?? throw new FundAccountNotFoundException();
            if (walletId is { } expectedWallet && account.WalletId.Value != expectedWallet)
            {
                throw new FundAccountWalletMismatchException();
            }

            return account;
        }

        if (walletId is not { } wallet)
        {
            throw new FundAccountRequiredException();
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(new WalletId(wallet), cancellationToken);
        return accounts.Count switch
        {
            0 => throw new FundWalletNotFoundException(),
            1 => accounts[0],
            _ => throw new FundAccountRequiredException(),
        };
    }

    /// <summary>
    /// The account read again after the wallet lock was taken (its balance may have changed meanwhile). The gateway reads
    /// the database, not a copy tracked by <see cref="ResolveAsync"/> (review W3 C1).
    /// </summary>
    public async Task<AccountBalanceInfo> ReloadAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken) ?? throw new FundAccountNotFoundException();
}

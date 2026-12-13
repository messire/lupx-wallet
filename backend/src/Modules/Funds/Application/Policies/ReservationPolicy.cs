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
    public async Task ReserveAsync(
        Fund fund,
        AccountBalanceInfo account,
        decimal amount,
        CancellationToken cancellationToken,
        FundReserveReason reason = FundReserveReason.Manual,
        FundContributionExecutionId? executionId = null)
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

        fund.Reserve(account.WalletId, account.Id, account.CurrencyId, amount, reason, executionId);
    }
}

/// <summary>
/// Resolves the account of a reserve or release request (issue #46, Р3: the account is required — the deprecated
/// "the only account of the wallet" form of ADR-0013 §10 is removed).
/// </summary>
public sealed class FundAccountResolver(IWalletBalanceGateway walletBalanceGateway)
{
    public async Task<AccountBalanceInfo> ResolveAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken) ?? throw new FundAccountNotFoundException();

    /// <summary>
    /// The account read again after the wallet lock was taken (its balance may have changed meanwhile). The gateway reads
    /// the database, not a copy tracked by <see cref="ResolveAsync"/> (review W3 C1).
    /// </summary>
    public async Task<AccountBalanceInfo> ReloadAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken) ?? throw new FundAccountNotFoundException();
}

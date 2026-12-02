using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// IWalletBalanceGateway (ADR-0001, ADR-0013 §3). Account members work on the Wallet aggregate, which checks the
/// account currency and raises WalletBalanceChanged/AccountAdded. The wallet-level members are the pre-stage-2
/// contract kept during W1: they work on <see cref="Wallet.DefaultAccount"/> (read) or on the account in the
/// delta currency (write) — for a single-account wallet exactly as before.
/// </summary>
public sealed class WalletBalanceGateway(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup) : IWalletBalanceGateway
{
    public async Task<WalletBalanceInfo?> GetAsync(WalletId id, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(id, cancellationToken);
        if (wallet is null)
        {
            return null;
        }

        var account = wallet.DefaultAccount;
        return new WalletBalanceInfo(
            wallet.Id, account.CurrencyId, account.InitialBalance, account.CurrentBalance,
            account.AccountingStartDate, wallet.IsArchived);
    }

    public async Task ApplyDeltaAsync(WalletId id, Money delta, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new WalletNotFoundException();

        wallet.ApplyBalanceDelta(delta);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<AccountBalanceInfo?> GetAccountAsync(AccountId id, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByAccountIdAsync(id, cancellationToken);
        return wallet is null ? null : ToInfo(wallet, wallet.GetAccount(id));
    }

    public async Task<IReadOnlyList<AccountBalanceInfo>> GetAccountsAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(walletId, cancellationToken);
        return wallet is null ? [] : wallet.Accounts.Select(a => ToInfo(wallet, a)).ToList();
    }

    public async Task<AccountBalanceInfo> EnsureAccountAsync(WalletId walletId, CurrencyId currencyId, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(walletId, cancellationToken)
            ?? throw new WalletNotFoundException();

        var existing = wallet.FindAccountByCurrency(currencyId);
        if (existing is not null)
        {
            if (!existing.IsArchived)
            {
                return ToInfo(wallet, existing);
            }

            // К10 = Б: an archived account of the currency is returned from the archive (AccountUnarchived).
            wallet.EnsureAccount(currencyId, existing.Id);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ToInfo(wallet, existing);
        }

        // A new account needs an active currency (ICurrencyLookup knows active currencies only, ADR-0004 §7).
        _ = await currencyLookup.GetAsync(currencyId, cancellationToken)
            ?? throw new CurrencyReferenceNotFoundException();

        var account = wallet.EnsureAccount(currencyId, AccountId.New());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToInfo(wallet, account);
    }

    public async Task ApplyAccountDeltaAsync(AccountId id, Money delta, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByAccountIdAsync(id, cancellationToken)
            ?? throw new AccountNotFoundException();

        wallet.ApplyAccountDelta(id, delta);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static AccountBalanceInfo ToInfo(Wallet wallet, Account account) => new(
        account.Id,
        wallet.Id,
        account.CurrencyId,
        account.InitialBalance,
        account.CurrentBalance,
        account.AccountingStartDate,
        account.IsArchived,
        wallet.IsArchived);
}

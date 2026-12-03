using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// IWalletBalanceGateway (ADR-0001, ADR-0013 §3). Account members work on the Wallet aggregate, which checks the
/// account currency and raises WalletBalanceChanged/AccountAdded/AccountUnarchived.
/// Freshness (review W3 C1): callers read an account before taking the wallet lock (to learn the lock key) and again
/// under it. Read members therefore return the current database state (no tracking), and write members refresh a copy
/// tracked earlier in the scope, so a delta is never applied to a balance read before a concurrent commit.
/// </summary>
public sealed class WalletBalanceGateway(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup) : IWalletBalanceGateway
{
    public async Task<AccountBalanceInfo?> GetAccountAsync(AccountId id, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetSnapshotByAccountIdAsync(id, cancellationToken);
        return wallet is null ? null : ToInfo(wallet, wallet.GetAccount(id));
    }

    public async Task<IReadOnlyList<AccountBalanceInfo>> GetAccountsAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetSnapshotByIdAsync(walletId, cancellationToken);
        return wallet is null ? [] : wallet.Accounts.Select(a => ToInfo(wallet, a)).ToList();
    }

    public async Task<AccountBalanceInfo> EnsureAccountAsync(WalletId walletId, CurrencyId currencyId, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetCurrentByIdAsync(walletId, cancellationToken)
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
        var wallet = await repository.GetCurrentByAccountIdAsync(id, cancellationToken)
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

using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;

namespace LupexWallet.Wallets.Infrastructure;

public sealed class WalletBalanceGateway(IWalletRepository repository, IWalletsUnitOfWork unitOfWork) : IWalletBalanceGateway
{
    public async Task<WalletBalanceInfo?> GetAsync(WalletId id, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(id, cancellationToken);
        return wallet is null
            ? null
            : new WalletBalanceInfo(
                wallet.Id, wallet.CurrencyId, wallet.InitialBalance, wallet.CurrentBalance,
                wallet.AccountingStartDate, wallet.IsArchived);
    }

    public async Task ApplyDeltaAsync(WalletId id, Money delta, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new WalletNotFoundException();

        wallet.ApplyBalanceDelta(delta);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    // W0 stubs (ADR-0013 §3): account members are implemented in W1 (BE-A, Wallets).
    public Task<AccountBalanceInfo?> GetAccountAsync(AccountId id, CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletBalanceGateway.GetAccountAsync.");

    public Task<IReadOnlyList<AccountBalanceInfo>> GetAccountsAsync(WalletId walletId, CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletBalanceGateway.GetAccountsAsync.");

    public Task<AccountBalanceInfo> EnsureAccountAsync(WalletId walletId, CurrencyId currencyId, CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletBalanceGateway.EnsureAccountAsync.");

    public Task ApplyAccountDeltaAsync(AccountId id, Money delta, CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletBalanceGateway.ApplyAccountDeltaAsync.");
}

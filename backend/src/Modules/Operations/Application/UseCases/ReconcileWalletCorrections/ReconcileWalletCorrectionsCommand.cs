using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Recalculates every balance correction of every account of the wallet and brings each account's current balance
/// back to the invariant: initial balance + the effect of all non-deleted operations on the account and of the spill
/// parts taken from it, corrections included (ADR-0003, §6; ADR-0012 §1). Run at startup, so it also heals the data
/// left by earlier formats; changes nothing — no events, no audit — when everything already agrees.
/// </summary>
public sealed record ReconcileWalletCorrectionsCommand(Guid WalletId) : IRequest, ICommand<Unit>;

public sealed class ReconcileWalletCorrectionsCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<ReconcileWalletCorrectionsCommand>
{
    public async Task Handle(ReconcileWalletCorrectionsCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var accountIds = await repository.GetAccountIdsWithCorrectionsAsync(walletId, cancellationToken);
        if (accountIds.Count == 0)
        {
            return;
        }

        var reconciled = false;
        foreach (var accountId in accountIds)
        {
            var account = await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken);
            if (account is null)
            {
                continue;
            }

            reconciled = true;

            await correctionsReconciler.ReconcileAsync(accountId, [], cancellationToken);

            // The reconciler updated the tracked corrections; the expected balance follows from them.
            var corrections = await repository.GetCorrectionsAsync(accountId, cancellationToken);
            var regular = await repository.GetAccountLedgerAsync(accountId, [], null, cancellationToken);
            var expected = account.InitialBalance.Amount
                + regular.Sum(x => x.AppliedDelta)
                + corrections.Sum(x => x.AppliedDelta.Amount);

            var difference = expected - account.CurrentBalance.Amount;
            if (difference != 0m)
            {
                await walletBalanceGateway.ApplyAccountDeltaAsync(accountId, new Money(difference, account.CurrencyId), cancellationToken);
            }
        }

        if (reconciled)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }
}

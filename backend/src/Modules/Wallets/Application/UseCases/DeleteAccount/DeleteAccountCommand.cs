using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// DELETE /wallets/{walletId}/accounts/{accountId} (ADR-0012 М16, К8; ADR-0013 §9). Only an account without
/// history (operations and spill parts, soft-deleted included — IAccountHistorySource), not the last one (and,
/// К10 «Б»: not the last not archived one) and without a reserve of an active fund (IAccountReservationProbe). The primary account — only with NewPrimaryAccountId (ADR-0032 §1).
/// Snapshots and stated-balance corrections are removed by the subscribers of AccountRemoved in this transaction.
/// </summary>
public sealed record DeleteAccountCommand(Guid WalletId, Guid AccountId, Guid? NewPrimaryAccountId = null) : IRequest, ICommand<Unit>;

public sealed class DeleteAccountCommandHandler(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    IEnumerable<IAccountHistorySource> historySources,
    IEnumerable<IAccountReservationProbe> reservationProbes) : IRequestHandler<DeleteAccountCommand>
{
    public async Task Handle(DeleteAccountCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var accountId = new AccountId(request.AccountId);

        // Subscribers take this lock in the same transaction; Funds takes it before reserving.
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var wallet = await repository.GetByIdAsync(walletId, cancellationToken)
            ?? throw new WalletNotFoundException();
        _ = wallet.GetAccount(accountId);

        var hasHistory = await historySources.AnyHasHistoryAsync(accountId, cancellationToken);
        var hasReservations = await reservationProbes.AnyHasActiveReservationsAsync(accountId, cancellationToken);

        wallet.RemoveAccount(
            accountId, hasHistory, hasReservations, request.NewPrimaryAccountId is { } next ? new AccountId(next) : null);

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

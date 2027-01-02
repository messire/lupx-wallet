using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// POST /wallets/{walletId}/accounts/{accountId}/archive (ADR-0012 М16, К8; ADR-0013 §9). A reserve of an
/// active fund blocks archiving (as for a wallet, ADR-0010 §4); the last not archived account is not archived
/// (К10 «Б»); the primary account only with NewPrimaryAccountId (ADR-0032 §1). Repeated archiving returns the account unchanged.
/// </summary>
public sealed record ArchiveAccountCommand(Guid WalletId, Guid AccountId, Guid? NewPrimaryAccountId = null) : IRequest<AccountDto>, ICommand<AccountDto>;

public sealed class ArchiveAccountCommandHandler(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    IEnumerable<IAccountReservationProbe> reservationProbes,
    WalletViewBuilder viewBuilder) : IRequestHandler<ArchiveAccountCommand, AccountDto>
{
    public async Task<AccountDto> Handle(ArchiveAccountCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var accountId = new AccountId(request.AccountId);

        // Funds takes the same lock before reserving, so a reserve cannot slip in after the check.
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var wallet = await repository.GetByIdAsync(walletId, cancellationToken)
            ?? throw new WalletNotFoundException();
        var account = wallet.GetAccount(accountId);

        if (!account.IsArchived)
        {
            var hasReservations = await reservationProbes.AnyHasActiveReservationsAsync(accountId, cancellationToken);
            wallet.ArchiveAccount(accountId, hasReservations, ToAccountId(request.NewPrimaryAccountId));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await viewBuilder.BuildAccountAsync(account, cancellationToken);
    }

    private static AccountId? ToAccountId(Guid? id) => id is { } value ? new AccountId(value) : null;
}

using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// ADR-0010 §4, B9 (ADR-0013 §5): the expense of a fund spending or a linked loan payment was soft-deleted — the reserve
/// it released on each account comes back to the still active funds, oldest fund first, within the account's free funds
/// (balance − reserves of active funds on the account, after the deletion, in the account currency). What does not fit
/// stays released. An archived wallet or account gets nothing back: its reserve is always 0 (ADR-0010 §4; review
/// v0.4.0, R8; К8). Returns the restored total. Sent by the Funds subscriber to OperationDeleted; no HTTP endpoint.
/// </summary>
public sealed record RestoreLinkedReserveCommand(Guid OperationId) : IRequest<decimal>, ICommand<decimal>;

public sealed class RestoreLinkedReserveCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway) : IRequestHandler<RestoreLinkedReserveCommand, decimal>
{
    public async Task<decimal> Handle(RestoreLinkedReserveCommand request, CancellationToken cancellationToken)
    {
        var operationId = new OperationId(request.OperationId);
        var funds = await repository.GetActiveWithLinkedReleaseAsync(operationId, cancellationToken);
        if (funds.Count == 0)
        {
            return 0m;
        }

        // Wallet locks in a stable order (by wallet id), the accounts of one wallet under its lock.
        var accounts = funds
            // #157: the releases of addressed positions, per account; a general position is restored by #159.
            .SelectMany(f => f.LinkedReleases.Where(r => r.OperationId == operationId && r.Amount > 0m && r.AccountId != null))
            .Select(r => (r.WalletId, AccountId: r.AccountId!.Value))
            .Distinct()
            .OrderBy(x => x.WalletId.Value).ThenBy(x => x.AccountId.Value)
            .ToList();

        var restored = 0m;
        WalletId? locked = null;
        foreach (var (walletId, accountId) in accounts)
        {
            if (locked != walletId)
            {
                await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);
                locked = walletId;
            }

            var account = await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken);
            if (account is null || account.IsArchived || account.IsWalletArchived)
            {
                continue;
            }

            var reserved = await repository.GetReservedOnAccountAsync(accountId, cancellationToken);
            var free = ReservationCoverage.Free(account.CurrentBalance.Amount, reserved);

            // funds come oldest first (GetActiveWithLinkedReleaseAsync).
            foreach (var fund in funds)
            {
                if (free <= 0m)
                {
                    break;
                }

                var amount = fund.RestoreLinkedRelease(operationId, accountId, free);
                free -= amount;
                restored += amount;
            }
        }

        if (restored > 0m)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return restored;
    }
}

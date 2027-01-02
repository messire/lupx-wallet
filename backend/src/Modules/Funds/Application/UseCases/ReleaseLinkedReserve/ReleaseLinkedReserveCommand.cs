using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// ADR-0032 §4, B9 (ADR-0013 §5; contract #159): a payment of loan X (<see cref="LoanId"/>), or a restored or edited spending of
/// fund F (<see cref="FundId"/>), releases the reserve of F, or of the active fund(s) linked to X (oldest first), by the
/// distribution of <see cref="PaymentReleaseService"/> — addressed positions on the paying accounts by their parts, then general
/// positions of the wallet within the rest of the payment; other funds and wallets are never touched. The lines replace the
/// previous distribution of the operation (an edit); a repeated request is a no-op (<see cref="PaymentReleaseContext.Intent"/>).
/// Returns the released total (a sum over currencies — only "anything released" is meaningful). Sent by the Funds subscribers to
/// LoanPaymentRecorded / OperationRestored / OperationUpdated; no HTTP endpoint (a new spending releases inside
/// RecordFundSpendingCommand through the same service).
/// </summary>
public sealed record ReleaseLinkedReserveCommand(Guid? FundId, Guid? LoanId, PaymentReleaseContext Context)
    : IRequest<decimal>, ICommand<decimal>;

public sealed class ReleaseLinkedReserveCommandHandler(
    IFundRepository repository, IFundsUnitOfWork unitOfWork, PaymentReleaseService releaseService)
    : IRequestHandler<ReleaseLinkedReserveCommand, decimal>
{
    public async Task<decimal> Handle(ReleaseLinkedReserveCommand request, CancellationToken cancellationToken)
    {
        if ((request.FundId is null) == (request.LoanId is null))
        {
            throw new InvalidOperationException("Exactly one of FundId and LoanId must be set.");
        }

        // Locks before the funds are read (ascending WalletId; re-entrant — Operations already holds the payment wallet's).
        await releaseService.LockAsync(request.Context.LockedWallets, cancellationToken);
        var funds = await repository.GetActiveLinkedAsync(request.FundId, request.LoanId, cancellationToken);
        if (funds.Count == 0)
        {
            return 0m;
        }

        // Saved also when nothing was released: the processed payment facts are kept. A repeat writes nothing.
        var outcome = await releaseService.ReleaseWithOutcomeAsync(request.Context, funds, cancellationToken);
        if (outcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return outcome.Amount;
    }
}

using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// ADR-0032 §4, §5 example 3 (ADR-0010 §4, B9; contract #159): the expense of a fund spending or a linked loan payment was
/// soft-deleted (or is no longer an expense) — every position of the still active funds gets back exactly what the operation
/// released from it, once, not limited by the free funds of an account (a deficit is allowed and shown by the coverage; this
/// supersedes the limit of ADR-0010 §4 / review v0.4.0 R8). An archived wallet or account gets nothing back; a mixed operation
/// is refused as a whole (<see cref="PaymentReleaseService.RestoreAsync"/>). Returns the restored total. Sent by the Funds
/// subscribers to OperationDeleted / OperationUpdated; no HTTP endpoint.
/// </summary>
public sealed record RestoreLinkedReserveCommand(Guid OperationId) : IRequest<decimal>, ICommand<decimal>;

public sealed class RestoreLinkedReserveCommandHandler(IFundsUnitOfWork unitOfWork, PaymentReleaseService releaseService)
    : IRequestHandler<RestoreLinkedReserveCommand, decimal>
{
    public async Task<decimal> Handle(RestoreLinkedReserveCommand request, CancellationToken cancellationToken)
    {
        // Saved also when nothing was restored but the payment facts are marked cancelled. A repeat writes nothing.
        var outcome = await releaseService.RestoreWithOutcomeAsync(new OperationId(request.OperationId), cancellationToken);
        if (outcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return outcome.Amount;
    }
}

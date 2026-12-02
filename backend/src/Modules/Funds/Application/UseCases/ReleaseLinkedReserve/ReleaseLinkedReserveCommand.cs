using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// ADR-0010 §4, B9 (ADR-0013 §5): a spending of fund F (<see cref="FundId"/>) or a payment of loan X (<see cref="LoanId"/>)
/// from wallet W releases the reserve of F, or of the active fund(s) linked to X, on every account of W the expense
/// touched — on each account not more than the expense's part on it (<see cref="Shares"/>, account currency) and not
/// more than each allocation. Several linked funds are released oldest first. What each fund released is kept per
/// <see cref="OperationId"/> and account, so deleting the expense can bring it back (<see cref="RestoreLinkedReserveCommand"/>).
/// Returns the released total (a sum over accounts of different currencies — only "anything released" is meaningful).
/// Sent by the Funds subscribers to LoanPaymentRecorded / OperationRestored; no HTTP endpoint (a new spending releases
/// the reserve inside RecordFundSpendingCommand).
/// </summary>
public sealed record ReleaseLinkedReserveCommand(
    Guid? FundId, Guid? LoanId, Guid WalletId, Guid OperationId, IReadOnlyList<LinkedReleaseShare> Shares)
    : IRequest<decimal>, ICommand<decimal>;

/// <param name="Amount">What to release on the account, in the account currency (&gt; 0).</param>
/// <param name="PaymentAmount">
/// The expense's part on the account when it differs from <paramref name="Amount"/> (a restored payment releases less,
/// review v0.4.0 R3). What a fund keeps as released by the operation on the account never exceeds it (R4). Null — Amount.
/// </param>
public sealed record LinkedReleaseShare(AccountId AccountId, decimal Amount, decimal? PaymentAmount = null);

public sealed class ReleaseLinkedReserveCommandHandler(IFundRepository repository, IFundsUnitOfWork unitOfWork)
    : IRequestHandler<ReleaseLinkedReserveCommand, decimal>
{
    public async Task<decimal> Handle(ReleaseLinkedReserveCommand request, CancellationToken cancellationToken)
    {
        if ((request.FundId is null) == (request.LoanId is null))
        {
            throw new InvalidOperationException("Exactly one of FundId and LoanId must be set.");
        }

        if (request.Shares.Any(s => s.Amount <= 0m))
        {
            throw new FundAmountMustBePositiveException();
        }

        if (request.Shares.Count == 0)
        {
            return 0m;
        }

        var walletId = new WalletId(request.WalletId);
        var operationId = new OperationId(request.OperationId);
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var funds = await repository.GetActiveLinkedAsync(request.FundId, request.LoanId, cancellationToken);

        var released = 0m;
        foreach (var share in request.Shares)
        {
            var remaining = share.Amount;
            foreach (var fund in funds)
            {
                if (remaining == 0m)
                {
                    break;
                }

                remaining -= fund.ReleaseForPayment(walletId, share.AccountId, operationId, remaining, share.PaymentAmount ?? share.Amount);
            }

            released += share.Amount - remaining;
        }

        if (released > 0m)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return released;
    }
}

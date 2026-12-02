using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/spendings (ADR-0010 §4, B13; the former debt repayment): in one transaction creates a regular
/// expense from a wallet in the fund currency (through Operations — balance, history, audit as POST /operations),
/// links it to the fund and releases the fund's reserve on that wallet, not more than the allocation (B9). What was
/// released is kept per operation (FundLinkedRelease), so a soft delete of the expense brings it back
/// (RestoreLinkedReserveCommand). A wallet without a reserve of the fund is allowed (open question 4, variant A).
/// </summary>
public sealed record RecordFundSpendingCommand(Guid FundId, Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly SpendingDate)
    : IRequest<FundDto>, ICommand<FundDto>;

public sealed class RecordFundSpendingCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    PaymentFactsReader factsReader,
    FundSpendingRecorder spendingRecorder,
    FundViewBuilder viewBuilder) : IRequestHandler<RecordFundSpendingCommand, FundDto>
{
    public async Task<FundDto> Handle(RecordFundSpendingCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var operationTypeId = new OperationTypeId(request.OperationTypeId);

        // Serializes reserve changes on the wallet (ReservationPolicy); re-entrant for the operation recorder.
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        var facts = await factsReader.ReadAsync(fund.Spendings.Select(s => s.OperationId), cancellationToken);
        var counted = FundViewBuilder.CountedSpent(fund, facts);

        var walletCurrency = await spendingRecorder.ValidateAsync(walletId, operationTypeId, request.SpendingDate, cancellationToken);
        fund.EnsureCanAcceptSpending(new Money(request.Amount, walletCurrency), counted);

        var operation = await spendingRecorder.RecordAsync(walletId, operationTypeId, request.Amount, request.SpendingDate, cancellationToken);
        fund.RecordSpending(operation.OperationId, walletId, new Money(operation.Amount, operation.CurrencyId), operation.OperationDate, counted);
        fund.ReleaseForPayment(walletId, operation.OperationId, operation.Amount);

        // Two concurrent spendings of the fund both touch UpdatedAt: the second save fails with
        // FundModifiedConcurrentlyException (409) and its whole transaction, the operation included, rolls back.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}

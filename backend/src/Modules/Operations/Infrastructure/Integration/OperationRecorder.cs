using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Infrastructure;

public sealed class OperationRecorder(ISender sender) : IOperationRecorder
{
    public Task<RecordedOperation> RecordAsync(
        WalletId walletId, OperationTypeId operationTypeId, decimal amount, DateOnly operationDate,
        CancellationToken cancellationToken) =>
        RecordAsync(new OperationRecordRequest(walletId, operationTypeId, CurrencyId: null, amount, operationDate, Parts: null), cancellationToken);

    /// <summary>
    /// Runs the regular CreateOperation use case (ADR-0012 §2, М17, К9): the account of the currency (created when
    /// missing), the spill computed or the explicit parts validated exactly as POST /operations.
    /// </summary>
    public async Task<RecordedOperation> RecordAsync(OperationRecordRequest request, CancellationToken cancellationToken)
    {
        // The nested command joins the caller's ambient TransactionScope (TransactionBehavior uses Required).
        var dto = await sender.Send(
            new CreateOperationCommand(
                request.WalletId.Value, request.OperationTypeId.Value, request.Amount, request.OperationDate, AdjustmentMode: null,
                request.CurrencyId?.Value, request.Parts),
            cancellationToken);

        return new RecordedOperation(
            new OperationId(dto.Id), new WalletId(dto.WalletId), new CurrencyId(dto.CurrencyId), dto.Amount, dto.OperationDate,
            new AccountId(dto.AccountId), dto.SpillParts.Select(OperationFactsLookup.ToFact).ToList());
    }
}

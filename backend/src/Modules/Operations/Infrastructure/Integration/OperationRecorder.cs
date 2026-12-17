using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Infrastructure;

public sealed class OperationRecorder(ISender sender) : IOperationRecorder
{
    /// <summary>
    /// Runs the regular CreateOperation use case (ADR-0012 §2, М17, К9): the account of the currency (created when
    /// missing), the spill computed or the explicit parts validated exactly as POST /operations. The kind is the behavior
    /// of the type (an income or an expense; a delta adjustment is refused — it needs an adjustment mode).
    /// </summary>
    public async Task<RecordedOperation> RecordAsync(OperationRecordRequest request, CancellationToken cancellationToken)
    {
        // The nested command joins the caller's ambient TransactionScope (TransactionBehavior uses Required).
        var dto = await sender.Send(
            new CreateOperationCommand(
                request.WalletId.Value, request.OperationTypeId.Value, request.Amount, request.OperationDate, AdjustmentMode: null,
                request.CurrencyId.Value, request.Parts, request.Description),
            cancellationToken);

        return new RecordedOperation(
            new OperationId(dto.Id), dto.Kind, dto.Amount, new CurrencyId(dto.CurrencyId), dto.OperationDate,
            dto.Postings.Select(p => p.ToFact()).ToList());
    }
}

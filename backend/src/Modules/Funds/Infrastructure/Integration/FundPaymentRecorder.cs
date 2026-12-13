using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned port <see cref="IFundPaymentRecorder"/> (release blocker #96).</summary>
public sealed class FundPaymentRecorder(FundSpendingWorkflow workflow) : IFundPaymentRecorder
{
    public async Task<RecordedOperation> RecordAsync(FundPaymentRequest request, CancellationToken cancellationToken)
    {
        var (_, operation) = await workflow.RunAsync(
            new FundSpendingInput(
                request.FundId, request.WalletId, request.OperationTypeId, request.Amount, request.PaymentDate, request.CurrencyId,
                request.ManualRate, request.Parts),
            cancellationToken);
        return operation;
    }
}

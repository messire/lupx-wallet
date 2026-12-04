using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-16 (docs/api/openapi.yaml: DELETE /transfers/{id}) — soft delete of the transfer: one transaction with both postings
/// (ADR-0002, §3; ADR-0014 §3). The same as DELETE /operations/{id} for a transaction of kind Transfer; any other kind is "not found".
/// </summary>
public sealed record DeleteTransferCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteTransferCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<DeleteTransferCommand>
{
    public async Task Handle(DeleteTransferCommand request, CancellationToken cancellationToken) =>
        await OperationLifecycle.DeleteAsync(
            repository, unitOfWork, walletBalanceGateway, correctionsReconciler, new OperationId(request.Id),
            OperationKind.Transfer, cancellationToken);
}

using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-16 (docs/api/openapi.yaml: POST /transfers/{id}/restore) — revokes soft deletion of the transfer (one transaction),
/// re-applying both postings (ADR-0002, §3; ADR-0014 §3).
/// </summary>
public sealed record RestoreTransferCommand(Guid Id) : IRequest<TransferDto>, ICommand<TransferDto>;

public sealed class RestoreTransferCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<RestoreTransferCommand, TransferDto>
{
    public async Task<TransferDto> Handle(RestoreTransferCommand request, CancellationToken cancellationToken) =>
        TransferDto.FromDomain(await OperationLifecycle.RestoreAsync(
            repository, unitOfWork, walletBalanceGateway, correctionsReconciler, new OperationId(request.Id),
            OperationKind.Transfer, cancellationToken));
}

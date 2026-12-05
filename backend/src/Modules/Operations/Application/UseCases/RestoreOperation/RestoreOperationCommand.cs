using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-14, UC-16 (docs/api/openapi.yaml: POST /operations/{id}/restore) — revokes soft deletion of a transaction of any
/// kind but a correction (a transfer — as a whole) and re-applies its postings. Date, type activity and archival are
/// deliberately not re-checked: restoration is always possible (ADR-0002, §3).
/// </summary>
public sealed record RestoreOperationCommand(Guid Id) : IRequest<OperationDto>, ICommand<OperationDto>;

public sealed class RestoreOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<RestoreOperationCommand, OperationDto>
{
    public async Task<OperationDto> Handle(RestoreOperationCommand request, CancellationToken cancellationToken) =>
        OperationDto.FromDomain(await OperationLifecycle.RestoreAsync(
            repository, unitOfWork, walletBalanceGateway, correctionsReconciler, new OperationId(request.Id), requiredKind: null,
            cancellationToken));
}

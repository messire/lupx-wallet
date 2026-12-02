using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>UC-14 (docs/api/openapi.yaml: DELETE /operations/{id}) — soft delete with any date (ADR-0002, §3).</summary>
public sealed record DeleteOperationCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<DeleteOperationCommand>
{
    public async Task Handle(DeleteOperationCommand request, CancellationToken cancellationToken)
    {
        var operationId = new OperationId(request.Id);

        var walletId = await repository.FindWalletIdAsync(operationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {request.Id} не найдена.");
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var operation = await repository.GetByIdAsync(operationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {request.Id} не найдена.");

        // Moved to another wallet between the lookup and the lock: the held lock is the wrong one.
        if (operation.WalletId != walletId)
        {
            throw new RecordModifiedConcurrentlyException();
        }

        // Domain invariants (not a correction, not a transfer leg, not already deleted) run before the wallet is touched.
        operation.SoftDelete();

        // One net delta per account (C and the spill parts): the reversal plus the change of the account's corrections.
        await new AccountBalanceChanges().Add(operation, -1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

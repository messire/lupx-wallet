using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-14, UC-16 (docs/api/openapi.yaml: DELETE /operations/{id}) — soft delete of a transaction of any kind but a
/// correction, any date (ADR-0002, §3); a transfer is deleted as a whole.
/// </summary>
public sealed record DeleteOperationCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<DeleteOperationCommand>
{
    public async Task Handle(DeleteOperationCommand request, CancellationToken cancellationToken) =>
        await OperationLifecycle.DeleteAsync(
            repository, unitOfWork, walletBalanceGateway, correctionsReconciler, new OperationId(request.Id), requiredKind: null,
            cancellationToken);
}

/// <summary>Soft delete and restore shared by /operations and /transfers (one aggregate, ADR-0014 §3).</summary>
public static class OperationLifecycle
{
    /// <param name="requiredKind">The transaction must be of this kind (else "not found"); null — any kind.</param>
    public static async Task<Operation> DeleteAsync(
        IOperationRepository repository,
        IOperationsUnitOfWork unitOfWork,
        IWalletBalanceGateway walletBalanceGateway,
        IAccountCorrectionsReconciler correctionsReconciler,
        OperationId id,
        OperationKind? requiredKind,
        CancellationToken cancellationToken)
    {
        var operation = await LoadAsync(repository, unitOfWork, id, requiredKind, cancellationToken);

        // Domain invariants (not a correction, not already deleted) run before any wallet is touched.
        operation.SoftDelete();

        // One net delta per account (every posting): the reversal plus the change of the account's corrections.
        // An account created by a transfer (К7) stays: the transaction is its history.
        await new AccountBalanceChanges().Add(operation, -1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return operation;
    }

    /// <param name="requiredKind">The transaction must be of this kind (else "not found"); null — any kind.</param>
    public static async Task<Operation> RestoreAsync(
        IOperationRepository repository,
        IOperationsUnitOfWork unitOfWork,
        IWalletBalanceGateway walletBalanceGateway,
        IAccountCorrectionsReconciler correctionsReconciler,
        OperationId id,
        OperationKind? requiredKind,
        CancellationToken cancellationToken)
    {
        var operation = await LoadAsync(repository, unitOfWork, id, requiredKind, cancellationToken);

        operation.Restore();

        // One net delta per account (the postings as stored — not recomputed, К10: no unarchiving): the restored effect
        // plus the change of the account's corrections.
        await new AccountBalanceChanges().Add(operation, 1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return operation;
    }

    private static async Task<Operation> LoadAsync(
        IOperationRepository repository, IOperationsUnitOfWork unitOfWork, OperationId id, OperationKind? requiredKind,
        CancellationToken cancellationToken)
    {
        var operation = await LockedOperationLoader.LoadAsync(repository, unitOfWork, id, [], cancellationToken);
        return requiredKind is { } kind && operation.Kind != kind
            ? throw new KeyNotFoundException($"{kind} {id.Value} не найден.")
            : operation;
    }
}

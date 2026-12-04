using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Loads a transaction for a command under the locks of its wallets (ADR-0014 §6): the wallets of all its postings are
/// found without tracking, the locks of those wallets and of <c>additionalWalletIds</c> (the wallets the command moves it
/// to) are taken in ascending order, and only then the aggregate is loaded. If a posting moved to a wallet that is not
/// locked between the lookup and the lock, the held locks are the wrong ones — the command fails with 409.
/// </summary>
public static class LockedOperationLoader
{
    public static async Task<Operation> LoadAsync(
        IOperationRepository repository,
        IOperationsUnitOfWork unitOfWork,
        OperationId id,
        IReadOnlyCollection<WalletId> additionalWalletIds,
        CancellationToken cancellationToken)
    {
        var walletIds = await repository.FindWalletIdsAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {id.Value} не найдена.");

        var locked = walletIds.Concat(additionalWalletIds).ToHashSet();
        await unitOfWork.AcquireWalletLocksAsync(locked, cancellationToken);

        var operation = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {id.Value} не найдена.");

        if (!operation.WalletIds.All(locked.Contains))
        {
            throw new RecordModifiedConcurrentlyException();
        }

        return operation;
    }
}

using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Narrow port published by Operations for a command of another module that must decide on facts which nobody may change
/// before its commit (ADR-0026 §6: a loan schedule write checks the payment facts it was confirmed against). Reads the
/// transactions like <see cref="IOperationFactsLookup.GetByIdsAsync"/> after taking a share row lock on each of them in
/// ascending id order; an edit, a soft delete or a restore of such a transaction waits for the caller's commit, and a change
/// committed before the lock is seen. Must be called inside the caller's command transaction (TransactionBehavior).
/// </summary>
public interface IOperationFactLocks
{
    Task<IReadOnlyList<OperationFact>> GetByIdsForShareAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken);
}

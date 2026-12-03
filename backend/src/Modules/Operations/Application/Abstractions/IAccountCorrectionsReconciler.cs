using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Recalculates the balance corrections of an account inside a command, before its changes are
/// saved (ADR-0003, §6: the amounts are recalculated in the same transaction as the change; ADR-0012 §1:
/// stated balances belong to an account).
/// </summary>
public interface IAccountCorrectionsReconciler
{
    /// <summary>
    /// Recalculates every correction of the account from its journal (operations on the account and spill parts
    /// taken from it) and returns the total change of the correction amounts, which the caller adds to the account
    /// balance delta. <paramref name="pendingOperations"/> are the operations the command created or changed and
    /// has not saved yet (in their current in-memory state); their persisted versions are ignored.
    /// Returns zero without reading the journal when the account has no corrections.
    /// </summary>
    Task<decimal> ReconcileAsync(
        AccountId accountId, IReadOnlyCollection<Operation> pendingOperations, CancellationToken cancellationToken);
}

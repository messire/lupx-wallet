namespace LupexWallet.ReferenceData.Application;

public interface IReferenceDataUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Exclusive lock for changing the active state of one currency code (activation, removal): waits until
    /// every other transaction that holds the lock for the same code, shared or exclusive, has ended, and keeps
    /// it until the ambient transaction ends (an advisory transaction lock; without a transaction it is
    /// released at once). After it the "is the code active" and usage checks see what the others committed, so
    /// a loser of an activation race reuses or reports the existing currency instead of failing on the unique
    /// index of the code (a failed statement aborts the transaction, so it could not recover inside a wallet
    /// command), and a removal cannot interleave with a wallet that is being created on the currency.
    /// </summary>
    Task LockCurrencyCodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Shared form of <see cref="LockCurrencyCodeAsync"/> for a transaction that starts using an already active
    /// currency: such transactions do not block each other, but wait for a pending removal or activation and
    /// are waited for by it. Must not be taken before an exclusive lock on the same code in one transaction.
    /// </summary>
    Task LockCurrencyCodeSharedAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0018 §1: exclusive lock on the operation-type tree of <paramref name="behavior"/> until the ambient transaction
    /// ends (an advisory transaction lock). Every tree mutation (create, move, rename, archive, restore, merge, delete)
    /// takes it before reading the tree, so it validates against the state committed by the others — two concurrent
    /// moves cannot build a cycle and two siblings cannot get the same name.
    /// </summary>
    Task LockOperationTypeTreeAsync(LupexWallet.SharedKernel.OperationKind behavior, CancellationToken cancellationToken);

    /// <summary>
    /// Shared form of <see cref="LockOperationTypeTreeAsync"/> for a transaction of another module that starts
    /// referencing a type of the tree (an operation, a plan, a fund spending, a loan payment, a budget category member;
    /// review #65 M1): such transactions do not block each other, but a merge/archive of the tree waits for them to
    /// commit and they wait for it — so the type's «active» check and the new reference cannot slip between a merge's
    /// re-pointing of the references and its commit. Must not be taken before the exclusive lock in one transaction.
    /// </summary>
    Task LockOperationTypeTreeSharedAsync(LupexWallet.SharedKernel.OperationKind behavior, CancellationToken cancellationToken);
}

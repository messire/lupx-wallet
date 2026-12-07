using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Application;

// ADR-0018 §1, §4 and ADR-0001 §2 (way d): narrow consumer-facing ports declared by ReferenceData — the owner of the
// operation-type hierarchy — and implemented by the owners of the references in their own Infrastructure. ReferenceData
// never reads or writes the tables of another module; every write runs inside the ambient transaction of the command
// (TransactionBehavior), so a failure anywhere rolls back the whole merge.

/// <summary>Operations: transactions that refer to operation types (soft-deleted included).</summary>
public interface IOperationTypeOperationsPort
{
    /// <summary>Transactions of each type: not deleted and soft-deleted, separately. Missing ids have zero counts.</summary>
    Task<IReadOnlyDictionary<OperationTypeId, OperationTypeOperationCount>> CountAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken);

    /// <summary>
    /// Re-points every transaction of <paramref name="sourceId"/> (soft-deleted included) to <paramref name="targetId"/>;
    /// amounts, dates, postings and balances are untouched. Returns the number of transactions re-pointed.
    /// </summary>
    Task<int> ReassignAsync(OperationTypeId sourceId, OperationTypeId targetId, CancellationToken cancellationToken);
}

public sealed record OperationTypeOperationCount(int Active, int Deleted)
{
    public static readonly OperationTypeOperationCount Zero = new(0, 0);

    public int Total => Active + Deleted;
}

/// <summary>Planning: planned transactions of operation types (finished included).</summary>
public interface IOperationTypePlansPort
{
    Task<IReadOnlyList<OperationTypePlanReference>> ListAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken);

    /// <summary>Re-points every plan of <paramref name="sourceId"/> to <paramref name="targetId"/>; returns their number.</summary>
    Task<int> ReassignAsync(OperationTypeId sourceId, OperationTypeId targetId, CancellationToken cancellationToken);
}

/// <param name="Name">Display name of the plan (its description, or a generated one).</param>
/// <param name="IsActive">The plan is not finished.</param>
public sealed record OperationTypePlanReference(Guid PlanId, OperationTypeId OperationTypeId, string Name, bool IsActive);

/// <summary>Budgeting: the expense category an operation type belongs to (one at most, ADR-0010 §5).</summary>
public interface IOperationTypeBudgetMembershipPort
{
    Task<IReadOnlyDictionary<OperationTypeId, OperationTypeBudgetCategory>> GetAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken);
}

public sealed record OperationTypeBudgetCategory(Guid Id, string Name);

/// <summary>
/// Read-only port published by ReferenceData for other modules (ADR-0001): the hierarchy of operation types —
/// Operations (list filter by branch) and Reporting (totals by branch, ADR-0017) resolve parents and descendants here.
/// </summary>
public interface IOperationTypeTreeLookup
{
    /// <summary>All operation types (archived included) with their parents.</summary>
    Task<IReadOnlyList<OperationTypeTreeNode>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The node and all its descendants (archived included); empty when the node does not exist.</summary>
    Task<IReadOnlyList<OperationTypeId>> GetBranchIdsAsync(OperationTypeId rootId, CancellationToken cancellationToken);
}

/// <param name="Name">Display name of the node (spending-plan scope, ADR-0019 §3); empty when the caller did not read it.</param>
public sealed record OperationTypeTreeNode(OperationTypeId Id, OperationTypeId? ParentId, OperationKind Behavior, bool IsActive, string Name = "");

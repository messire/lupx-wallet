using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>Storage of FinancialPlan aggregates and their immutable revisions (ADR-0020 §5); deleted plans are never returned.</summary>
public interface IFinancialPlanRepository
{
    void Add(FinancialPlan plan);

    void AddRevision(FinancialPlanRevision revision);

    Task<FinancialPlan?> GetAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>Locks the plan row until the transaction ends, so commands on one plan run one after another.</summary>
    Task<FinancialPlan?> GetForUpdateAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>The Active plan (tracked), or null.</summary>
    Task<FinancialPlan?> GetActiveForUpdateAsync(CancellationToken cancellationToken);

    /// <summary>The Active plan without tracking, or null.</summary>
    Task<FinancialPlan?> GetActiveAsync(CancellationToken cancellationToken);

    /// <summary>All non-deleted plans: active first, then by the first month descending, then by creation descending.</summary>
    Task<IReadOnlyList<FinancialPlan>> ListAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<FinancialPlanRevision>> ListRevisionsAsync(FinancialPlanId id, CancellationToken cancellationToken);

    Task<FinancialPlanRevision?> GetRevisionAsync(FinancialPlanId id, int number, CancellationToken cancellationToken);

    /// <summary>
    /// The transaction-scoped lock of plan activation: two activations (of any plans) run one after another, so at most one plan
    /// is Active (the unique partial index is the last line of defence).
    /// </summary>
    Task AcquireActivationLockAsync(CancellationToken cancellationToken);
}

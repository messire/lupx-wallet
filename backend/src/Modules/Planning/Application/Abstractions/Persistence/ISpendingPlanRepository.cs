using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>Storage of SpendingPlan aggregates (ADR-0019 §1); soft-deleted plans are never returned.</summary>
public interface ISpendingPlanRepository
{
    void Add(SpendingPlan plan);

    Task<SpendingPlan?> GetAsync(SpendingPlanId id, CancellationToken cancellationToken);

    /// <summary>Locks the plan row until the transaction ends, so commands on one plan run one after another.</summary>
    Task<SpendingPlan?> GetForUpdateAsync(SpendingPlanId id, CancellationToken cancellationToken);

    /// <summary>All non-deleted plans, by StartDate descending, then by creation descending.</summary>
    Task<IReadOnlyList<SpendingPlan>> ListAsync(CancellationToken cancellationToken);
}

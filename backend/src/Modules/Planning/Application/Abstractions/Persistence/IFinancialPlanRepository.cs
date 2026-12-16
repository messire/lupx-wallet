using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Storage of FinancialPlan aggregates and their immutable history (ADR-0024 §1–2, #114); deleted plans are never returned.
/// </summary>
public interface IFinancialPlanRepository
{
    void Add(FinancialPlan plan);

    void AddRevision(FinancialPlanRevision revision);

    Task<FinancialPlan?> GetAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>Locks the plan row until the transaction ends, so commands on one plan run one after another.</summary>
    Task<FinancialPlan?> GetForUpdateAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>All non-deleted plans: open first, then archived; by the first month descending, then by creation descending.</summary>
    Task<IReadOnlyList<FinancialPlan>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The open (non-archived, non-deleted) plans whose period intersects [<paramref name="from"/>, <paramref name="to"/>].</summary>
    Task<IReadOnlyList<FinancialPlan>> ListOpenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<FinancialPlanRevision>> ListRevisionsAsync(FinancialPlanId id, CancellationToken cancellationToken);

    Task<FinancialPlanRevision?> GetRevisionAsync(FinancialPlanId id, int number, CancellationToken cancellationToken);

    /// <summary>The captured intents of a plan (ADR-0024 §5), read-only.</summary>
    Task<IReadOnlyList<FinancialPlanIntent>> ListIntentsAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>The captured intents of the months from <paramref name="fromMonth"/> on, tracked for the capture.</summary>
    Task<List<FinancialPlanIntent>> ListIntentsForCaptureAsync(FinancialPlanId id, DateOnly fromMonth, CancellationToken cancellationToken);

    void AddIntent(FinancialPlanIntent intent);

    void RemoveIntent(FinancialPlanIntent intent);

    /// <summary>The non-deleted plans (archived too) whose last month is not closed on <paramref name="asOf"/> (ADR-0024 §5).</summary>
    Task<IReadOnlyList<FinancialPlan>> ListWithOpenMonthAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0024 §2 (#114): whether the plan ever had entries — an approved revision or a TemplateChanged/MonthChanged history
    /// record (then its period, currency and scope are locked even if it is empty now).
    /// </summary>
    Task<bool> HadContentAsync(FinancialPlanId id, CancellationToken cancellationToken);

    /// <summary>The plans that ever had entries (<see cref="HadContentAsync"/> for the list, one query).</summary>
    Task<IReadOnlySet<FinancialPlanId>> ListIdsWithContentAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The transaction-scoped lock of plan periods (ADR-0024 §2): every create and every change of a period or scope runs one
    /// after another, so the overlap check sees the committed plans (the trigger takes the same lock).
    /// </summary>
    Task AcquirePeriodLockAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The other open plans of <paramref name="scope"/> occupying a month of [<paramref name="from"/>, <paramref name="to"/>],
    /// with the months of the overlap (empty — the period is free).
    /// </summary>
    Task<IReadOnlyList<FinancialPlanPeriodConflict>> ListPeriodConflictsAsync(
        FinancialPlanId exceptId, FinancialPlanScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

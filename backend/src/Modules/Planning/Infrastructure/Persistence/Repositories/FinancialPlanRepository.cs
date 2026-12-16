using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

public sealed class FinancialPlanRepository(PlanningDbContext dbContext) : IFinancialPlanRepository
{
    /// <summary>
    /// Key of the transaction advisory lock of plan periods (ADR-0024 §2; any constant distinct from the wallet locks' space).
    /// The same number is in the trigger function of the migration OpenFinancialPlans — keep them equal.
    /// </summary>
    public const long PeriodLockKey = 0x4C57_4650_5045_5244; // "LWFPPERD"

    private IQueryable<FinancialPlan> Live => dbContext.FinancialPlans.Where(p => p.DeletedAt == null);

    public void Add(FinancialPlan plan) => dbContext.FinancialPlans.Add(plan);

    public void AddRevision(FinancialPlanRevision revision) => dbContext.FinancialPlanRevisions.Add(revision);

    public Task<FinancialPlan?> GetAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        Live.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<FinancialPlan?> GetForUpdateAsync(FinancialPlanId id, CancellationToken cancellationToken)
    {
        // Row lock held until the command's transaction ends (TransactionBehavior).
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM planning.financial_plans WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return await Live.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialPlan>> ListAsync(CancellationToken cancellationToken) =>
        await Live.AsNoTracking()
            .OrderBy(p => p.Status == FinancialPlanStatus.Open ? 0 : 1)
            .ThenByDescending(p => p.PeriodFrom).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialPlan>> ListOpenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await Live.AsNoTracking()
            .Where(p => p.Status == FinancialPlanStatus.Open && p.PeriodFrom <= to && p.PeriodTo >= from)
            .OrderBy(p => p.PeriodFrom).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialPlanRevision>> ListRevisionsAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        await dbContext.FinancialPlanRevisions.AsNoTracking().Where(r => r.FinancialPlanId == id).OrderBy(r => r.Number)
            .ToListAsync(cancellationToken);

    public Task<FinancialPlanRevision?> GetRevisionAsync(FinancialPlanId id, int number, CancellationToken cancellationToken) =>
        dbContext.FinancialPlanRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.FinancialPlanId == id && r.Number == number, cancellationToken);

    public async Task<IReadOnlyList<FinancialPlanIntent>> ListIntentsAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        await dbContext.FinancialPlanIntents.AsNoTracking().Where(i => i.FinancialPlanId == id)
            .OrderBy(i => i.Month).ThenBy(i => i.Kind).ThenBy(i => i.SourceId).ThenBy(i => i.OccurrenceKey)
            .ToListAsync(cancellationToken);

    public Task<List<FinancialPlanIntent>> ListIntentsForCaptureAsync(FinancialPlanId id, DateOnly fromMonth, CancellationToken cancellationToken) =>
        dbContext.FinancialPlanIntents.Where(i => i.FinancialPlanId == id && i.Month >= fromMonth).ToListAsync(cancellationToken);

    public void AddIntent(FinancialPlanIntent intent) => dbContext.FinancialPlanIntents.Add(intent);

    public void RemoveIntent(FinancialPlanIntent intent) => dbContext.FinancialPlanIntents.Remove(intent);

    public async Task<IReadOnlyList<FinancialPlan>> ListWithOpenMonthAsync(DateOnly asOf, CancellationToken cancellationToken) =>
        await Live.AsNoTracking().Where(p => p.PeriodTo >= asOf).OrderBy(p => p.PeriodFrom).ThenBy(p => p.Id).ToListAsync(cancellationToken);

    public Task<bool> HadContentAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        dbContext.FinancialPlanRevisions.AnyAsync(
            r => r.FinancialPlanId == id && (r.Kind == FinancialPlanRevisionKind.Approved
                                             || r.Action == FinancialPlanChangeAction.TemplateChanged
                                             || r.Action == FinancialPlanChangeAction.MonthChanged),
            cancellationToken);

    public async Task<IReadOnlySet<FinancialPlanId>> ListIdsWithContentAsync(CancellationToken cancellationToken) =>
        (await dbContext.FinancialPlanRevisions.AsNoTracking()
            .Where(r => r.Kind == FinancialPlanRevisionKind.Approved
                        || r.Action == FinancialPlanChangeAction.TemplateChanged
                        || r.Action == FinancialPlanChangeAction.MonthChanged)
            .Select(r => r.FinancialPlanId).Distinct().ToListAsync(cancellationToken))
        .ToHashSet();

    public Task AcquirePeriodLockAsync(CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({PeriodLockKey})", cancellationToken);

    public async Task<IReadOnlyList<FinancialPlanPeriodConflict>> ListPeriodConflictsAsync(
        FinancialPlanId exceptId, FinancialPlanScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var plans = await Live.AsNoTracking()
            .Where(p => p.Id != exceptId && p.Scope == scope && p.Status == FinancialPlanStatus.Open
                        && p.PeriodFrom <= to && p.PeriodTo >= from)
            .OrderBy(p => p.PeriodFrom).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        return plans.Select(p => FinancialPlanPeriods.Conflict(p, from, to)).ToList();
    }
}

using LupexWallet.Planning.Domain;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Builds <see cref="PlanScheduleItem"/>s from plans through <see cref="PlannedOccurrenceReader"/> with a passed
/// <c>asOf</c> (issue #58, ADR-0017 §2, §5, §8). Pure over the loaded plans and operation facts; the storage read is
/// in Planning.Infrastructure.PlanScheduleSource.
/// </summary>
public sealed class PlanScheduleReader(PlannedOccurrenceReader reader)
{
    public async Task<IReadOnlyList<PlanScheduleItem>> ListScheduleAsync(
        IReadOnlyCollection<PlannedTransaction> plans, DateOnly from, DateOnly to, DateOnly asOf, CancellationToken cancellationToken)
    {
        var occurrences = await reader.ProjectAsync(plans, from, to, asOf, keepSkippedOfFinishedPlans: true, cancellationToken);
        return occurrences.Select(x => ToItem(x.Plan, x.Occurrence)).ToList();
    }

    public async Task<IReadOnlyList<PlanScheduleItem>> ListOutstandingBeforeAsync(
        IReadOnlyCollection<PlannedTransaction> plans, DateOnly before, DateOnly asOf, CancellationToken cancellationToken)
    {
        var active = plans.Where(p => p.IsActive).ToList();
        if (active.Count == 0 || before == DateOnly.MinValue)
        {
            return [];
        }

        // No lower bound: from the earliest start date, or an earlier date an occurrence was moved to.
        var from = active
            .SelectMany(p => p.Overrides.Select(o => o.MovedToDate).OfType<DateOnly>().Append(p.StartDate))
            .Min();
        var to = before.AddDays(-1);
        if (from > to)
        {
            return [];
        }

        var occurrences = await reader.ProjectAsync(active, from, to, asOf, keepSkippedOfFinishedPlans: false, cancellationToken);
        return occurrences
            .Where(x => x.Occurrence.ExpectedAmount > 0)
            .Select(x => ToItem(x.Plan, x.Occurrence))
            .ToList();
    }

    /// <summary>ADR-0017 §5: the parts of the identity assigned + overpaid = executed + remaining + cancelled.</summary>
    public static PlanScheduleItem ToItem(PlannedTransaction plan, PlannedOccurrence occurrence)
    {
        var planned = occurrence.PlannedAmount;
        var executed = occurrence.ExecutedAmount;
        var isCancelled = !plan.IsActive || occurrence.Status == PlannedOccurrenceStatus.Skipped;

        return new PlanScheduleItem(
            plan.Id,
            occurrence.OccurrenceDate,
            occurrence.EffectiveDate,
            plan.OperationTypeId,
            plan.Direction == PlannedDirection.Income ? PlanScheduleDirection.Income : PlanScheduleDirection.Expense,
            plan.CurrencyId,
            plan.WalletId,
            plan.IsActive ? PlanScheduleStatus.Active : PlanScheduleStatus.Finished,
            occurrence.Status switch
            {
                PlannedOccurrenceStatus.Expected => PlanScheduleOccurrenceStatus.Expected,
                PlannedOccurrenceStatus.PartiallyExecuted => PlanScheduleOccurrenceStatus.PartiallyExecuted,
                PlannedOccurrenceStatus.Executed => PlanScheduleOccurrenceStatus.Executed,
                PlannedOccurrenceStatus.Skipped => PlanScheduleOccurrenceStatus.Skipped,
                _ => throw new ArgumentOutOfRangeException(nameof(occurrence), occurrence.Status, "Unknown occurrence status."),
            },
            planned,
            executed,
            occurrence.ExpectedAmount,
            CancelledAmount: isCancelled ? Math.Max(0m, planned - executed) : 0m,
            OverpaidAmount: Math.Max(0m, executed - planned),
            occurrence.IsOverdue,
            occurrence.IsMoved,
            occurrence.IsAmountChanged,
            occurrence.Executions
                .Select(e => new PlanScheduleExecution(e.OperationId, e.Amount, IsCounted: !e.IsOperationDeleted))
                .ToList())
        {
            LoanId = plan.LoanId,
            LoanLinkState = plan.LoanLinkState is { } state ? (PlanScheduleLoanLinkState)(int)state : null,
            FundId = plan.FundId,
        };
    }
}

using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Breakdowns of the financial plan for the matrix and the calendar (ADR-0017 §11; FinancialPlanMonthRow,
/// FinancialPlanScheduleDay, FinancialPlanSchedulePlanTotals): the same valued items as the totals, grouped
/// differently, so that the client never adds money up (ADR-0011 п. 9). Only items of the scope (InScope) are grouped;
/// an item without a rate is counted in ExcludedItemCount and is not in any sum, exactly as in the totals.
/// </summary>
public static class FinancialPlanBreakdown
{
    /// <summary>
    /// Matrix rows of the segment [<paramref name="from"/>, <paramref name="to"/>]: one row per (direction, operation type)
    /// and per loan. <paramref name="movements"/> are the movements of the trajectory (InScope only).
    /// </summary>
    public static IReadOnlyList<PlanMonthRow> MonthRows(
        IReadOnlyList<PlanScheduleItemResult> items,
        IReadOnlyList<PlanActualItem> actual,
        IReadOnlyList<PlanForecastMovement> movements,
        DateOnly from,
        DateOnly to,
        DateOnly asOf)
    {
        var rows = new Dictionary<RowKey, RowBuilder>();

        RowBuilder Row(RowKey key)
        {
            if (!rows.TryGetValue(key, out var row))
            {
                row = new RowBuilder();
                rows[key] = row;
            }

            return row;
        }

        foreach (var item in items.Where(i => i.ScopeMembership == PlanScopeMembership.InScope
                                              && i.SourceType != PlanScheduleSourceType.LoanUnscheduled
                                              && i.EffectiveDate >= from && i.EffectiveDate <= to))
        {
            var row = Row(item.SourceType == PlanScheduleSourceType.LoanScheduleItem
                ? RowKey.Loan(item.Direction, item.LoanId!.Value)
                : RowKey.Type(item.Direction, item.OperationTypeId));
            if (item.IsValued)
            {
                row.Assigned += item.Assigned.ConvertedAmount!.Value;
                row.Executed += item.Executed.ConvertedAmount!.Value;
                row.Remaining += item.Remaining.ConvertedAmount!.Value;
            }
        }

        // A loan payment is shown in its loan row, never a second time in the row of its operation type.
        foreach (var fact in actual.Where(a => a.OperationDate >= from && a.OperationDate <= to))
        {
            var row = Row(fact.LoanId is { } loanId ? RowKey.Loan(fact.Kind, loanId) : RowKey.Type(fact.Kind, fact.OperationTypeId));
            if (fact.Amount.ConvertedAmount is { } converted)
            {
                row.Actual += converted;
            }
        }

        var start = from > asOf ? from : asOf;
        foreach (var movement in movements.Where(m => m.ScopeMembership == PlanScopeMembership.InScope
                                                      && m.ProjectionDate >= start && m.ProjectionDate <= to))
        {
            var row = Row(movement.SourceType == PlanScheduleSourceType.LoanScheduleItem
                ? RowKey.Loan(movement.Direction, movement.LoanId!.Value)
                : RowKey.Type(movement.Direction, movement.OperationTypeId));
            row.Forecast += movement.Amount.ConvertedAmount!.Value;
        }

        return rows
            .OrderBy(r => r.Key.Direction)
            .ThenBy(r => r.Key.GroupKind)
            .ThenBy(r => r.Key.OperationTypeId?.Value ?? r.Key.LoanId?.Value ?? Guid.Empty)
            .Select(r => new PlanMonthRow(
                r.Key.GroupKind, r.Key.Direction, r.Key.OperationTypeId, r.Key.LoanId,
                r.Value.Assigned, r.Value.Executed, r.Value.Remaining, r.Value.Actual, r.Value.Forecast))
            .ToList();
    }

    /// <summary>Daily aggregates of the calendar: every effective date of the given items that has items of the scope.</summary>
    public static IReadOnlyList<PlanScheduleDay> Days(IEnumerable<PlanScheduleItemResult> items) =>
        InScopeDated(items)
            .GroupBy(i => i.EffectiveDate!.Value)
            .OrderBy(g => g.Key)
            .Select(g => new PlanScheduleDay(g.Key, PlanScheduleTotals.Of(g), g.Count(), g.Count(i => !i.IsValued)))
            .ToList();

    /// <summary>Totals per planned transaction of the scope (the calendar filter "one plan").</summary>
    public static IReadOnlyList<PlanSchedulePlanTotals> ByPlan(IEnumerable<PlanScheduleItemResult> items) =>
        InScopeDated(items)
            .Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence)
            .GroupBy(i => i.PlannedTransactionId!.Value)
            .OrderBy(g => g.Min(i => i.EffectiveDate!.Value))
            .ThenBy(g => g.Key.Value)
            .Select(g => new PlanSchedulePlanTotals(g.Key, PlanScheduleTotals.Of(g), g.Count(i => !i.IsValued)))
            .ToList();

    private static IEnumerable<PlanScheduleItemResult> InScopeDated(IEnumerable<PlanScheduleItemResult> items) =>
        items.Where(i => i.ScopeMembership == PlanScopeMembership.InScope
                         && i.SourceType != PlanScheduleSourceType.LoanUnscheduled
                         && i.EffectiveDate is not null);

    private readonly record struct RowKey(PlanRowGroupKind GroupKind, PlanDirection Direction, OperationTypeId? OperationTypeId, LoanId? LoanId)
    {
        public static RowKey Type(PlanDirection direction, OperationTypeId? operationTypeId) =>
            new(PlanRowGroupKind.OperationType, direction, operationTypeId, null);

        public static RowKey Loan(PlanDirection direction, LoanId loanId) => new(PlanRowGroupKind.Loan, direction, null, loanId);
    }

    private sealed class RowBuilder
    {
        public decimal Assigned { get; set; }
        public decimal Executed { get; set; }
        public decimal Remaining { get; set; }
        public decimal Actual { get; set; }
        public decimal Forecast { get; set; }
    }
}

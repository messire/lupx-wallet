using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>
/// PlannedTransaction events (ADR-0010 §6, §8). Audit subscribes to all of them; plan-level events use
/// the ChangeTracker diff, occurrence-level events carry their own old/new values because overrides and
/// executions are child rows that the root diff does not see.
/// </summary>
public sealed record PlannedTransactionCreated(PlannedTransactionId PlannedTransactionId) : DomainEvent;

/// <summary>
/// The plan fields changed. <see cref="RemovedOverrides"/> — overrides of dates that left the schedule and were
/// dropped by the change (child rows the root diff does not see; ADR-0010 §8). Empty for any other change.
/// </summary>
public sealed record PlannedTransactionUpdated(PlannedTransactionId PlannedTransactionId) : DomainEvent
{
    public IReadOnlyList<OccurrenceOverrideSnapshot> RemovedOverrides { get; init; } = [];
}

/// <summary>Values of an occurrence override at the moment it was removed.</summary>
public sealed record OccurrenceOverrideSnapshot(DateOnly OccurrenceDate, bool IsSkipped, DateOnly? MovedToDate, decimal? Amount);

/// <summary>The explicit loan link (loan id and state) changed (ADR-0020 §2, R1b); the values are in the root diff.</summary>
public sealed record PlannedTransactionLoanLinkChanged(PlannedTransactionId PlannedTransactionId) : DomainEvent;

/// <summary>The explicit fund link (the plan is a payment of the fund goal) changed (ADR-0020 §2, R1b).</summary>
public sealed record PlannedTransactionFundLinkChanged(PlannedTransactionId PlannedTransactionId) : DomainEvent;

public sealed record PlannedTransactionFinished(PlannedTransactionId PlannedTransactionId) : DomainEvent;

public sealed record PlannedTransactionDeleted(PlannedTransactionId PlannedTransactionId) : DomainEvent;

public sealed record PlannedOccurrenceSkipped(PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate) : DomainEvent;

public sealed record PlannedOccurrenceUnskipped(PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate) : DomainEvent;

/// <param name="OldEffectiveDate">Effective date before the move.</param>
/// <param name="NewEffectiveDate">Effective date after the move (the original date when the move is undone).</param>
public sealed record PlannedOccurrenceMoved(
    PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate, DateOnly OldEffectiveDate, DateOnly NewEffectiveDate) : DomainEvent;

/// <param name="OldAmount">Overridden amount before; null — the plan amount was used.</param>
/// <param name="NewAmount">Overridden amount after; null — back to the plan amount.</param>
public sealed record PlannedOccurrenceAmountChanged(
    PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate, decimal? OldAmount, decimal? NewAmount) : DomainEvent;

/// <summary>
/// The amount of an occurrence and all following ones changed (ADR-0010 §6, В12). <see cref="RemovedChanges"/> —
/// later amount changes replaced by this one; <see cref="ResetOverrides"/> — overrides from this date on whose
/// own amount was reset (child rows the root diff does not see; ADR-0010 §8).
/// </summary>
/// <param name="OldAmount">Plan amount of the occurrence before the change, without its own override.</param>
public sealed record PlannedAmountChangedFrom(
    PlannedTransactionId PlannedTransactionId, DateOnly EffectiveFrom, decimal OldAmount, decimal NewAmount) : DomainEvent
{
    public IReadOnlyList<PlannedAmountChangeSnapshot> RemovedChanges { get; init; } = [];
    public IReadOnlyList<OccurrenceOverrideSnapshot> ResetOverrides { get; init; } = [];
}

public sealed record PlannedAmountChangeSnapshot(DateOnly EffectiveFrom, decimal Amount);

public sealed record PlannedOccurrenceExecuted(
    PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate, OperationId OperationId, decimal Amount) : DomainEvent;

// ---- SpendingPlan (ADR-0019 §8): audit uses the ChangeTracker diff of the plan row ----

public sealed record SpendingPlanCreated(SpendingPlanId SpendingPlanId) : DomainEvent;

public sealed record SpendingPlanUpdated(SpendingPlanId SpendingPlanId) : DomainEvent;

public sealed record SpendingPlanFinished(SpendingPlanId SpendingPlanId) : DomainEvent;

public sealed record SpendingPlanDeleted(SpendingPlanId SpendingPlanId) : DomainEvent;

// ---- FinancialPlan (ADR-0020 §5, R4): audit uses the ChangeTracker diff of the plan row (template/overrides are jsonb columns) ----

public sealed record FinancialPlanCreated(FinancialPlanId FinancialPlanId) : DomainEvent;

public sealed record FinancialPlanUpdated(FinancialPlanId FinancialPlanId) : DomainEvent;

public sealed record FinancialPlanTemplateChanged(FinancialPlanId FinancialPlanId, DateOnly EffectiveFrom) : DomainEvent;

public sealed record FinancialPlanMonthChanged(FinancialPlanId FinancialPlanId, DateOnly Month) : DomainEvent;

public sealed record FinancialPlanActivated(FinancialPlanId FinancialPlanId) : DomainEvent;

public sealed record FinancialPlanArchived(FinancialPlanId FinancialPlanId) : DomainEvent;

public sealed record FinancialPlanApproved(FinancialPlanId FinancialPlanId, int Revision) : DomainEvent;

public sealed record FinancialPlanDeleted(FinancialPlanId FinancialPlanId) : DomainEvent;

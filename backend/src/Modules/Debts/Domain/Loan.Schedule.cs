namespace LupexWallet.Debts.Domain;

/// <summary>
/// Schedule writes of a loan (ADR-0026 §3–§6, issue #121). Every write is planned first by a pure function of the current
/// state and one snapshot of the counted payments (<c>Plan*</c> — the server preview uses the same functions), then applied.
/// Common rules of all writes: the loan is active (not cancelled, not repaid); the amount to repay becomes Σ schedule; the
/// paid part of every item is protected (same position and date, a fully paid item keeps its amount, a partly paid one is
/// not below its paid part, FIFO gives every such item the same paid part again); the new total is not below the counted
/// payments; a legacy loan is written only with an explicit acceptance of the new invariant (reconciliation).
/// </summary>
public sealed partial class Loan
{
    /// <summary>
    /// Legacy record (ADR-0026 §7): an existing loan whose stored amount to repay differs from Σ schedule, or whose schedule is
    /// empty. Derived, not stored: the first accepted schedule write makes it consistent and it never becomes legacy again.
    /// </summary>
    public bool IsLegacy => LegacyKind is not null;

    public LoanLegacyKind? LegacyKind =>
        _schedule.Count == 0 ? Domain.LoanLegacyKind.EmptySchedule
        : _schedule.Sum(x => x.Amount) != _amountToRepay ? Domain.LoanLegacyKind.Mismatch
        : null;

    /// <summary>Why the amount of the item cannot be changed now (null — it can); the same checks as <see cref="PlanAmountChange"/>.</summary>
    public LoanScheduleAmountUnavailableReason? AmountChangeUnavailableReason(LoanScheduleItemState item, decimal countedPaid) =>
        IsCancelled ? LoanScheduleAmountUnavailableReason.LoanCancelled
        : Status(countedPaid) == ObligationStatus.Repaid ? LoanScheduleAmountUnavailableReason.LoanRepaid
        : item.IsExecuted ? LoanScheduleAmountUnavailableReason.ItemExecuted
        : item.Status == LoanScheduleItemStatus.Paid ? LoanScheduleAmountUnavailableReason.ItemPaid
        : null;

    /// <summary>
    /// Plans «change the payment amount» (ADR-0026 §3): <paramref name="amount"/> replaces the full planned amount of the target
    /// item (Single) or of the target and every following open item in (DueDate, Position) order (ThisAndFollowing). Dates,
    /// positions and the number of items never change; an item that already has this amount is not affected (a change with
    /// no affected item writes nothing). Statuses and paid parts come from one snapshot taken before the change.
    /// Any affected item below its paid part rejects the whole change. ADR-0026 §10: an executed item is Paid — it cannot be the
    /// target and ThisAndFollowing skips it like a fully paid item (counted in <c>ExcludedPaidCount</c>).
    /// </summary>
    public LoanScheduleChangePlan PlanAmountChange(
        int position, decimal amount, LoanScheduleAmountScope scope, decimal countedPaid, DateOnly today)
    {
        if (amount <= 0m)
        {
            throw new LoanScheduleItemAmountMustBePositiveException();
        }

        EnsureScheduleEditable(countedPaid);
        var before = EvaluateSchedule(countedPaid, today);
        var targetIndex = before.ToList().FindIndex(x => x.Position == position);
        if (targetIndex < 0)
        {
            throw new LoanSchedulePositionNotFoundException(position);
        }

        if (before[targetIndex].IsExecuted)
        {
            throw new LoanScheduleItemExecutedException();
        }

        if (before[targetIndex].Status == LoanScheduleItemStatus.Paid)
        {
            throw new LoanScheduleItemNotOpenException();
        }

        var candidates = scope == LoanScheduleAmountScope.Single ? [before[targetIndex]] : before.Skip(targetIndex).ToList();
        var affected = candidates.Where(x => x.Status != LoanScheduleItemStatus.Paid).ToList();
        var excludedPaid = candidates.Count - affected.Count;

        var belowPaid = affected.Where(x => amount < x.PaidAmount).ToList();
        if (belowPaid.Count > 0)
        {
            throw new LoanScheduleAmountBelowPaidException(belowPaid.Max(x => x.PaidAmount));
        }

        // Only items whose amount really changes are affected (review #121 R-121-3): the same amount changes nothing.
        var affectedPositions = affected.Where(x => x.Amount != amount).Select(x => x.Position).ToHashSet();
        var entries = OrderedSchedule()
            .Select(x => affectedPositions.Contains(x.Position) ? x with { Amount = amount } : x)
            .ToList();
        return BuildPlan(LoanScheduleChangeKind.Amount, before, entries, affectedPositions, excludedPaid, countedPaid, today);
    }

    /// <summary>
    /// Plans an explicit structure edit (ADR-0026 §5, PUT schedule): items with a position are existing items (dates and
    /// amounts may change), items without one are new (positions never used by the loan, ADR-0026 §4), missing items are removed. Paid
    /// parts are protected; an empty schedule is rejected. An executed item (ADR-0026 §10) keeps its flag and is protected
    /// like a fully paid one (position, date and amount); a new item is never executed.
    /// </summary>
    public LoanScheduleChangePlan PlanReplace(IReadOnlyList<LoanScheduleItemInput> items, decimal countedPaid, DateOnly today)
    {
        if (items.Count == 0)
        {
            throw new LoanScheduleEmptyException();
        }

        if (items.Any(x => x.Amount <= 0m))
        {
            throw new LoanScheduleItemAmountMustBePositiveException();
        }

        EnsureScheduleEditable(countedPaid);
        var current = _schedule.ToDictionary(x => x.Position);
        var given = items.Where(x => x.Position is not null).Select(x => x.Position!.Value).ToList();
        if (given.Distinct().Count() != given.Count || given.Any(p => !current.ContainsKey(p)))
        {
            throw new LoanScheduleUnknownPositionException();
        }

        var before = EvaluateSchedule(countedPaid, today);
        var next = NextFreePosition();
        var entries = items
            .Select(x => new LoanScheduleEntry(x.DueDate, x.Amount)
            {
                Position = x.Position ?? next++,
                IsExecuted = x.Position is { } p && current[p].IsExecuted,
            })
            .OrderBy(x => x.DueDate).ThenBy(x => x.Position)
            .ToList();

        var affected = entries
            .Where(x => !current.TryGetValue(x.Position, out var old) || old.DueDate != x.DueDate || old.Amount != x.Amount)
            .Select(x => x.Position)
            .Concat(current.Keys.Except(entries.Select(x => x.Position)))
            .ToHashSet();
        return BuildPlan(LoanScheduleChangeKind.Structure, before, entries, affected, 0, countedPaid, today);
    }

    /// <summary>
    /// Plans «fill the schedule» of a legacy loan with an empty schedule (ADR-0026 §7): the whole schedule from the terms; all
    /// counted payments are spread over it FIFO; the new total is not below them.
    /// </summary>
    public LoanScheduleChangePlan PlanFill(LoanScheduleTerms terms, decimal countedPaid, DateOnly today)
    {
        EnsureScheduleEditable(countedPaid);
        if (_schedule.Count > 0)
        {
            throw new LoanScheduleNotEmptyException();
        }

        var offset = NextFreePosition();
        var entries = terms.Generate().Select(x => x with { Position = x.Position + offset }).ToList();
        return BuildPlan(
            LoanScheduleChangeKind.Fill, [], entries, entries.Select(x => x.Position).ToHashSet(), 0, countedPaid, today);
    }

    /// <summary>Changes the payment amount (see <see cref="PlanAmountChange"/>) and applies it.</summary>
    public LoanScheduleChangePlan ChangeScheduleAmount(
        int position, decimal amount, LoanScheduleAmountScope scope, decimal countedPaid, DateOnly today, bool acceptLegacyReconciliation)
    {
        var plan = PlanAmountChange(position, amount, scope, countedPaid, today);
        Apply(plan, acceptLegacyReconciliation);
        return plan;
    }

    /// <summary>Replaces the schedule structure (see <see cref="PlanReplace"/>) and applies it.</summary>
    public LoanScheduleChangePlan ReplaceSchedule(
        IReadOnlyList<LoanScheduleItemInput> items, decimal countedPaid, DateOnly today, bool acceptLegacyReconciliation)
    {
        var plan = PlanReplace(items, countedPaid, today);
        Apply(plan, acceptLegacyReconciliation);
        return plan;
    }

    /// <summary>Fills the empty schedule of a legacy loan (see <see cref="PlanFill"/>) and applies it.</summary>
    public LoanScheduleChangePlan FillSchedule(
        LoanScheduleTerms terms, decimal countedPaid, DateOnly today, bool acceptLegacyReconciliation)
    {
        var plan = PlanFill(terms, countedPaid, today);
        Apply(plan, acceptLegacyReconciliation);
        return plan;
    }

    private void Apply(LoanScheduleChangePlan plan, bool acceptLegacyReconciliation)
    {
        if (plan.IsLegacy && !acceptLegacyReconciliation)
        {
            throw new LoanLegacyReconciliationRequiredException();
        }

        // Nothing changes (review #121 R-121-3): no write, no event, no audit entry. A legacy loan is still reconciled.
        if (!plan.IsLegacy && plan.AffectedCount == 0)
        {
            return;
        }

        var previous = OrderedSchedule();
        _schedule.Clear();
        _schedule.AddRange(plan.NewSchedule);
        _nextSchedulePosition = NextFreePosition();
        _amountToRepay = plan.After.AmountToRepay;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanScheduleChanged(Id, previous, OrderedSchedule()));
    }

    /// <summary>A position never used by this loan (ADR-0026 §4): new items never reuse the position of a removed one.</summary>
    private int NextFreePosition() =>
        Math.Max(_nextSchedulePosition, _schedule.Count == 0 ? 0 : _schedule.Max(x => x.Position) + 1);

    private void EnsureScheduleEditable(decimal countedPaid)
    {
        EnsureActive();
        if (Status(countedPaid) == ObligationStatus.Repaid)
        {
            throw new LoanRepaidException();
        }
    }

    private LoanScheduleChangePlan BuildPlan(
        LoanScheduleChangeKind kind,
        IReadOnlyList<LoanScheduleItemState> before,
        IReadOnlyList<LoanScheduleEntry> entries,
        IReadOnlySet<int> affected,
        int excludedPaid,
        decimal countedPaid,
        DateOnly today)
    {
        // Σ schedule is the amount to repay: exact or a 400 (review #121 R1/R2), checked before any other arithmetic.
        var newTotal = LoanScheduleAmounts.ExactTotal(entries.Select(x => x.Amount));
        var ordered = entries.OrderBy(x => x.DueDate).ThenBy(x => x.Position).ToList();
        var after = LoanScheduleCalculator.Evaluate(ordered, countedPaid, today);
        var paid = Math.Max(0m, countedPaid);

        // Paid parts are protected: every item paid (fully or partly) in the snapshot keeps its position and date, a fully
        // paid one its amount, and the recomputed FIFO gives it the same paid part (no insertion before it, no renumbering).
        // ADR-0026 §10: an executed item is protected the same way and stays executed.
        var afterByPosition = after.ToDictionary(x => x.Position);
        foreach (var old in before.Where(x => x.PaidAmount > 0m || x.IsExecuted))
        {
            if (!afterByPosition.TryGetValue(old.Position, out var now)
                || now.DueDate != old.DueDate
                || (old.Status == LoanScheduleItemStatus.Paid && now.Amount != old.Amount)
                || now.IsExecuted != old.IsExecuted
                || now.PaidAmount != old.PaidAmount)
            {
                throw now is not null && !old.IsExecuted && now.Amount < old.PaidAmount
                    ? new LoanScheduleAmountBelowPaidException(old.PaidAmount)
                    : new LoanSchedulePaidItemProtectedException();
            }
        }

        var executedBefore = before.Where(x => x.IsExecuted).Sum(x => x.Amount);
        var executedAfter = ordered.Where(x => x.IsExecuted).Sum(x => x.Amount);
        if (newTotal - executedAfter < paid)
        {
            throw new LoanScheduleOverpaymentException(paid);
        }

        var beforeByPosition = before.ToDictionary(x => x.Position);
        var rows = after
            .Select(x => beforeByPosition.TryGetValue(x.Position, out var old)
                ? new LoanScheduleChangeRow(x.Position, old.DueDate, old.Amount, x.DueDate, x.Amount, x.PaidAmount, x.Status, affected.Contains(x.Position)) { IsExecuted = x.IsExecuted }
                : new LoanScheduleChangeRow(x.Position, null, null, x.DueDate, x.Amount, x.PaidAmount, x.Status, true))
            .Concat(before
                .Where(x => !afterByPosition.ContainsKey(x.Position))
                .Select(x => new LoanScheduleChangeRow(x.Position, x.DueDate, x.Amount, null, null, 0m, null, true)))
            .ToList();

        return new LoanScheduleChangePlan(
            kind,
            ordered,
            rows,
            affected.Count,
            excludedPaid,
            new LoanScheduleTotals(_amountToRepay, before.Sum(x => x.Amount), paid, Math.Max(0m, _amountToRepay - paid - executedBefore))
            {
                ExecutedAmount = executedBefore,
            },
            new LoanScheduleTotals(newTotal, newTotal, paid, Math.Max(0m, newTotal - paid - executedAfter))
            {
                ExecutedAmount = executedAfter,
            },
            LegacyKind);
    }
}

/// <summary>Scope of «change the payment amount» (ADR-0026 §3).</summary>
public enum LoanScheduleAmountScope
{
    /// <summary>Only the chosen item.</summary>
    Single,

    /// <summary>The chosen item and every following open item (individual amounts are overwritten).</summary>
    ThisAndFollowing,
}

/// <summary>Why a legacy loan is legacy (ADR-0026 §7).</summary>
public enum LoanLegacyKind
{
    /// <summary>The schedule is empty — «fill the schedule» is the way to the new model.</summary>
    EmptySchedule,

    /// <summary>The stored amount to repay differs from Σ schedule.</summary>
    Mismatch,
}

/// <summary>Why the amount of a schedule item cannot be changed (ADR-0026 §3).</summary>
public enum LoanScheduleAmountUnavailableReason
{
    ItemPaid,

    /// <summary>ADR-0026 §10: the item is executed (settled at creation without payments).</summary>
    ItemExecuted,

    LoanCancelled,
    LoanRepaid,
}

public enum LoanScheduleChangeKind
{
    Amount,
    Structure,
    Fill,
}

/// <summary>An item of an explicit schedule edit: Position null — a new item.</summary>
public sealed record LoanScheduleItemInput(int? Position, DateOnly DueDate, decimal Amount);

/// <summary>
/// Totals of a loan before/after a schedule write. Remaining before follows the stored amount to repay (the old rule for legacy);
/// remaining = max(0, amount to repay − paid − <see cref="ExecutedAmount"/>) (ADR-0026 §10).
/// </summary>
public sealed record LoanScheduleTotals(decimal AmountToRepay, decimal ScheduledAmount, decimal PaidAmount, decimal RemainingAmount)
{
    /// <summary>Σ executed items (settled at creation without payments).</summary>
    public decimal ExecutedAmount { get; init; }
}

/// <summary>
/// An item of a schedule write plan: old and new values (null — added/removed), the paid part and status after the write
/// (FIFO of the same counted payments), whether the write affects it.
/// </summary>
public sealed record LoanScheduleChangeRow(
    int Position,
    DateOnly? OldDueDate,
    decimal? OldAmount,
    DateOnly? NewDueDate,
    decimal? NewAmount,
    decimal PaidAmount,
    LoanScheduleItemStatus? Status,
    bool Affected)
{
    /// <summary>ADR-0026 §10: the item is executed (kept as is by every write).</summary>
    public bool IsExecuted { get; init; }
}

/// <summary>
/// The result of planning a schedule write (ADR-0026 §3): the new schedule (positions kept), the rows for the preview, the
/// number of affected items and of excluded fully paid ones, totals before/after, the legacy kind of the loan before the write
/// (non-null — the write is a reconciliation and needs an explicit acceptance).
/// </summary>
public sealed record LoanScheduleChangePlan(
    LoanScheduleChangeKind Kind,
    IReadOnlyList<LoanScheduleEntry> NewSchedule,
    IReadOnlyList<LoanScheduleChangeRow> Rows,
    int AffectedCount,
    int ExcludedPaidCount,
    LoanScheduleTotals Before,
    LoanScheduleTotals After,
    LoanLegacyKind? LegacyKind)
{
    public bool IsLegacy => LegacyKind is not null;
}

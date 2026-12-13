using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>
/// PlannedTransaction aggregate (ADR-0010 §6): a future income or expense, one-off or recurring.
/// Occurrences are computed from the first date and the rule; only deviations (OccurrenceOverride)
/// and executions (OccurrenceExecution) are stored. Until executed, a plan changes no balance.
/// </summary>
public sealed class PlannedTransaction : AggregateRoot<PlannedTransactionId>
{
    public const int DescriptionMaxLength = 500;

    private readonly List<OccurrenceOverride> _overrides = [];
    private readonly List<OccurrenceExecution> _executions = [];
    private readonly List<PlannedAmountChange> _amountChanges = [];

    public OperationTypeId OperationTypeId { get; private set; }
    public PlannedDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Default wallet for execution; always in the plan currency.</summary>
    public WalletId? WalletId { get; private set; }

    public string? Description { get; private set; }
    public DateOnly StartDate { get; private set; }

    // RecurrenceRule is stored flat (one nullable column per part); null frequency — a one-off plan.
    public RecurrenceFrequency? RecurrenceFrequency { get; private set; }
    public int? RecurrenceInterval { get; private set; }
    public DateOnly? RecurrenceUntil { get; private set; }
    public int? RecurrenceCount { get; private set; }
    public int? RecurrenceDayOfMonth { get; private set; }

    /// <summary>Explicitly linked loan (ADR-0020 §2, R1b); with <see cref="LoanLinkState"/>. Null — no link.</summary>
    public LoanId? LoanId { get; private set; }

    /// <summary>State of the loan link, set only by the user; null when there is no link.</summary>
    public LoanLinkState? LoanLinkState { get; private set; }

    /// <summary>
    /// The plan is a payment of this fund goal (ADR-0020 §2, R1b): a forecast payment releases the fund reserve on the account
    /// of the plan wallet and currency. Null — not a fund payment.
    /// </summary>
    public FundId? FundId { get; private set; }

    /// <summary>The plan represents the loan schedule (Confirmed): not a second flow, separate execution is blocked.</summary>
    public bool RepresentsLoan => LoanLinkState == Domain.LoanLinkState.Confirmed;

    public PlannedTransactionStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public RecurrenceRule? Recurrence => RecurrenceFrequency is { } frequency
        ? RecurrenceRule.Create(frequency, RecurrenceInterval ?? 1, RecurrenceUntil, RecurrenceCount, RecurrenceDayOfMonth)
        : null;

    public IReadOnlyCollection<OccurrenceOverride> Overrides => _overrides.AsReadOnly();
    public IReadOnlyCollection<OccurrenceExecution> Executions => _executions.AsReadOnly();

    /// <summary>Amount changes from a date on (ADR-0010 §6, В12), in no particular order.</summary>
    public IReadOnlyCollection<PlannedAmountChange> AmountChanges => _amountChanges.AsReadOnly();

    public bool HasExecutions => _executions.Count > 0;
    public bool IsActive => Status == PlannedTransactionStatus.Active;

    private PlannedTransaction()
    {
        // Только для EF Core.
    }

    public static PlannedTransaction Create(
        PlannedTransactionId id,
        OperationTypeId operationTypeId,
        PlannedDirection direction,
        decimal amount,
        CurrencyId currencyId,
        WalletId? walletId,
        string? description,
        DateOnly startDate,
        RecurrenceRule? recurrence)
    {
        var now = DateTimeOffset.UtcNow;
        var plan = new PlannedTransaction
        {
            Id = id,
            Status = PlannedTransactionStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };

        plan.Apply(operationTypeId, direction, amount, currencyId, walletId, description, startDate, recurrence);
        plan.Raise(new PlannedTransactionCreated(id));
        return plan;
    }

    /// <summary>
    /// Replaces the plan fields. With executions, the currency and the direction are fixed and every
    /// executed occurrence must stay in the new schedule; overrides of dates that leave it are dropped.
    /// </summary>
    public void Update(
        OperationTypeId operationTypeId,
        PlannedDirection direction,
        decimal amount,
        CurrencyId currencyId,
        WalletId? walletId,
        string? description,
        DateOnly startDate,
        RecurrenceRule? recurrence)
    {
        EnsureActive();

        if (HasExecutions)
        {
            if (currencyId != CurrencyId)
            {
                throw new PlannedCurrencyChangeNotAllowedException();
            }

            if (direction != Direction)
            {
                throw new PlannedDirectionChangeNotAllowedException();
            }

            if (_executions.Any(e => !OccurrenceSchedule.IsOccurrence(startDate, recurrence, e.OccurrenceDate)))
            {
                throw new PlannedScheduleChangeConflictException();
            }
        }

        if (direction != PlannedDirection.Expense && (LoanId is not null || FundId is not null))
        {
            throw new PlannedLinkRequiresExpenseException();
        }

        Apply(operationTypeId, direction, amount, currencyId, walletId, description, startDate, recurrence);
        var removed = _overrides.Where(o => !IsOccurrence(o.OccurrenceDate)).ToList();
        _overrides.RemoveAll(removed.Contains);
        Touch();
        Raise(new PlannedTransactionUpdated(Id)
        {
            RemovedOverrides = removed
                .OrderBy(o => o.OccurrenceDate)
                .Select(o => new OccurrenceOverrideSnapshot(o.OccurrenceDate, o.IsSkipped, o.MovedToDate, o.Amount))
                .ToList(),
        });
    }

    /// <summary>
    /// Sets the explicit loan link (ADR-0020 §2, R1b). Cross-aggregate checks (the loan exists, its currency, compatible
    /// executions for Confirmed) are done by the caller. A Pending/Confirmed link and a fund link exclude each other.
    /// </summary>
    public void SetLoanLink(LoanId loanId, LoanLinkState state)
    {
        EnsureActive();
        if (Direction != PlannedDirection.Expense)
        {
            throw new PlannedLinkRequiresExpenseException();
        }

        if (FundId is not null && state is Domain.LoanLinkState.Pending or Domain.LoanLinkState.Confirmed)
        {
            throw new PlannedLinkConflictException("План связан с фондом — сначала уберите связь с фондом.");
        }

        if (LoanId == loanId && LoanLinkState == state)
        {
            return;
        }

        LoanId = loanId;
        LoanLinkState = state;
        Touch();
        Raise(new PlannedTransactionLoanLinkChanged(Id));
    }

    /// <summary>Removes the loan link; the plan becomes an independent flow.</summary>
    public void RemoveLoanLink()
    {
        if (LoanId is null)
        {
            return;
        }

        LoanId = null;
        LoanLinkState = null;
        Touch();
        Raise(new PlannedTransactionLoanLinkChanged(Id));
    }

    /// <summary>Marks the plan as a payment of the fund goal (ADR-0020 §2, R1b); the fund is checked by the caller.</summary>
    public void SetFundLink(FundId fundId)
    {
        EnsureActive();
        if (Direction != PlannedDirection.Expense)
        {
            throw new PlannedLinkRequiresExpenseException();
        }

        if (LoanLinkState is Domain.LoanLinkState.Pending or Domain.LoanLinkState.Confirmed)
        {
            throw new PlannedLinkConflictException("План связан с кредитом — сначала уберите связь с кредитом или отклоните её.");
        }

        if (FundId == fundId)
        {
            return;
        }

        FundId = fundId;
        Touch();
        Raise(new PlannedTransactionFundLinkChanged(Id));
    }

    /// <summary>Removes the fund link (also when the fund was deleted; allowed for a finished plan).</summary>
    public void RemoveFundLink()
    {
        if (FundId is null)
        {
            return;
        }

        FundId = null;
        Touch();
        Raise(new PlannedTransactionFundLinkChanged(Id));
    }

    public void Finish()
    {
        EnsureActive();
        var now = DateTimeOffset.UtcNow;
        Status = PlannedTransactionStatus.Finished;
        FinishedAt = now;
        UpdatedAt = now;
        Raise(new PlannedTransactionFinished(Id));
    }

    /// <summary>Physical deletion is allowed only without executions (ADR-0010 §8); otherwise finish the plan.</summary>
    public void MarkAsDeleted()
    {
        if (HasExecutions)
        {
            throw new PlannedTransactionHasExecutionsException();
        }

        Raise(new PlannedTransactionDeleted(Id));
    }

    /// <summary>Drops the default wallet (it was deleted); allowed for a finished plan too.</summary>
    public void UnlinkWallet()
    {
        if (WalletId is null)
        {
            return;
        }

        WalletId = null;
        Touch();
        Raise(new PlannedTransactionUpdated(Id));
    }

    public bool IsOccurrence(DateOnly occurrenceDate) => OccurrenceSchedule.IsOccurrence(StartDate, Recurrence, occurrenceDate);

    /// <summary>Plan amount of the occurrence with this original date, before its own override.</summary>
    public decimal AmountOn(DateOnly occurrenceDate) =>
        _amountChanges.Where(c => c.EffectiveFrom <= occurrenceDate).MaxBy(c => c.EffectiveFrom)?.Amount ?? Amount;

    public OccurrenceOverride? FindOverride(DateOnly occurrenceDate) =>
        _overrides.FirstOrDefault(o => o.OccurrenceDate == occurrenceDate);

    public void SkipOccurrence(PlannedOccurrence current)
    {
        EnsureCanChange(current);
        if (current.Status == PlannedOccurrenceStatus.Skipped)
        {
            return;
        }

        if (current.Status == PlannedOccurrenceStatus.Executed)
        {
            throw new PlannedOccurrenceAlreadyExecutedException();
        }

        ChangeOverride(current.OccurrenceDate, o => o.SetSkipped(true));
        Raise(new PlannedOccurrenceSkipped(Id, current.OccurrenceDate));
    }

    public void UnskipOccurrence(PlannedOccurrence current)
    {
        EnsureCanChange(current);
        if (current.Status != PlannedOccurrenceStatus.Skipped)
        {
            throw new PlannedOccurrenceNotSkippedException();
        }

        ChangeOverride(current.OccurrenceDate, o => o.SetSkipped(false));
        Raise(new PlannedOccurrenceUnskipped(Id, current.OccurrenceDate));
    }

    /// <summary>Moves the occurrence to <paramref name="newDate"/>; the original date undoes the move.</summary>
    public void MoveOccurrence(PlannedOccurrence current, DateOnly newDate)
    {
        EnsureCanChange(current);
        if (newDate == current.EffectiveDate)
        {
            return;
        }

        ChangeOverride(current.OccurrenceDate, o => o.SetMovedTo(newDate == current.OccurrenceDate ? null : newDate));
        Raise(new PlannedOccurrenceMoved(Id, current.OccurrenceDate, current.EffectiveDate, newDate));
    }

    /// <summary>Sets the amount of one occurrence; null returns it to the plan amount.</summary>
    public void ChangeOccurrenceAmount(PlannedOccurrence current, decimal? amount)
    {
        EnsureCanChange(current);
        if (amount is { } value && value <= 0)
        {
            throw new PlannedAmountMustBePositiveException();
        }

        var oldAmount = FindOverride(current.OccurrenceDate)?.Amount;
        var newAmount = amount == AmountOn(current.OccurrenceDate) ? null : amount;
        if (oldAmount == newAmount)
        {
            return;
        }

        ChangeOverride(current.OccurrenceDate, o => o.SetAmount(newAmount));
        Raise(new PlannedOccurrenceAmountChanged(Id, current.OccurrenceDate, oldAmount, newAmount));
    }

    /// <summary>
    /// Sets the amount of this and all following occurrences (ADR-0010 §6, В12). Later amount changes and
    /// amount overrides of occurrences from this date on are replaced; earlier occurrences keep their amount.
    /// From the first occurrence the plan amount itself changes.
    /// </summary>
    public void ChangeAmountFrom(PlannedOccurrence current, decimal amount)
    {
        EnsureCanChange(current);
        if (amount <= 0)
        {
            throw new PlannedAmountMustBePositiveException();
        }

        var from = current.OccurrenceDate;
        var oldAmount = AmountOn(from);
        var removedChanges = _amountChanges.Where(c => c.EffectiveFrom >= from).OrderBy(c => c.EffectiveFrom).ToList();
        var resetOverrides = _overrides.Where(o => o.OccurrenceDate >= from && o.Amount is not null)
            .OrderBy(o => o.OccurrenceDate)
            .Select(o => new OccurrenceOverrideSnapshot(o.OccurrenceDate, o.IsSkipped, o.MovedToDate, o.Amount))
            .ToList();

        _amountChanges.RemoveAll(removedChanges.Contains);
        foreach (var snapshot in resetOverrides)
        {
            ChangeOverride(snapshot.OccurrenceDate, o => o.SetAmount(null));
        }

        if (from <= StartDate)
        {
            Amount = amount;
        }
        else if (AmountOn(from) != amount)
        {
            _amountChanges.Add(new PlannedAmountChange(from, amount));
        }

        if (oldAmount == amount && removedChanges.Count == 0 && resetOverrides.Count == 0)
        {
            return;
        }

        Touch();
        Raise(new PlannedAmountChangedFrom(Id, from, oldAmount, amount)
        {
            RemovedChanges = removedChanges.Select(c => new PlannedAmountChangeSnapshot(c.EffectiveFrom, c.Amount)).ToList(),
            ResetOverrides = resetOverrides,
        });
    }

    /// <summary>
    /// Links a real operation to the occurrence. A partial amount keeps the remainder expected
    /// (ADR-0010 §6); a skipped or fully executed occurrence cannot be executed.
    /// <paramref name="amount"/> is the amount of the recorded operation: it is checked and reported in the event
    /// (audit), but not stored — reads take the current amount of the operation (issue #46, Р5).
    /// </summary>
    public OccurrenceExecution RecordExecution(PlannedOccurrence current, OperationId operationId, decimal amount)
    {
        EnsureCanExecute(current);
        if (amount <= 0)
        {
            throw new PlannedAmountMustBePositiveException();
        }

        var execution = new OccurrenceExecution(current.OccurrenceDate, operationId, DateTimeOffset.UtcNow);
        _executions.Add(execution);
        Touch();
        Raise(new PlannedOccurrenceExecuted(Id, current.OccurrenceDate, operationId, amount));
        return execution;
    }

    /// <summary>Checked before the operation is created, so a rejected execution has no side effects.</summary>
    public void EnsureCanExecute(PlannedOccurrence current)
    {
        EnsureCanChange(current);
        if (RepresentsLoan)
        {
            throw new PlannedLinkedToLoanExecutionException();
        }

        switch (current.Status)
        {
            case PlannedOccurrenceStatus.Skipped:
                throw new PlannedOccurrenceSkippedException();
            case PlannedOccurrenceStatus.Executed:
                throw new PlannedOccurrenceAlreadyExecutedException();
        }
    }

    private void Apply(
        OperationTypeId operationTypeId,
        PlannedDirection direction,
        decimal amount,
        CurrencyId currencyId,
        WalletId? walletId,
        string? description,
        DateOnly startDate,
        RecurrenceRule? recurrence)
    {
        if (amount <= 0)
        {
            throw new PlannedAmountMustBePositiveException();
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (normalizedDescription is { Length: > DescriptionMaxLength })
        {
            throw new PlannedDescriptionTooLongException(DescriptionMaxLength);
        }

        if (recurrence?.Until is { } until && until < startDate)
        {
            throw new RecurrenceUntilBeforeStartException();
        }

        if (recurrence is not null && !recurrence.MatchesDayOfMonth(startDate))
        {
            throw new StartDateNotOnDayOfMonthException();
        }

        OperationTypeId = operationTypeId;
        Direction = direction;
        Amount = amount;
        CurrencyId = currencyId;
        WalletId = walletId;
        Description = normalizedDescription;
        StartDate = startDate;
        RecurrenceFrequency = recurrence?.Frequency;
        RecurrenceInterval = recurrence?.Interval;
        RecurrenceUntil = recurrence?.Until;
        RecurrenceCount = recurrence?.Count;
        RecurrenceDayOfMonth = recurrence?.DayOfMonth;
    }

    private void EnsureActive()
    {
        if (!IsActive)
        {
            throw new PlannedTransactionFinishedException();
        }
    }

    private void EnsureCanChange(PlannedOccurrence current)
    {
        EnsureActive();
        if (current.PlannedTransactionId != Id)
        {
            throw new ArgumentException("The occurrence belongs to another planned transaction.", nameof(current));
        }
    }

    private void ChangeOverride(DateOnly occurrenceDate, Action<OccurrenceOverride> change)
    {
        var existing = FindOverride(occurrenceDate);
        var target = existing ?? new OccurrenceOverride(occurrenceDate);
        change(target);

        if (target.IsEmpty)
        {
            if (existing is not null)
            {
                _overrides.Remove(existing);
            }
        }
        else if (existing is null)
        {
            _overrides.Add(target);
        }

        Touch();
    }

    private void Touch() => UpdatedAt = DateTimeOffset.UtcNow;
}

using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Fund aggregate (ADR-0010 §4): a target of one currency — a debt, a holiday, anything (B13) —
/// with money of one or several accounts of any currency set aside for it (allocations, in the account
/// currency — ADR-0012 М3) and the expenses already made towards it (spendings, the former debt repayments,
/// in any currency — М8). Amounts in other currencies are converted into the fund currency when read
/// (Application, FundViewBuilder), never stored converted. A reserve never changes account balances;
/// a spending is a regular expense operation, the fund keeps only the link. Which
/// spendings count is decided by the caller from operation facts, so the spent and remaining
/// amounts are computed, never stored. The free-funds check of a new reserve is a collection
/// invariant over all funds and is done by ReservationPolicy (Application) before
/// <see cref="Reserve"/> is called.
/// </summary>
public sealed class Fund : AggregateRoot<FundId>
{
    public const int MaxNameLength = 200;
    public const int MaxCreditorNameLength = 200;

    private readonly List<FundAllocation> _allocations = [];
    private readonly List<FundLinkedRelease> _linkedReleases = [];
    private readonly List<FundSpending> _spendings = [];
    private readonly List<FundReservePlan> _reservePlans = [];
    private readonly List<FundContributionExecution> _contributionExecutions = [];

    public string Name { get; private set; } = null!;
    public decimal TargetAmount { get; private set; }
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Optional creditor, free text (B15); the creditor dictionary is for loans only.</summary>
    public string? CreditorName { get; private set; }

    /// <summary>Optional start date (for a debt — when it arose; open question 3, variant A).</summary>
    public DateOnly? StartDate { get; private set; }

    /// <summary>Optional link to a loan (Debts module). Plain id, not validated here.</summary>
    public Guid? LinkedLoanId { get; private set; }

    public FundStatus Status { get; private set; }

    /// <summary>
    /// #125: Goal (saving) or Debt (interest-free debt); Unclassified — a legacy fund without a reliable classification, outside the
    /// debt queue. Only a debt has a creditor; a fund linked to a loan (legacy) can never be a Debt (it is not an interest-free debt).
    /// Changing the type changes no money fact.
    /// </summary>
    public FundKind Kind { get; private set; }

    /// <summary>
    /// #125: the debt queue of a financial plan (#126) takes this fund — an active Debt without a legacy loan link.
    /// </summary>
    /// <summary>
    /// #126: the first business date the reserve journal (dated contributions) is complete for this fund — the creation date of a
    /// new fund, the date of the migration for a fund that existed before it (its earlier manual reserves have no date).
    /// </summary>
    public DateOnly ReserveJournalFrom { get; private set; }

    public bool IsQueuedDebt => Kind == FundKind.Debt && LinkedLoanId is null && IsActive;

    // ---- Planning (ADR-0020 §4, R3) ----

    /// <summary>Date by which the target is to be provided (funded); never a payment date (B13 kept, ADR-0020 §4).</summary>
    public DateOnly? TargetDate { get; private set; }

    /// <summary>Order among the automatic contributions: higher first, then the fund id (stable tie-break). Default 0.</summary>
    public int Priority { get; private set; }

    public FundStrategy Strategy { get; private set; }

    /// <summary>Automatic strategy: the explicit account as wallet + currency (no stored account id, ADR-0020 §2).</summary>
    public WalletId? ContributionWalletId { get; private set; }

    public CurrencyId? ContributionCurrencyId { get; private set; }

    /// <summary>Automatic strategy: day of the month (1–31; a shorter month — its last day).</summary>
    public int? ContributionDay { get; private set; }

    /// <summary>Fixed only: the monthly amount, in the account currency.</summary>
    public decimal? ContributionAmount { get; private set; }

    /// <summary>The start date as the user entered it (the schedule itself starts at <see cref="ScheduleEffectiveFrom"/>).</summary>
    public DateOnly? ContributionStartDate { get; private set; }

    /// <summary>Revision of the automatic schedule: a new one on a change of the strategy, account, day or start.</summary>
    public int ScheduleRevision { get; private set; } = 1;

    /// <summary>First date of the current revision of the automatic schedule: max(business date of the change, start).</summary>
    public DateOnly? ScheduleEffectiveFrom { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public IReadOnlyList<FundAllocation> Allocations => _allocations.AsReadOnly();

    /// <summary>Reserves released by spendings and linked loan payments, per operation and account (B9).</summary>
    public IReadOnlyList<FundLinkedRelease> LinkedReleases => _linkedReleases.AsReadOnly();

    /// <summary>Expenses made towards the target, including those of deleted operations (they stop counting).</summary>
    public IReadOnlyList<FundSpending> Spendings => _spendings.AsReadOnly();

    /// <summary>Reserve plans — planned future reserves, used only by the forecast (ADR-0017 §14), oldest first.</summary>
    public IReadOnlyList<FundReservePlan> ReservePlans => _reservePlans.OrderBy(p => p.CreatedAt).ToList().AsReadOnly();

    /// <summary>Execution records of the schedule occurrences (R3), never deleted.</summary>
    public IReadOnlyList<FundContributionExecution> ContributionExecutions => _contributionExecutions.AsReadOnly();

    public FundPlanningValues Planning => new(
        TargetDate, Priority, Strategy, ContributionWalletId, ContributionCurrencyId, ContributionDay, ContributionAmount,
        ContributionStartDate);

    public Money Target => new(TargetAmount, CurrencyId);

    /// <summary>True once any reserve was ever made; such a fund is closed, not deleted (ADR-0010 §8).</summary>
    public bool HasAllocationHistory => _allocations.Count > 0;

    /// <summary>True once any spending was linked (even of a since deleted operation).</summary>
    public bool HasSpendings => _spendings.Count > 0;

    public bool IsActive => Status == FundStatus.Active;

    private Fund()
    {
        // EF Core only.
    }

    public static Fund Create(
        FundId id,
        string name,
        decimal targetAmount,
        CurrencyId currencyId,
        string? creditorName,
        DateOnly? startDate,
        Guid? linkedLoanId,
        FundPlanningValues? planning = null,
        DateOnly? today = null,
        FundKind kind = FundKind.Unclassified)
    {
        ValidateDetails(name, targetAmount, creditorName);
        ValidateKind(kind, creditorName, linkedLoanId);
        var values = planning ?? FundPlanningValues.Default;
        ValidatePlanning(values);

        var now = DateTimeOffset.UtcNow;
        var fund = new Fund
        {
            Kind = kind,
            Id = id,
            Name = name.Trim(),
            TargetAmount = targetAmount,
            CurrencyId = currencyId,
            CreditorName = NormalizeCreditorName(creditorName),
            StartDate = startDate,
            LinkedLoanId = linkedLoanId,
            Status = FundStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };

        fund.ReserveJournalFrom = today ?? DateOnly.FromDateTime(now.UtcDateTime);
        fund.ApplyPlanning(values, today ?? DateOnly.FromDateTime(now.UtcDateTime), isNew: true);
        fund.Raise(new FundCreated(id));
        return fund;
    }

    /// <summary>
    /// Full replacement of the editable fields. The currency can change only before the first reserve
    /// and the first spending.
    /// </summary>
    public void Update(
        string name,
        decimal targetAmount,
        CurrencyId currencyId,
        string? creditorName,
        DateOnly? startDate,
        Guid? linkedLoanId,
        FundPlanningValues? planning = null,
        DateOnly? today = null,
        FundKind? kind = null)
    {
        EnsureActive();
        ValidateDetails(name, targetAmount, creditorName);
        var newKind = kind ?? Kind;
        if (kind == FundKind.Unclassified && Kind != FundKind.Unclassified)
        {
            throw new FundKindInvalidException("Тип фонда можно выбрать только «Накопление» или «Долг».");
        }

        ValidateKind(newKind, creditorName, linkedLoanId);
        var values = planning ?? FundPlanningValues.Default;
        ValidatePlanning(values);

        if (currencyId != CurrencyId && (HasAllocationHistory || HasSpendings))
        {
            throw new FundCurrencyChangeNotAllowedException();
        }

        // An automatic strategy suspends the manual plans — an unreconciled cutoff stays as an obligation under its key (#97).
        if (Strategy == FundStrategy.Manual && values.IsAutomatic)
        {
            foreach (var plan in ReservePlans)
            {
                KeepReconciliationObligation(plan);
            }
        }

        var planningBefore = PlanningSnapshot();
        Name = name.Trim();
        Kind = newKind;
        TargetAmount = targetAmount;
        CurrencyId = currencyId;
        CreditorName = NormalizeCreditorName(creditorName);
        StartDate = startDate;
        LinkedLoanId = linkedLoanId;
        UpdatedAt = DateTimeOffset.UtcNow;
        ApplyPlanning(values, today ?? DateOnly.FromDateTime(UpdatedAt.UtcDateTime), isNew: false);

        Raise(new FundUpdated(Id) { PlanningChanged = PlanningSnapshot() != planningBefore });
    }

    /// <summary>Allocation amount on the account, in the account currency (0 if none).</summary>
    public decimal AllocatedOn(AccountId accountId) => FindAllocation(accountId)?.Amount ?? 0m;

    /// <summary>
    /// Creates or increases the allocation on the account (ADR-0012 М3: an account of any currency; the amount is in
    /// the account currency). The caller (ReservationPolicy) has already checked that <paramref name="amount"/> fits
    /// into the account's free funds.
    /// </summary>
    public void Reserve(
        WalletId walletId,
        AccountId accountId,
        CurrencyId accountCurrencyId,
        decimal amount,
        FundReserveReason reason = FundReserveReason.Manual,
        FundContributionExecutionId? executionId = null)
    {
        EnsureCanReserve(amount);

        var now = DateTimeOffset.UtcNow;
        var allocation = FindAllocation(accountId);
        if (allocation is null)
        {
            allocation = FundAllocation.Create(Id, walletId, accountId, accountCurrencyId, now);
            _allocations.Add(allocation);
        }

        var old = allocation.Amount;
        allocation.SetAmount(old + amount, now);
        UpdatedAt = now;

        Raise(new FundReserved(Id, walletId, accountId, allocation.CurrencyId, amount, old, allocation.Amount)
        {
            Reason = reason,
            ContributionExecutionId = executionId?.Value,
        });
    }

    /// <summary>Own-state checks of a reserve, run by ReservationPolicy before the free-funds check.</summary>
    public void EnsureCanReserve(decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);
    }

    /// <summary>Decreases the allocation on the account by exactly <paramref name="amount"/> (account currency).</summary>
    public void Release(AccountId accountId, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);

        var allocated = AllocatedOn(accountId);
        if (amount > allocated)
        {
            throw new FundReleaseExceedsAllocationException(allocated);
        }

        Decrease(FindAllocation(accountId)!, amount, FundReleaseReason.Manual, DateTimeOffset.UtcNow);
    }

    // ---- Contribution executions (ADR-0020 §2, §4; R3) ----

    /// <summary>The execution record of the occurrence, or null.</summary>
    public FundContributionExecution? FindContributionExecution(FundContributionKey key) =>
        _contributionExecutions.FirstOrDefault(e => e.Key == key);

    /// <summary>
    /// Starts the record of an occurrence on its first execution or reconciliation: the planned amount (account currency;
    /// null — Surplus) and the account are frozen in it. Existing record — returned as is.
    /// </summary>
    public FundContributionExecution StartContributionExecution(
        FundContributionKey key,
        FundContributionScheduleKind kind,
        AccountId accountId,
        CurrencyId accountCurrencyId,
        decimal? plannedAmount,
        bool isReconciliation)
    {
        EnsureActive();
        if (FindContributionExecution(key) is { } existing)
        {
            return existing;
        }

        var record = FundContributionExecution.Create(
            Id, key, kind, accountId, accountCurrencyId, plannedAmount, isReconciliation, DateTimeOffset.UtcNow);
        _contributionExecutions.Add(record);
        return record;
    }

    /// <summary>
    /// The new executed total of the occurrence is valid: 0 ≤ total ≤ planned (Surplus — any non-negative total), the
    /// remainder is not cancelled. Returns the change of the allocation (positive — reserve, negative — release).
    /// </summary>
    public decimal ContributionDelta(FundContributionExecution record, decimal executedTotal)
    {
        EnsureActive();
        if (executedTotal < 0m)
        {
            throw new FundContributionAmountInvalidException();
        }

        if (record.PlannedAmount is { } planned && executedTotal > planned)
        {
            throw new FundContributionExceedsPlannedException(planned);
        }

        if (record.RemainderCancelled)
        {
            throw new FundContributionRemainderCancelledException();
        }

        // A kept cutoff obligation (#97) is reconciled first, like the cutoff occurrence itself.
        if (record.AwaitsReconciliation)
        {
            throw new FundContributionNotExecutableException("Взнос на дату перехода требует сверки — подтвердите, что уже отложено.");
        }

        // The reconciled part has no allocation of its own behind it: an execution can undo only what it reserved.
        if (executedTotal < record.ReconciledAmount)
        {
            throw new FundContributionBelowReconciledException(record.ReconciledAmount);
        }

        return executedTotal - record.ExecutedAmount;
    }

    /// <summary>
    /// Sets the executed total of the occurrence after the allocation was changed by the caller (a reserve through
    /// ReservationPolicy or <see cref="ReleaseContribution"/>). No change — no event (a repeated request is a no-op).
    /// </summary>
    public void RecordContributionExecuted(FundContributionExecution record, decimal executedTotal)
    {
        var old = record.ExecutedAmount;
        if (old == executedTotal)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        record.SetExecuted(executedTotal, now);
        UpdatedAt = now;
        Raise(new FundContributionChanged(Id, record.Id, record.Key, FundContributionChange.Executed, old, executedTotal, record.PlannedAmount));
    }

    /// <summary>An undo or decrease of an execution: releases the part on the record's account.</summary>
    public void ReleaseContribution(FundContributionExecution record, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);
        var allocated = AllocatedOn(record.AccountId);
        if (amount > allocated)
        {
            throw new FundReleaseExceedsAllocationException(allocated);
        }

        Decrease(FindAllocation(record.AccountId)!, amount, FundReleaseReason.ContributionUndone, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Reconciliation of a legacy occurrence on the release date (ADR-0020 §2, ADR-0023 §3): sets how much of the occurrence
    /// the initial reserve of the account already covers (<paramref name="reconciledTotal"/>; 0 — not executed). No
    /// allocation change. Bound — the initial reserve not attributed yet (release blocker #97): the reserve on the account
    /// at the cutoff minus what other reconciliations of this fund on the account already took; reserves, releases and
    /// spendings after the cutoff change nothing. A part executed by a new reserve on top of the reconciliation is kept
    /// (executed = reconciled + that part, not more than planned). The same total again changes nothing; the first answer for
    /// a kept cutoff obligation (#97, 0 included) removes its «needs reconciliation» mark.
    /// </summary>
    public void ReconcileContribution(FundContributionExecution record, decimal reconciledTotal)
    {
        EnsureActive();
        if (!record.IsReconciliation)
        {
            throw new FundContributionNotReconcilableException();
        }

        if (reconciledTotal < 0m)
        {
            throw new FundContributionAmountInvalidException();
        }

        if (record.RemainderCancelled)
        {
            throw new FundContributionRemainderCancelledException();
        }

        var reservedPart = record.ExecutedAmount - record.ReconciledAmount;
        var executedTotal = reconciledTotal + reservedPart;
        if (record.PlannedAmount is { } planned && executedTotal > planned)
        {
            throw new FundContributionExceedsPlannedException(planned);
        }

        if (reconciledTotal == record.ReconciledAmount && !record.AwaitsReconciliation)
        {
            return;
        }

        // A decrease always fits; an increase only into the initial reserve nobody has taken yet.
        if (reconciledTotal > record.ReconciledAmount)
        {
            var available = UnattributedInitialReserveOn(record.AccountId, record);
            if (reconciledTotal > available)
            {
                throw new FundContributionExceedsReserveException(available);
            }
        }

        var old = record.ExecutedAmount;
        var now = DateTimeOffset.UtcNow;
        record.SetReconciled(reconciledTotal, executedTotal, now);
        UpdatedAt = now;
        Raise(new FundContributionChanged(Id, record.Id, record.Key, FundContributionChange.Reconciled, old, executedTotal, record.PlannedAmount));
    }

    /// <summary>
    /// The initial reserve on the account (at the cutoff) not yet attributed by the reconciliations of this fund other than
    /// <paramref name="except"/>; never below 0.
    /// </summary>
    public decimal UnattributedInitialReserveOn(AccountId accountId, FundContributionExecution? except = null)
    {
        var initial = FindAllocation(accountId)?.InitialAmount ?? 0m;
        var taken = _contributionExecutions
            .Where(e => e.IsReconciliation && e.AccountId == accountId && !ReferenceEquals(e, except))
            .Sum(e => e.ReconciledAmount);
        return Math.Max(0m, initial - taken);
    }

    /// <summary>
    /// Release blockers #97, #103 (ADR-0023 §6, the owner's decision of 2026-12-13): before a change that would no longer
    /// produce the cutoff key of a legacy plan (a new revision, an end date before it, an automatic strategy, the deletion of
    /// the plan) or would change its amount, account or currency, the unreconciled cutoff occurrence is kept as a record
    /// under its original key (plan id, current revision, tracking start) with the plan's account, currency and amount before
    /// the change, marked <see cref="FundContributionExecution.AwaitsReconciliation"/>. A cutoff that already has a record
    /// keeps it as is (reconciled in full or in part, its remainder executed or cancelled), so repeated changes add nothing.
    /// The commands find such a record by its key, with or without the plan, so the old key stays reconcilable without
    /// opening other keys of earlier revisions.
    /// </summary>
    private void KeepReconciliationObligation(FundReservePlan plan)
    {
        if (!plan.HasReconciliationCutoff)
        {
            return;
        }

        var key = new FundContributionKey(plan.Id.Value, plan.Revision, plan.TrackingStart);
        if (_contributionExecutions.Any(e => e.ScheduleId == key.ScheduleId && e.OriginalDate == key.OriginalDate))
        {
            return;
        }

        _contributionExecutions.Add(FundContributionExecution.Create(
            Id, key, FundContributionScheduleKind.ReservePlan, plan.AccountId, plan.CurrencyId, plan.Amount,
            isReconciliation: true, DateTimeOffset.UtcNow, awaitsReconciliation: true));
    }

    /// <summary>Explicit cancel of what is left of a partly executed (or undone/reconciled) occurrence.</summary>
    public void CancelContributionRemainder(FundContributionKey key)
    {
        EnsureActive();
        var record = FindContributionExecution(key) ?? throw new FundContributionNotFoundException();
        if (record.Outstanding <= 0m)
        {
            throw new FundContributionNothingToCancelException();
        }

        var now = DateTimeOffset.UtcNow;
        record.SetRemainderCancelled(true, now);
        UpdatedAt = now;
        Raise(new FundContributionChanged(
            Id, record.Id, key, FundContributionChange.RemainderCancelled, record.ExecutedAmount, record.ExecutedAmount, record.PlannedAmount));
    }

    /// <summary>Brings a cancelled remainder back (it is expected again).</summary>
    public void RestoreContributionRemainder(FundContributionKey key)
    {
        EnsureActive();
        var record = FindContributionExecution(key) ?? throw new FundContributionNotFoundException();
        if (!record.RemainderCancelled)
        {
            throw new FundContributionNothingToRestoreException();
        }

        var now = DateTimeOffset.UtcNow;
        record.SetRemainderCancelled(false, now);
        UpdatedAt = now;
        Raise(new FundContributionChanged(
            Id, record.Id, key, FundContributionChange.RemainderRestored, record.ExecutedAmount, record.ExecutedAmount, record.PlannedAmount));
    }

    /// <summary>
    /// ADR-0010 §4, B9 (ADR-0013 §5): a spending of the fund or a payment of the linked loan releases the reserve on
    /// one account the operation touched, by the operation's part on that account (account currency), not more than
    /// the allocation. Remembers how much this operation released on the account so that deleting the expense can
    /// bring it back (<see cref="RestoreLinkedRelease"/>). The remembered amount never exceeds
    /// <paramref name="paymentAmount"/> (default — <paramref name="amount"/>): after a partial restore a release again
    /// adds to the part still kept released, and without the cap the next deletion would bring back more than the
    /// payment ever released (review v0.4.0, R4). Returns the released amount (0 for a closed fund or no allocation).
    /// </summary>
    public decimal ReleaseForPayment(
        WalletId walletId, AccountId accountId, OperationId operationId, decimal amount, decimal? paymentAmount = null)
    {
        EnsurePositive(amount);

        var allocation = FindAllocation(accountId);
        if (!IsActive || allocation is null || allocation.Amount == 0m)
        {
            return 0m;
        }

        var now = DateTimeOffset.UtcNow;
        var released = Math.Min(amount, allocation.Amount);
        Decrease(allocation, released, FundReleaseReason.LinkedPayment, now, operationId);

        var record = FindLinkedRelease(operationId, accountId);
        if (record is null)
        {
            record = FundLinkedRelease.Create(Id, operationId, walletId, accountId, now);
            _linkedReleases.Add(record);
        }

        record.SetAmount(Math.Min(record.Amount + released, paymentAmount ?? amount), now);
        return released;
    }

    /// <summary>Reserve the operation currently keeps released on the account (0 if none).</summary>
    public decimal ReleasedBy(OperationId operationId, AccountId accountId) => FindLinkedRelease(operationId, accountId)?.Amount ?? 0m;

    /// <summary>
    /// The spending or loan payment expense was soft-deleted (ADR-0010 §4, B9): gives back what it released on the
    /// account, not more than <paramref name="maxAmount"/> (the account's free funds, checked by the caller).
    /// Returns the restored amount; 0 for a closed fund.
    /// </summary>
    public decimal RestoreLinkedRelease(OperationId operationId, AccountId accountId, decimal maxAmount)
    {
        var record = FindLinkedRelease(operationId, accountId);
        if (!IsActive || record is null || record.Amount == 0m || maxAmount <= 0m)
        {
            return 0m;
        }

        var allocation = FindAllocation(accountId);
        if (allocation is null)
        {
            return 0m;
        }

        var restored = Math.Min(record.Amount, maxAmount);
        var now = DateTimeOffset.UtcNow;
        var old = allocation.Amount;
        allocation.SetAmount(old + restored, now);
        record.SetAmount(record.Amount - restored, now);
        UpdatedAt = now;

        Raise(new FundReserved(Id, allocation.WalletId, accountId, allocation.CurrencyId, restored, old, allocation.Amount)
        {
            Reason = FundReserveReason.LinkedPaymentDeleted,
            OperationId = operationId,
        });
        return restored;
    }

    /// <summary>What is left to the target: target minus counted spendings (fund currency), never below zero.</summary>
    public decimal Remaining(decimal countedSpent) => Math.Max(0m, TargetAmount - countedSpent);

    /// <summary>
    /// The target is reached once counted spendings cover it (open question 2, variant A: not closed automatically;
    /// open question 11, variant A: with spendings in other currencies it may change back with the rate).
    /// </summary>
    public bool IsReached(decimal countedSpent) => countedSpent >= TargetAmount;

    /// <summary>
    /// Validation of a spending, shared by the command (before the operation is created) and
    /// <see cref="RecordSpending"/>. <paramref name="convertedAmount"/> is the spending in the fund currency
    /// (ADR-0012 М8: by the manual rate, otherwise the current one); <paramref name="countedSpent"/> is the sum of
    /// the spendings that currently count, in the fund currency.
    /// </summary>
    public void EnsureCanAcceptSpending(decimal convertedAmount, decimal countedSpent)
    {
        EnsureActive();
        EnsurePositive(convertedAmount);
        var remaining = Remaining(countedSpent);
        if (remaining <= 0m)
        {
            throw new FundNothingToSpendException();
        }

        if (convertedAmount > remaining)
        {
            throw new FundSpendingExceedsRemainingException(remaining);
        }
    }

    /// <summary>
    /// Links an already recorded expense operation as a spending towards the target (ADR-0010 §4; ADR-0012 М8: in
    /// any currency). The reserve on the accounts the operation touched is released separately
    /// (<see cref="ReleaseForPayment"/>, B9). Wallet, account, amount and date go only to the event (audit): the link
    /// keeps the operation id and the manual rate, the rest is read from the transaction facts (issue #46, Р5).
    /// </summary>
    /// <param name="amount">The operation amount, in the operation currency.</param>
    /// <param name="manualRate">Units of the fund currency per one unit of the operation currency; null — current rate.</param>
    /// <param name="convertedAmount">The amount in the fund currency used for the remaining-amount check.</param>
    public FundSpending RecordSpending(
        OperationId operationId,
        WalletId walletId,
        AccountId accountId,
        Money amount,
        decimal? manualRate,
        decimal convertedAmount,
        DateOnly spendingDate,
        decimal countedSpent)
    {
        EnsurePositive(amount.Amount);
        if (manualRate is { } rate && rate <= 0m)
        {
            throw new FundManualRateMustBePositiveException();
        }

        EnsureCanAcceptSpending(convertedAmount, countedSpent);

        var now = DateTimeOffset.UtcNow;
        var spending = FundSpending.Create(Id, operationId, manualRate, amount.CurrencyId, now);
        _spendings.Add(spending);
        UpdatedAt = now;

        Raise(new FundSpendingRecorded(Id, walletId, operationId, amount)
        {
            SpendingDate = spendingDate,
            AccountId = accountId,
            ManualRate = manualRate,
        });
        return spending;
    }

    /// <summary>The spending linked to the operation, or null.</summary>
    public FundSpending? FindSpending(OperationId operationId) => _spendings.FirstOrDefault(s => s.OperationId == operationId);


    /// <summary>Closes the fund and releases all allocations (ADR-0010 §4). Closed is final.</summary>
    public void Close()
    {
        EnsureActive();

        var now = DateTimeOffset.UtcNow;
        foreach (var allocation in _allocations.Where(a => a.Amount != 0m))
        {
            Decrease(allocation, allocation.Amount, FundReleaseReason.FundClosed, now);
        }

        Status = FundStatus.Closed;
        ClosedAt = now;
        UpdatedAt = now;
        Raise(new FundClosed(Id));
    }

    /// <summary>The reserve plan of this fund, or null.</summary>
    public FundReservePlan? FindReservePlan(FundReservePlanId id) => _reservePlans.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Adds a reserve plan (ADR-0017 §14): only to an active fund; the account (existing, not archived, its wallet not
    /// archived) has already been checked by the command. Does not reserve anything.
    /// </summary>
    public FundReservePlan AddReservePlan(FundReservePlanId id, FundReservePlanValues values, DateOnly? today = null)
    {
        EnsureActive();

        var now = DateTimeOffset.UtcNow;
        var plan = FundReservePlan.Create(id, Id, values, now, today ?? DateOnly.FromDateTime(now.UtcDateTime));
        _reservePlans.Add(plan);
        UpdatedAt = now;

        Raise(new FundReservePlanCreated(Id, id, plan.Values));
        return plan;
    }

    /// <summary>Replaces all fields of the reserve plan (ADR-0017 §14, PATCH in full); only in an active fund.</summary>
    public FundReservePlan UpdateReservePlan(FundReservePlanId id, FundReservePlanValues values, DateOnly? today = null)
    {
        var plan = FindReservePlan(id) ?? throw new FundReservePlanNotFoundException();
        EnsureActive();

        if (plan.WouldMoveReconciliationCutoff(values))
        {
            KeepReconciliationObligation(plan);
        }

        var old = plan.Values;
        var now = DateTimeOffset.UtcNow;
        plan.Apply(values, now, today ?? DateOnly.FromDateTime(now.UtcDateTime));
        UpdatedAt = now;

        Raise(new FundReservePlanUpdated(Id, id, old, plan.Values));
        return plan;
    }

    /// <summary>
    /// Deletes the reserve plan physically (ADR-0017 §14); allowed in a closed fund too. Only the future schedule ends: an
    /// unreconciled cutoff occurrence is kept first as a record under its original key with the plan's amount and account
    /// (release blocker #103, ADR-0023 §6) — the deletion is not a cancel of that obligation.
    /// </summary>
    public void RemoveReservePlan(FundReservePlanId id)
    {
        var plan = FindReservePlan(id) ?? throw new FundReservePlanNotFoundException();

        KeepReconciliationObligation(plan);
        _reservePlans.Remove(plan);
        UpdatedAt = DateTimeOffset.UtcNow;

        Raise(new FundReservePlanDeleted(Id, id, plan.Values));
    }

    /// <summary>A fund with allocation history or spendings is closed, not deleted (ADR-0010 §8).</summary>
    public void EnsureCanBeDeleted()
    {
        if (HasAllocationHistory || HasSpendings)
        {
            throw new FundDeletionNotAllowedException();
        }
    }

    public void MarkAsDeleted() => Raise(new FundDeleted(Id));


    private void Decrease(
        FundAllocation allocation, decimal amount, FundReleaseReason reason, DateTimeOffset now, OperationId? operationId = null)
    {
        var old = allocation.Amount;
        allocation.SetAmount(old - amount, now);
        UpdatedAt = now;
        Raise(new FundReleased(Id, allocation.WalletId, allocation.AccountId, allocation.CurrencyId, amount, old, allocation.Amount, reason)
        {
            OperationId = operationId,
        });
    }

    private FundAllocation? FindAllocation(AccountId accountId) => _allocations.FirstOrDefault(a => a.AccountId == accountId);

    private FundLinkedRelease? FindLinkedRelease(OperationId operationId, AccountId accountId) =>
        _linkedReleases.FirstOrDefault(r => r.OperationId == operationId && r.AccountId == accountId);

    private void EnsureActive()
    {
        if (!IsActive)
        {
            throw new FundClosedException();
        }
    }

    private static void EnsurePositive(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new FundAmountMustBePositiveException();
        }
    }

    /// <summary>
    /// Own-field rules of the planning fields (ADR-0020 §4): priority 0–100; Deadline needs the target date; an automatic
    /// strategy needs the wallet, the currency and the day (1–31); Fixed needs a positive amount.
    /// </summary>
    public static void ValidatePlanning(FundPlanningValues values)
    {
        if (!Enum.IsDefined(values.Strategy))
        {
            throw new FundStrategyInvalidException();
        }

        if (values.Priority is < FundPlanningValues.MinPriority or > FundPlanningValues.MaxPriority)
        {
            throw new FundPriorityOutOfRangeException(FundPlanningValues.MinPriority, FundPlanningValues.MaxPriority);
        }

        if (values.Strategy == FundStrategy.Deadline && values.TargetDate is null)
        {
            throw new FundDeadlineRequiresTargetDateException();
        }

        if (!values.IsAutomatic)
        {
            return;
        }

        if (values.ContributionWalletId is null || values.ContributionCurrencyId is null)
        {
            throw new FundContributionAccountRequiredException();
        }

        if (values.ContributionDay is not (>= 1 and <= 31))
        {
            throw new FundContributionDayInvalidException();
        }

        if (values.Strategy == FundStrategy.Fixed && values.ContributionAmount is not > 0m)
        {
            throw new FundContributionAmountRequiredException();
        }
    }

    /// <summary>
    /// Stores the planning fields. Manual — the automatic schedule fields are cleared; the amount is kept only for Fixed.
    /// A change of the strategy, account, day or start creates a new revision of the automatic schedule that starts at
    /// max(<paramref name="today"/>, start): executed occurrences keep their keys, unexecuted future ones are replaced,
    /// nothing before today is produced (no retroactive contributions).
    /// </summary>
    /// <summary>The fields of the fund's planning (#115: an explicit change of the planned intent, <see cref="FundUpdated.PlanningChanged"/>).</summary>
    private (FundStrategy, decimal?, decimal, CurrencyId, DateOnly?, int?, WalletId?, CurrencyId?, DateOnly?) PlanningSnapshot() =>
        (Strategy, ContributionAmount, TargetAmount, CurrencyId, TargetDate, ContributionDay, ContributionWalletId, ContributionCurrencyId,
         ContributionStartDate);

    private void ApplyPlanning(FundPlanningValues values, DateOnly today, bool isNew)
    {
        var automatic = values.IsAutomatic;
        var walletId = automatic ? values.ContributionWalletId : null;
        var currencyId = automatic ? values.ContributionCurrencyId : null;
        var day = automatic ? values.ContributionDay : null;
        var start = automatic ? values.ContributionStartDate : null;
        var scheduleChanged = values.Strategy != Strategy
                              || walletId != ContributionWalletId
                              || currencyId != ContributionCurrencyId
                              || day != ContributionDay
                              || start != ContributionStartDate;

        TargetDate = values.TargetDate;
        Priority = values.Priority;
        if (scheduleChanged && !isNew)
        {
            ScheduleRevision++;
        }

        if (scheduleChanged || isNew)
        {
            ScheduleEffectiveFrom = automatic ? (start is { } s && s > today ? s : today) : null;
        }

        Strategy = values.Strategy;
        ContributionWalletId = walletId;
        ContributionCurrencyId = currencyId;
        ContributionDay = day;
        ContributionStartDate = start;
        ContributionAmount = values.Strategy == FundStrategy.Fixed ? values.ContributionAmount : null;
    }

    private static string? NormalizeCreditorName(string? creditorName) =>
        string.IsNullOrWhiteSpace(creditorName) ? null : creditorName.Trim();

    /// <summary>
    /// #125: only a debt (or a legacy unclassified fund) has a creditor; a fund linked to a loan (legacy) cannot be an interest-free debt.
    /// </summary>
    private static void ValidateKind(FundKind kind, string? creditorName, Guid? linkedLoanId)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new FundKindInvalidException("Недопустимый тип фонда.");
        }

        if (kind == FundKind.Goal && NormalizeCreditorName(creditorName) is not null)
        {
            throw new FundKindInvalidException("Кредитор указывается только у долга.");
        }

        if (kind == FundKind.Debt && linkedLoanId is not null)
        {
            throw new FundKindInvalidException("Фонд, связанный с кредитом, не может быть беспроцентным долгом.");
        }
    }

    private static void ValidateDetails(string name, decimal targetAmount, string? creditorName)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FundNameRequiredException();
        }

        if (name.Trim().Length > MaxNameLength)
        {
            throw new FundNameTooLongException(MaxNameLength);
        }

        if (targetAmount <= 0m)
        {
            throw new FundTargetAmountMustBePositiveException();
        }

        if (NormalizeCreditorName(creditorName) is { Length: > MaxCreditorNameLength })
        {
            throw new FundCreditorNameTooLongException(MaxCreditorNameLength);
        }
    }
}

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
        FundId id, string name, decimal targetAmount, CurrencyId currencyId, string? creditorName, DateOnly? startDate, Guid? linkedLoanId)
    {
        ValidateDetails(name, targetAmount, creditorName);

        var now = DateTimeOffset.UtcNow;
        var fund = new Fund
        {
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

        fund.Raise(new FundCreated(id));
        return fund;
    }

    /// <summary>
    /// Full replacement of the editable fields. The currency can change only before the first reserve
    /// and the first spending.
    /// </summary>
    public void Update(
        string name, decimal targetAmount, CurrencyId currencyId, string? creditorName, DateOnly? startDate, Guid? linkedLoanId)
    {
        EnsureActive();
        ValidateDetails(name, targetAmount, creditorName);

        if (currencyId != CurrencyId && (HasAllocationHistory || HasSpendings))
        {
            throw new FundCurrencyChangeNotAllowedException();
        }

        Name = name.Trim();
        TargetAmount = targetAmount;
        CurrencyId = currencyId;
        CreditorName = NormalizeCreditorName(creditorName);
        StartDate = startDate;
        LinkedLoanId = linkedLoanId;
        UpdatedAt = DateTimeOffset.UtcNow;

        Raise(new FundUpdated(Id));
    }

    /// <summary>Allocation amount on the account, in the account currency (0 if none).</summary>
    public decimal AllocatedOn(AccountId accountId) => FindAllocation(accountId)?.Amount ?? 0m;

    /// <summary>
    /// Creates or increases the allocation on the account (ADR-0012 М3: an account of any currency; the amount is in
    /// the account currency). The caller (ReservationPolicy) has already checked that <paramref name="amount"/> fits
    /// into the account's free funds.
    /// </summary>
    public void Reserve(WalletId walletId, AccountId accountId, CurrencyId accountCurrencyId, decimal amount)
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

        Raise(new FundReserved(Id, walletId, accountId, allocation.CurrencyId, amount, old, allocation.Amount));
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
    public FundReservePlan AddReservePlan(FundReservePlanId id, FundReservePlanValues values)
    {
        EnsureActive();

        var now = DateTimeOffset.UtcNow;
        var plan = FundReservePlan.Create(id, Id, values, now);
        _reservePlans.Add(plan);
        UpdatedAt = now;

        Raise(new FundReservePlanCreated(Id, id, plan.Values));
        return plan;
    }

    /// <summary>Replaces all fields of the reserve plan (ADR-0017 §14, PATCH in full); only in an active fund.</summary>
    public FundReservePlan UpdateReservePlan(FundReservePlanId id, FundReservePlanValues values)
    {
        var plan = FindReservePlan(id) ?? throw new FundReservePlanNotFoundException();
        EnsureActive();

        var old = plan.Values;
        var now = DateTimeOffset.UtcNow;
        plan.Apply(values, now);
        UpdatedAt = now;

        Raise(new FundReservePlanUpdated(Id, id, old, plan.Values));
        return plan;
    }

    /// <summary>Deletes the reserve plan physically (ADR-0017 §14); allowed in a closed fund too.</summary>
    public void RemoveReservePlan(FundReservePlanId id)
    {
        var plan = FindReservePlan(id) ?? throw new FundReservePlanNotFoundException();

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

    private static string? NormalizeCreditorName(string? creditorName) =>
        string.IsNullOrWhiteSpace(creditorName) ? null : creditorName.Trim();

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

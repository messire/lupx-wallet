using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Fund aggregate (ADR-0010 §4): a target of one currency — a debt, a holiday, anything (B13) —
/// with money of one or several wallets set aside for it (allocations) and the expenses already
/// made towards it (spendings, the former debt repayments). A reserve never changes wallet
/// balances; a spending is a regular expense operation, the fund keeps only the link. Which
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

    /// <summary>Reserves released by spendings and linked loan payments, per operation and wallet (B9).</summary>
    public IReadOnlyList<FundLinkedRelease> LinkedReleases => _linkedReleases.AsReadOnly();

    /// <summary>Expenses made towards the target, including those of deleted operations (they stop counting).</summary>
    public IReadOnlyList<FundSpending> Spendings => _spendings.AsReadOnly();

    public Money Target => new(TargetAmount, CurrencyId);

    /// <summary>Sum of all allocations.</summary>
    public Money Reserved => new(_allocations.Sum(a => a.Amount), CurrencyId);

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

    /// <summary>Allocation amount for the wallet (0 if none).</summary>
    public decimal AllocatedOn(WalletId walletId) => FindAllocation(walletId)?.Amount ?? 0m;

    /// <summary>
    /// Creates or increases the allocation on the wallet. The caller (ReservationPolicy) has already
    /// checked that <paramref name="amount"/> fits into the wallet's free funds.
    /// </summary>
    public void Reserve(WalletId walletId, CurrencyId walletCurrencyId, decimal amount)
    {
        EnsureCanReserve(walletCurrencyId, amount);

        var now = DateTimeOffset.UtcNow;
        var allocation = FindAllocation(walletId);
        if (allocation is null)
        {
            allocation = FundAllocation.Create(Id, walletId, now);
            _allocations.Add(allocation);
        }

        var old = allocation.Amount;
        allocation.SetAmount(old + amount, now);
        UpdatedAt = now;

        Raise(new FundReserved(Id, walletId, CurrencyId, amount, old, allocation.Amount));
    }

    /// <summary>Own-state checks of a reserve, run by ReservationPolicy before the free-funds check.</summary>
    public void EnsureCanReserve(CurrencyId walletCurrencyId, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);

        if (walletCurrencyId != CurrencyId)
        {
            throw new FundWalletCurrencyMismatchException();
        }
    }

    /// <summary>Decreases the allocation on the wallet by exactly <paramref name="amount"/>.</summary>
    public void Release(WalletId walletId, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);

        var allocated = AllocatedOn(walletId);
        if (amount > allocated)
        {
            throw new FundReleaseExceedsAllocationException(allocated);
        }

        Decrease(FindAllocation(walletId)!, amount, FundReleaseReason.Manual, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// ADR-0010 §4, B9: a spending of the fund or a payment of the linked loan releases the reserve on the paying wallet,
    /// not more than the allocation. Returns the released amount (0 for a closed fund or no allocation).
    /// </summary>
    public decimal ReleaseUpTo(WalletId walletId, decimal amount)
    {
        EnsurePositive(amount);

        var allocation = FindAllocation(walletId);
        if (!IsActive || allocation is null || allocation.Amount == 0m)
        {
            return 0m;
        }

        var released = Math.Min(amount, allocation.Amount);
        Decrease(allocation, released, FundReleaseReason.LinkedPayment, DateTimeOffset.UtcNow);
        return released;
    }

    /// <summary>
    /// <see cref="ReleaseUpTo"/> for the payment operation, remembering how much this operation
    /// released so that deleting the expense can bring it back (<see cref="RestoreLinkedRelease"/>).
    /// The remembered amount never exceeds <paramref name="paymentAmount"/> (default — <paramref name="amount"/>):
    /// after a partial restore a release again adds to the part still kept released, and without the cap the
    /// next deletion would bring back more than the payment ever released (review v0.4.0, R4).
    /// </summary>
    public decimal ReleaseForPayment(WalletId walletId, OperationId operationId, decimal amount, decimal? paymentAmount = null)
    {
        EnsurePositive(amount);

        var allocation = FindAllocation(walletId);
        if (!IsActive || allocation is null || allocation.Amount == 0m)
        {
            return 0m;
        }

        var now = DateTimeOffset.UtcNow;
        var released = Math.Min(amount, allocation.Amount);
        Decrease(allocation, released, FundReleaseReason.LinkedPayment, now, operationId);

        var record = FindLinkedRelease(operationId, walletId);
        if (record is null)
        {
            record = FundLinkedRelease.Create(Id, operationId, walletId, now);
            _linkedReleases.Add(record);
        }

        record.SetAmount(Math.Min(record.Amount + released, paymentAmount ?? amount), now);
        return released;
    }

    /// <summary>Reserve the operation currently keeps released on the wallet (0 if none).</summary>
    public decimal ReleasedBy(OperationId operationId, WalletId walletId) => FindLinkedRelease(operationId, walletId)?.Amount ?? 0m;

    /// <summary>
    /// The spending or loan payment expense was soft-deleted (ADR-0010 §4, B9): gives back what it released on the
    /// wallet, not more than <paramref name="maxAmount"/> (the wallet's free funds, checked by the
    /// caller). Returns the restored amount; 0 for a closed fund.
    /// </summary>
    public decimal RestoreLinkedRelease(OperationId operationId, WalletId walletId, decimal maxAmount)
    {
        var record = FindLinkedRelease(operationId, walletId);
        if (!IsActive || record is null || record.Amount == 0m || maxAmount <= 0m)
        {
            return 0m;
        }

        var restored = Math.Min(record.Amount, maxAmount);
        var now = DateTimeOffset.UtcNow;
        var allocation = FindAllocation(walletId)!;
        var old = allocation.Amount;
        allocation.SetAmount(old + restored, now);
        record.SetAmount(record.Amount - restored, now);
        UpdatedAt = now;

        Raise(new FundReserved(Id, walletId, CurrencyId, restored, old, allocation.Amount)
        {
            Reason = FundReserveReason.LinkedPaymentDeleted,
            OperationId = operationId,
        });
        return restored;
    }

    /// <summary>What is left to the target: target minus counted spendings, never below zero.</summary>
    public decimal Remaining(decimal countedSpent) => Math.Max(0m, TargetAmount - countedSpent);

    /// <summary>The target is reached once counted spendings cover it (open question 2, variant A: not closed automatically).</summary>
    public bool IsReached(decimal countedSpent) => countedSpent >= TargetAmount;

    /// <summary>
    /// Validation of a spending, shared by the command (before the operation is created) and
    /// <see cref="RecordSpending"/>. <paramref name="countedSpent"/> is the sum of the spendings
    /// that currently count (their operations are not deleted).
    /// </summary>
    public void EnsureCanAcceptSpending(Money amount, decimal countedSpent)
    {
        EnsureActive();
        if (amount.CurrencyId != CurrencyId)
        {
            throw new FundSpendingCurrencyMismatchException();
        }

        EnsurePositive(amount.Amount);
        var remaining = Remaining(countedSpent);
        if (remaining <= 0m)
        {
            throw new FundNothingToSpendException();
        }

        if (amount.Amount > remaining)
        {
            throw new FundSpendingExceedsRemainingException(remaining);
        }
    }

    /// <summary>
    /// Links an already recorded expense operation as a spending towards the target (ADR-0010 §4).
    /// The reserve on the paying wallet is released separately (<see cref="ReleaseForPayment"/>, B9).
    /// </summary>
    public FundSpending RecordSpending(
        OperationId operationId, WalletId walletId, Money amount, DateOnly spendingDate, decimal countedSpent)
    {
        EnsureCanAcceptSpending(amount, countedSpent);

        var now = DateTimeOffset.UtcNow;
        var spending = FundSpending.Create(Id, operationId, walletId, amount.Amount, spendingDate, now);
        _spendings.Add(spending);
        UpdatedAt = now;

        Raise(new FundSpendingRecorded(Id, walletId, operationId, amount) { SpendingDate = spendingDate });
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
        Raise(new FundReleased(Id, allocation.WalletId, CurrencyId, amount, old, allocation.Amount, reason) { OperationId = operationId });
    }

    private FundAllocation? FindAllocation(WalletId walletId) => _allocations.FirstOrDefault(a => a.WalletId == walletId);

    private FundLinkedRelease? FindLinkedRelease(OperationId operationId, WalletId walletId) =>
        _linkedReleases.FirstOrDefault(r => r.OperationId == operationId && r.WalletId == walletId);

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

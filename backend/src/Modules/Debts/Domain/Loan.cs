using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Domain;

/// <summary>
/// Loan with a payment schedule (ADR-0010 §3, issue #8). No interest (B5): schedule and payment
/// amounts are amounts to pay. Payments are links to regular expense operations; which of them
/// count is decided by the caller from operation facts, so the remaining amount, the Repaid
/// status and the schedule item statuses are computed (<see cref="LoanScheduleCalculator"/>).
/// </summary>
public sealed class Loan : AggregateRoot<LoanId>
{
    /// <summary>Upper bound for a generated schedule (50 years of monthly payments).</summary>
    public const int MaxGeneratedPayments = 600;

    private readonly List<LoanScheduleEntry> _schedule = [];
    private readonly List<LoanPayment> _payments = [];
    private decimal _amountToRepay;

    public CreditorId CreditorId { get; private set; }
    public string Name { get; private set; } = null!;
    public CurrencyId CurrencyId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>
    /// Wallet the future payments are expected from (ADR-0020 §2, R1b); null — unknown. With the loan currency it names the
    /// account of a forecast payment (pair WalletId + CurrencyId, no stored AccountId). The real payment may use any wallet.
    /// </summary>
    public WalletId? DefaultWalletId { get; private set; }

    /// <summary>
    /// Expense operation type the loan payments count against in budgets (ADR-0020 §2, R1b); null — not mapped, the budget
    /// coverage of a month with a forecast payment is partial.
    /// </summary>
    public OperationTypeId? ExpenseOperationTypeId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public Money AmountToRepay => new(_amountToRepay, CurrencyId);
    public bool IsCancelled => CancelledAt is not null;
    public IReadOnlyList<LoanPayment> Payments => _payments.AsReadOnly();

    /// <summary>The schedule as stored: values without identity, <see cref="LoanScheduleEntry.Position"/> — the entered order.</summary>
    public IReadOnlyList<LoanScheduleEntry> Schedule => _schedule.AsReadOnly();

    /// <summary>Schedule ordered by due date (ties keep the entered order).</summary>
    public IReadOnlyList<LoanScheduleEntry> OrderedSchedule() =>
        _schedule.OrderBy(x => x.DueDate).ThenBy(x => x.Position).ToList();

    private Loan()
    {
        // EF Core only.
    }

    public static Loan Create(
        LoanId id,
        CreditorId creditorId,
        string name,
        Money amountToRepay,
        DateOnly startDate,
        WalletId? defaultWalletId = null,
        OperationTypeId? expenseOperationTypeId = null)
    {
        EnsurePositive(amountToRepay.Amount);
        var now = DateTimeOffset.UtcNow;
        var loan = new Loan
        {
            Id = id,
            CreditorId = creditorId,
            Name = Creditor.RequireName(name),
            CurrencyId = amountToRepay.CurrencyId,
            _amountToRepay = amountToRepay.Amount,
            StartDate = startDate,
            DefaultWalletId = defaultWalletId,
            ExpenseOperationTypeId = expenseOperationTypeId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        loan.Raise(new LoanCreated(id));
        return loan;
    }

    /// <summary>Changing terms (#8). Currency is fixed at creation.</summary>
    public void Update(
        CreditorId creditorId,
        string name,
        decimal amountToRepay,
        DateOnly startDate,
        WalletId? defaultWalletId = null,
        OperationTypeId? expenseOperationTypeId = null)
    {
        EnsureActive();
        EnsurePositive(amountToRepay);

        CreditorId = creditorId;
        Name = Creditor.RequireName(name);
        _amountToRepay = amountToRepay;
        StartDate = startDate;
        DefaultWalletId = defaultWalletId;
        ExpenseOperationTypeId = expenseOperationTypeId;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanUpdated(Id));
    }

    /// <summary>Replaces the whole schedule (reschedule a date, change amounts, add or remove items).</summary>
    public void ReplaceSchedule(IReadOnlyList<LoanScheduleEntry> entries)
    {
        EnsureActive();
        if (entries.Any(x => x.Amount <= 0m))
        {
            throw new LoanScheduleItemAmountMustBePositiveException();
        }

        var previous = OrderedSchedule();
        _schedule.Clear();
        for (var i = 0; i < entries.Count; i++)
        {
            _schedule.Add(new LoanScheduleEntry(entries[i].DueDate, entries[i].Amount) { Position = i });
        }

        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanScheduleChanged(Id, previous, OrderedSchedule()));
    }

    /// <summary>Replaces the schedule with N equal monthly payments of the amount to repay.</summary>
    public void GenerateSchedule(DateOnly firstPaymentDate, int numberOfPayments) =>
        ReplaceSchedule(LoanScheduleCalculator.GenerateEqualMonthly(_amountToRepay, firstPaymentDate, numberOfPayments));

    public Money RemainingAmount(decimal countedPaid) => new(Math.Max(0m, _amountToRepay - countedPaid), CurrencyId);

    public ObligationStatus Status(decimal countedPaid) =>
        IsCancelled ? ObligationStatus.Cancelled
        : _amountToRepay - countedPaid <= 0m ? ObligationStatus.Repaid
        : ObligationStatus.Active;

    public IReadOnlyList<LoanScheduleItemState> EvaluateSchedule(decimal countedPaid, DateOnly today) =>
        LoanScheduleCalculator.Evaluate(OrderedSchedule(), countedPaid, today);

    /// <param name="walletId">The paying wallet — for the event (audit, Funds); the payment itself keeps only the operation id.</param>
    /// <param name="accountShares">
    /// What the payment expense took from each account of the wallet, in the account currency (ADR-0012 §2, К9);
    /// carried by <see cref="LoanPaymentRecorded"/> so that Funds releases linked reserves per account (B9).
    /// </param>
    public LoanPayment RecordPayment(
        OperationId operationId,
        WalletId walletId,
        Money amount,
        DateOnly paymentDate,
        decimal countedPaid,
        IReadOnlyList<LoanPaymentAccountShare>? accountShares = null)
    {
        EnsureCanAcceptPayment(amount, countedPaid);

        var payment = LoanPayment.Create(operationId);
        _payments.Add(payment);
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanPaymentRecorded(Id, walletId, operationId, amount)
        {
            PaymentDate = paymentDate,
            AccountShares = accountShares ?? [],
        });
        return payment;
    }

    public void EnsureCanAcceptPayment(Money amount, decimal countedPaid)
    {
        EnsureActive();
        if (amount.CurrencyId != CurrencyId)
        {
            throw new PaymentCurrencyMismatchException();
        }

        EnsurePositive(amount.Amount);
        var remaining = RemainingAmount(countedPaid).Amount;
        if (remaining <= 0m)
        {
            throw new NothingToRepayException();
        }

        if (amount.Amount > remaining)
        {
            throw new PaymentExceedsRemainingException(remaining);
        }
    }

    /// <summary>Drops the default wallet (it was deleted); allowed for a cancelled loan too.</summary>
    public void UnlinkDefaultWallet()
    {
        if (DefaultWalletId is null)
        {
            return;
        }

        DefaultWalletId = null;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanUpdated(Id));
    }

    public void Cancel()
    {
        if (IsCancelled)
        {
            throw new LoanAlreadyCancelledException();
        }

        CancelledAt = DateTimeOffset.UtcNow;
        UpdatedAt = CancelledAt.Value;
        Raise(new LoanCancelled(Id));
    }

    /// <summary>ADR-0010 §8: a loan with any linked payment is cancelled, not deleted.</summary>
    public void EnsureCanBeDeleted()
    {
        if (_payments.Count > 0)
        {
            throw new LoanHasPaymentsException();
        }
    }

    public void MarkAsDeleted() => Raise(new LoanDeleted(Id));

    private void EnsureActive()
    {
        if (IsCancelled)
        {
            throw new LoanNotActiveException();
        }
    }

    internal static void EnsurePositive(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new DebtsAmountMustBePositiveException();
        }
    }
}

/// <summary>
/// Schedule item value (due date + amount to pay). Issue #46 (Р9): the stored schedule is a collection of these values
/// without identity — the schedule is always replaced as a whole; <see cref="Position"/> is the entered order (0-based),
/// it breaks ties between items with the same date and, with the loan, is the key of a stored item. Two entries are equal
/// when their date and amount are (the position is where the value stands, not part of it).
/// </summary>
public sealed record LoanScheduleEntry(DateOnly DueDate, decimal Amount)
{
    /// <summary>Entered order inside the loan's schedule (set by the loan when it stores the schedule).</summary>
    public int Position { get; init; }

    public bool Equals(LoanScheduleEntry? other) =>
        other is not null && DueDate == other.DueDate && Amount == other.Amount;

    public override int GetHashCode() => HashCode.Combine(DueDate, Amount);
}

/// <summary>Computed state of a schedule item.</summary>
public sealed record LoanScheduleItemState(DateOnly DueDate, decimal Amount, decimal PaidAmount, LoanScheduleItemStatus Status)
{
    public decimal OutstandingAmount => Amount - PaidAmount;
}

/// <summary>
/// Link between a loan and the expense operation that paid it, keyed by the operation (one operation pays at most one
/// loan; the payment has no id of its own — issue #46). Wallet, amount and date are not stored: they are read from the
/// transaction facts every time (Р5; ADR-0010 §3: an edited amount is picked up as is).
/// </summary>
public sealed class LoanPayment
{
    public OperationId OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private LoanPayment()
    {
        // EF Core only.
    }

    internal static LoanPayment Create(OperationId operationId) => new()
    {
        OperationId = operationId,
        CreatedAt = DateTimeOffset.UtcNow,
    };
}

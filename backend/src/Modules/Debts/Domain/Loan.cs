using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Domain;

/// <summary>
/// Loan with a payment schedule (ADR-0010 §3, issue #8; ADR-0026). No interest (B5): schedule and payment
/// amounts are amounts to pay. ADR-0026: the schedule is the source of truth — the amount to repay is Σ schedule for every
/// loan that is not legacy (<see cref="IsLegacy"/>), and every schedule write keeps it so. Payments are links to regular expense operations; which of them
/// count is decided by the caller from operation facts, so the remaining amount, the Repaid
/// status and the schedule item statuses are computed (<see cref="LoanScheduleCalculator"/>).
/// </summary>
public sealed partial class Loan : AggregateRoot<LoanId>
{
    /// <summary>Upper bound for a generated schedule (50 years of monthly payments).</summary>
    public const int MaxGeneratedPayments = 600;

    private readonly List<LoanScheduleEntry> _schedule = [];
    private readonly List<LoanPayment> _payments = [];
    private decimal _amountToRepay;

    /// <summary>
    /// The next free schedule position (ADR-0026 §4, review #121 N4): positions are never reused, so a removed item's
    /// position (a deep link, a calendar key <c>loan:{id}:{position}</c>) never points to another item later.
    /// </summary>
    private int _nextSchedulePosition;

    /// <summary>
    /// Creditor as text stored in the loan (issue #140, ADR-0026 §11): trimmed, 1–200 characters. No dictionary — renaming it in
    /// one loan never touches another one.
    /// </summary>
    public string CreditorName { get; private set; } = null!;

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

    /// <summary>
    /// Creates a loan together with its schedule (ADR-0026 §2, issue #121): the schedule is generated from the terms, the
    /// amount to repay is its sum, the start date (kept for history) is the first payment date. One aggregate, one save —
    /// no loan with an empty schedule. ADR-0026 §10 (owner, 2026-12-16): items due strictly before <paramref name="today"/>
    /// (the business date of creation) are stored as executed — settled without any payment or operation.
    /// </summary>
    public static Loan Create(
        LoanId id,
        string creditorName,
        string name,
        CurrencyId currencyId,
        LoanScheduleTerms terms,
        DateOnly today,
        WalletId? defaultWalletId = null,
        OperationTypeId? expenseOperationTypeId = null)
    {
        var entries = terms.GenerateForCreation(today);
        var now = DateTimeOffset.UtcNow;
        var loan = new Loan
        {
            Id = id,
            CreditorName = LoanNames.RequireCreditorName(creditorName),
            Name = LoanNames.RequireName(name),
            CurrencyId = currencyId,
            StartDate = terms.FirstPaymentDate,
            DefaultWalletId = defaultWalletId,
            ExpenseOperationTypeId = expenseOperationTypeId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        loan._schedule.AddRange(entries);
        loan._nextSchedulePosition = entries.Count == 0 ? 0 : entries.Max(x => x.Position) + 1;
        loan._amountToRepay = LoanScheduleAmounts.ExactTotal(entries.Select(x => x.Amount));

        loan.Raise(new LoanCreated(id) { Schedule = loan.OrderedSchedule() });
        return loan;
    }

    /// <summary>
    /// Changes the loan details (#8, ADR-0026 §2): creditor, name, start date (history only; null — unchanged), default wallet
    /// and expense type. Never the schedule or the amount to repay — they follow the schedule. Currency is fixed at creation.
    /// </summary>
    public void UpdateDetails(
        string creditorName,
        string name,
        DateOnly? startDate,
        WalletId? defaultWalletId = null,
        OperationTypeId? expenseOperationTypeId = null)
    {
        EnsureActive();

        CreditorName = LoanNames.RequireCreditorName(creditorName);
        Name = LoanNames.RequireName(name);
        StartDate = startDate ?? StartDate;
        DefaultWalletId = defaultWalletId;
        ExpenseOperationTypeId = expenseOperationTypeId;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new LoanUpdated(Id));
    }

    /// <summary>
    /// Σ of the executed items (ADR-0026 §10): settled at creation without any payment; they count as settled in the remaining
    /// amount next to the counted payments.
    /// </summary>
    public decimal ExecutedAmount => _schedule.Where(x => x.IsExecuted).Sum(x => x.Amount);

    /// <summary>max(0, amount to repay − counted payments − Σ executed items) (ADR-0026 §10).</summary>
    public Money RemainingAmount(decimal countedPaid) =>
        new(Math.Max(0m, _amountToRepay - countedPaid - ExecutedAmount), CurrencyId);

    public ObligationStatus Status(decimal countedPaid) =>
        IsCancelled ? ObligationStatus.Cancelled
        : _amountToRepay - countedPaid - ExecutedAmount <= 0m ? ObligationStatus.Repaid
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
/// keyed by (loan, <see cref="Position"/>); the position breaks ties between items with the same date and, with the loan, is
/// the key of a stored item. ADR-0026 §4: a schedule write keeps the positions of the items it keeps (no renumbering). Two entries are equal
/// when their date, amount and executed flag are (the position is where the value stands, not part of it).
/// </summary>
public sealed record LoanScheduleEntry(DateOnly DueDate, decimal Amount)
{
    /// <summary>Entered order inside the loan's schedule (set by the loan when it stores the schedule).</summary>
    public int Position { get; init; }

    /// <summary>
    /// Executed (ADR-0026 §10, owner 2026-12-16): the item was already due before the loan was created and is stored as
    /// fully settled without any payment or operation. Set only at creation; every schedule write keeps it with the item's
    /// position, date and amount. Real payments are never assigned to it (FIFO goes over the other items).
    /// </summary>
    public bool IsExecuted { get; init; }

    public bool Equals(LoanScheduleEntry? other) =>
        other is not null && DueDate == other.DueDate && Amount == other.Amount && IsExecuted == other.IsExecuted;

    public override int GetHashCode() => HashCode.Combine(DueDate, Amount, IsExecuted);
}

/// <summary>Computed state of a schedule item.</summary>
/// <param name="Position">The position of the source item (with the loan — the item key, ADR-0026 §4).</param>
/// <param name="PaidAmount">Counted payments assigned to the item by FIFO (always 0 for an executed item).</param>
/// <param name="IsExecuted">Executed item (ADR-0026 §10): status Paid, settled without payments, nothing outstanding.</param>
public sealed record LoanScheduleItemState(
    int Position, DateOnly DueDate, decimal Amount, decimal PaidAmount, LoanScheduleItemStatus Status, bool IsExecuted = false)
{
    public decimal OutstandingAmount => IsExecuted ? 0m : Amount - PaidAmount;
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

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
    /// #126: the first business date the reserve journal (dated contributions) is complete for this fund; null — complete from the
    /// start (a fund created after the journal exists). A fund that existed before the migration gets the migration date: its
    /// earlier manual reserves have no date.
    /// </summary>
    public DateOnly? ReserveJournalFrom { get; private set; }

    /// <summary>
    /// #125: the debt queue of a financial plan (#126) takes this fund — an active Debt without a legacy loan link.
    /// </summary>
    public bool IsQueuedDebt => Kind == FundKind.Debt && LinkedLoanId is null && IsActive;

    // ---- Planning (ADR-0020 §4; #139 — without contribution schedules) ----

    /// <summary>A goal: the date by which it is to be provided; a debt: the return date (#125). Never a payment date.</summary>
    public DateOnly? TargetDate { get; private set; }

    /// <summary>Order of the debt repayment queue (#126): higher first, then the fund id (stable tie-break). Default 0.</summary>
    public int Priority { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public IReadOnlyList<FundAllocation> Allocations => _allocations.AsReadOnly();

    /// <summary>Reserves released by spendings and linked loan payments, per operation, position and paying account (B9, #159).</summary>
    public IReadOnlyList<FundLinkedRelease> LinkedReleases => _linkedReleases.AsReadOnly();

    /// <summary>Expenses made towards the target, including those of deleted operations (they stop counting).</summary>
    public IReadOnlyList<FundSpending> Spendings => _spendings.AsReadOnly();

    public FundPlanningValues Planning => new(TargetDate, Priority);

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

        fund.ApplyPlanning(values);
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

        Name = name.Trim();
        Kind = newKind;
        TargetAmount = targetAmount;
        CurrencyId = currencyId;
        CreditorName = NormalizeCreditorName(creditorName);
        StartDate = startDate;
        LinkedLoanId = linkedLoanId;
        UpdatedAt = DateTimeOffset.UtcNow;
        ApplyPlanning(values);

        Raise(new FundUpdated(Id));
    }

    /// <summary>
    /// Amount of the account's addressed position (0 if none) — in the account currency while the public write creates only
    /// addressed positions in the account currency (until #158).
    /// </summary>
    public decimal AllocatedOn(AccountId accountId) => AccountPosition(accountId)?.Amount ?? 0m;

    /// <summary>The position with this id, or null (ADR-0032 §2: a stable identifier).</summary>
    public FundAllocation? FindPosition(Guid positionId) => _allocations.FirstOrDefault(a => a.Id == positionId);

    /// <summary>
    /// Creates or increases the position of this fund, wallet, scope and currency (ADR-0032 §2): <paramref name="accountId"/>
    /// — an addressed position on that account of <paramref name="walletId"/>, null — a general position of the whole wallet;
    /// <paramref name="currencyId"/> — the currency of the position (may differ from the fund and the account currency). The
    /// caller (ReservationPolicy) has already checked the account (active, of this wallet) and that <paramref name="amount"/>
    /// is covered. An account already holding a position of another wallet is refused: an account belongs to one wallet.
    /// </summary>
    public FundAllocation Reserve(
        WalletId walletId,
        AccountId? accountId,
        CurrencyId currencyId,
        decimal amount,
        FundReserveReason reason = FundReserveReason.Manual)
    {
        EnsureCanReserve(amount);
        if (accountId is { } account && _allocations.Any(a => a.AccountId == account && a.WalletId != walletId))
        {
            throw new FundAccountNotInWalletException();
        }

        var now = DateTimeOffset.UtcNow;
        var position = _allocations.FirstOrDefault(a => a.Matches(walletId, accountId, currencyId));
        if (position is null)
        {
            position = FundAllocation.Create(Id, walletId, accountId, currencyId, now);
            _allocations.Add(position);
        }

        var old = position.Amount;
        position.SetAmount(old + amount, now);
        UpdatedAt = now;

        Raise(new FundReserved(Id, walletId, accountId, position.CurrencyId, amount, old, position.Amount)
        {
            Reason = reason,
            AllocationId = position.Id,
        });
        return position;
    }

    /// <summary>Own-state checks of a reserve, run by ReservationPolicy before the free-funds check.</summary>
    public void EnsureCanReserve(decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);
    }

    /// <summary>
    /// Decreases the account's addressed position by exactly <paramref name="amount"/> (its currency — the account currency
    /// of the legacy release form, POST /funds/{id}/release with an account).
    /// </summary>
    public void Release(AccountId accountId, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);
        ReleasePosition(AccountPosition(accountId), amount);
    }

    /// <summary>Decreases the position by exactly <paramref name="amount"/>, in the currency of the position (ADR-0032 §4).</summary>
    public void Release(Guid positionId, decimal amount)
    {
        EnsureActive();
        EnsurePositive(amount);
        ReleasePosition(FindPosition(positionId), amount);
    }

    private void ReleasePosition(FundAllocation? position, decimal amount)
    {
        var allocated = position?.Amount ?? 0m;
        if (amount > allocated)
        {
            throw new FundReleaseExceedsAllocationException(allocated);
        }

        Decrease(position!, amount, FundReleaseReason.Manual, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// ADR-0032 §4 (contract #159): a spending of the fund or a payment of the linked loan releases the reserve of this fund by
    /// <paramref name="lines"/> — the distribution of the operation planned by PaymentReleasePlanner (addressed positions on the
    /// paying accounts first, then general ones; amounts in the position currency, the rate used). The lines <b>replace</b> the
    /// distribution of the operation in this fund: lines equal to the stored active ones are a no-op (no event, no journal line —
    /// a repeated request); otherwise the stored distribution is cancelled first (<see cref="RestorePaymentRelease"/>) and the new
    /// lines applied — a repeat after a cancellation and an edit of the operation alike (§4: «редактирование отменяет старое
    /// распределение и применяет новое атомарно»). Every line is checked before anything changes: its position belongs to the
    /// fund, 0 &lt; Amount and the sum of the lines of a position is not above its nominal after the cancellation of the old
    /// distribution (<see cref="FundReleaseExceedsAllocationException"/>). One FundReleased (LinkedPayment) per position — the sum
    /// over its source accounts. A closed fund: no-op, empty result (its reserve was released when it was closed). Returns the
    /// active lines of the operation after the call.
    /// </summary>
    public IReadOnlyList<FundLinkedRelease> ReleaseForPayment(OperationId operationId, IReadOnlyList<PaymentReleaseLine> lines)
    {
        if (!IsActive)
        {
            return [];
        }

        var active = ActivePaymentReleases(operationId);
        if (SameLines(active, lines))
        {
            return active;
        }

        var byPosition = new List<(FundAllocation Position, List<PaymentReleaseLine> Lines)>();
        foreach (var line in lines)
        {
            if (line.Amount <= 0m || line.SourceAmount <= 0m)
            {
                throw new FundAmountMustBePositiveException();
            }

            var position = FindPosition(line.AllocationId) ?? throw new FundReleasePositionNotFoundException(line.AllocationId);
            var group = byPosition.FindIndex(g => g.Position.Id == position.Id);
            if (group < 0)
            {
                byPosition.Add((position, [line]));
            }
            else if (byPosition[group].Lines.Any(l => l.SourceAccountId == line.SourceAccountId))
            {
                throw new InvalidOperationException(
                    $"Fund {Id.Value}: two release lines of operation {operationId.Value} for position {line.AllocationId} and one source account.");
            }
            else
            {
                byPosition[group].Lines.Add(line);
            }
        }

        foreach (var (position, positionLines) in byPosition)
        {
            var available = position.Amount + active.Where(r => r.AllocationId == position.Id).Sum(r => r.Amount);
            if (positionLines.Sum(l => l.Amount) > available)
            {
                throw new FundReleaseExceedsAllocationException(available);
            }
        }

        RestorePaymentRelease(operationId);

        var now = DateTimeOffset.UtcNow;
        foreach (var (position, positionLines) in byPosition)
        {
            Decrease(position, positionLines.Sum(l => l.Amount), FundReleaseReason.LinkedPayment, now, operationId);
            foreach (var line in positionLines)
            {
                var record = _linkedReleases.FirstOrDefault(r =>
                    r.OperationId == operationId && r.AllocationId == position.Id && r.SourceAccountId == line.SourceAccountId);
                if (record is null)
                {
                    record = FundLinkedRelease.Create(Id, operationId, position, line.SourceAccountId, now);
                    _linkedReleases.Add(record);
                }

                record.Apply(line, now);
            }
        }

        return ActivePaymentReleases(operationId);
    }

    /// <summary>The lines of the operation that keep a release now (Amount &gt; 0).</summary>
    public IReadOnlyList<FundLinkedRelease> ActivePaymentReleases(OperationId operationId) =>
        _linkedReleases.Where(r => r.OperationId == operationId && r.IsActive).ToList();

    /// <summary>
    /// The spending or loan payment was cancelled (deleted, no longer an expense, or replaced by an edit; ADR-0032 §4, §5
    /// example 3): every position gets back exactly the Amount of each active line of the operation, once — not limited by the
    /// free funds of an account (a deficit is allowed and shown by the coverage, §3; ADR-0032 §4 supersedes the limit of
    /// ADR-0010 §4 / review v0.4.0 R8 on this point). The lines stay with Amount 0; a repeated call changes nothing. One
    /// FundReserved (LinkedPaymentDeleted) per position. A closed fund: no-op (§4 «проверки закрытия сохраняются»); the archive
    /// checks are the caller's (PaymentReleaseService). Returns the restored total (a sum over currencies — only "anything
    /// restored" is meaningful).
    /// </summary>
    public decimal RestorePaymentRelease(OperationId operationId)
    {
        if (!IsActive)
        {
            return 0m;
        }

        var now = DateTimeOffset.UtcNow;
        var restored = 0m;
        foreach (var group in ActivePaymentReleases(operationId).GroupBy(r => r.AllocationId).OrderBy(g => g.Key))
        {
            var position = FindPosition(group.Key)
                ?? throw new InvalidOperationException($"Fund {Id.Value}: release line without position {group.Key}.");
            var amount = group.Sum(r => r.Amount);
            var old = position.Amount;
            position.SetAmount(old + amount, now);
            foreach (var record in group)
            {
                record.Cancel(now);
            }

            UpdatedAt = now;
            restored += amount;
            Raise(new FundReserved(Id, position.WalletId, position.AccountId, position.CurrencyId, amount, old, position.Amount)
            {
                Reason = FundReserveReason.LinkedPaymentDeleted,
                OperationId = operationId,
                AllocationId = position.Id,
            });
        }

        return restored;
    }

    private static bool SameLines(IReadOnlyList<FundLinkedRelease> active, IReadOnlyList<PaymentReleaseLine> lines) =>
        active.Count == lines.Count
        && lines.All(line => active.Any(r => r.ToLine() == line));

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
    /// (<see cref="ReleaseForPayment"/>, B9, ADR-0032 §4). Wallet, account, amount and date go only to the event (audit): the link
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
        var spending = FundSpending.Create(Id, operationId, manualRate, amount.CurrencyId, now, Kind);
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
            AllocationId = allocation.Id,
        });
    }

    /// <summary>
    /// The addressed position on the account used by the legacy account-level release form (POST /funds/{id}/release with an
    /// account, until #161): an account holds at most one position of a fund there — in the account currency. Several positions
    /// on one account are refused loudly instead of guessing which one an amount in the account currency belongs to. The payment
    /// release works per position (#159).
    /// </summary>
    private FundAllocation? AccountPosition(AccountId accountId)
    {
        var positions = _allocations.Where(a => a.AccountId == accountId).Take(2).ToList();
        return positions.Count switch
        {
            0 => null,
            1 => positions[0],
            _ => throw new InvalidOperationException(
                $"Fund {Id.Value}: several reserve positions on account {accountId.Value}; an account-level release needs the position-level distribution (#159)."),
        };
    }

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

    /// <summary>Own-field rule of the planning fields: priority 0–100.</summary>
    public static void ValidatePlanning(FundPlanningValues values)
    {
        if (values.Priority is < FundPlanningValues.MinPriority or > FundPlanningValues.MaxPriority)
        {
            throw new FundPriorityOutOfRangeException(FundPlanningValues.MinPriority, FundPlanningValues.MaxPriority);
        }
    }

    private void ApplyPlanning(FundPlanningValues values)
    {
        TargetDate = values.TargetDate;
        Priority = values.Priority;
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

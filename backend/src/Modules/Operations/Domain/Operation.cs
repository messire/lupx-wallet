using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// Financial transaction with postings (ADR-0014 §1; ddd-model.md §2.4): one aggregate for an income, an expense, a
/// delta adjustment, a transfer between accounts and a stated-balance correction — <see cref="Kind"/> tells which.
/// Balances change only through <see cref="Postings"/>: signed amounts on accounts in the account currency. A posting
/// is never changed on its own; one transaction has one lifecycle and one <see cref="DeletedAt"/> (ADR-0002 §3), so
/// creating, deleting and restoring a transfer is atomic by construction.
/// <para>
/// Each kind has its own factory and its own rules (no universal method with flags):
/// <list type="bullet">
/// <item><see cref="CreateIncome"/>: one Main posting = +Amount on account C (the account of the transaction currency);</item>
/// <item><see cref="CreateExpense"/>: one Main posting on account C (≤ 0; 0 when the other accounts cover everything)
/// and 0..n Spill postings on other accounts of the wallet (ADR-0012 §2): −Main + Σ CoveredAmount = Amount;</item>
/// <item><see cref="CreateDeltaAdjustment"/>: one Main posting = the signed Amount;</item>
/// <item><see cref="CreateTransfer"/>: TransferSource (−Amount, source currency) and TransferTarget (&gt; 0, target
/// currency, Rate = target / source) on two different accounts, with an optional fee F charged on top of the transfer
/// amount N in the source currency (issue #120, owner's decision of 2026-12-16; <see cref="Fee"/> — data of the
/// transaction, not a third posting): Amount = G = N + F is debited; within one currency the credited amount is N
/// (without a fee — equal to the debited one, Q10);</item>
/// <item><see cref="CreateStatedBalanceCorrection"/>: the balance stated by the user (<see cref="StatedBalance"/>) and
/// one Main posting = the system-calculated Amount (ADR-0003 §6).</item>
/// </list>
/// Only an income, an expense and a delta adjustment are edited (<see cref="UpdateRegular"/>, UC-13, the kind follows
/// the behavior of the new type). A transfer is deleted and restored as a whole and never edited; a correction is never
/// edited, deleted or restored by the user — it is recalculated by the system and removed together with its account.
/// </para>
/// </summary>
public sealed class Operation : AggregateRoot<OperationId>
{
    private readonly List<Posting> _postings = [];
    private decimal _amount;
    private decimal? _statedBalanceAmount;

    public OperationKind Kind { get; private set; }

    /// <summary>Set for Income, Expense and DeltaAdjustment; null for Transfer and StatedBalanceCorrection.</summary>
    public OperationTypeId? OperationTypeId { get; private set; }

    /// <summary>Currency of <see cref="Amount"/>: the operation currency; for a transfer — the source account currency.</summary>
    public CurrencyId CurrencyId { get; private set; }

    public DateOnly OperationDate { get; private set; }

    /// <summary>
    /// Optional description of an income or an expense (issue #130): trimmed, null when empty, at most
    /// <see cref="OperationDescription.MaxLength"/> characters; always null for any other kind (CHECK
    /// ck_transactions_description_kind). It never changes the category, the amounts or any calculation.
    /// </summary>
    public string? Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Soft-deletion moment (ADR-0002, §3); null while the transaction is active. Shared by all postings.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>
    /// The amount of the user action: unsigned for an income and an expense, the signed delta of an adjustment, the debited
    /// amount of a transfer (source currency), the system-calculated signed amount of a correction.
    /// </summary>
    public Money Amount => new(_amount, CurrencyId);

    /// <summary>
    /// Transfer fee (issue #120): how it was given, the entered value and the fee F in the source currency; all three
    /// null when the transfer has no fee, and always null for any other kind (CHECKs ck_transactions_fee_*).
    /// </summary>
    public TransferFeeMode? FeeMode { get; private set; }

    public decimal? FeeValue { get; private set; }

    public decimal? FeeAmount { get; private set; }

    /// <summary>The fee of a transfer; null without one and for any other kind.</summary>
    public TransferFee? Fee => FeeMode is { } mode && FeeValue is { } value && FeeAmount is { } amount
        ? TransferFee.Restore(mode, value, amount)
        : null;

    /// <summary>
    /// N = G − F: the transfer amount the user entered — converted or, within one currency, credited (issue #120); equal
    /// to <see cref="Amount"/> for a transfer without a fee and for any other kind. Exact: G was built as N + F
    /// (<see cref="TransferFee.TransferAmountOf"/>).
    /// </summary>
    public Money TransferAmount => new(TransferFee.TransferAmountOf(_amount, FeeAmount), CurrencyId);

    /// <summary>The balance the user stated for <see cref="OperationDate"/>; set only for a correction.</summary>
    public Money? StatedBalance => _statedBalanceAmount is { } stated ? new Money(stated, CurrencyId) : null;

    /// <summary>All postings in their order: the primary one (Main / TransferSource) first.</summary>
    public IReadOnlyList<Posting> Postings => _postings.OrderBy(p => p.Position).ToList();

    /// <summary>Main, or TransferSource for a transfer: the transaction's own account and wallet.</summary>
    public Posting PrimaryPosting => _postings.Single(p => p.Role.IsPrimary());

    /// <summary>Wallet of the primary posting.</summary>
    public WalletId WalletId => PrimaryPosting.WalletId;

    /// <summary>Account of the primary posting: account C, or the source account of a transfer.</summary>
    public AccountId AccountId => PrimaryPosting.AccountId;

    /// <summary>Spill postings of an expense in spilling order; empty for any other kind.</summary>
    public IReadOnlyList<Posting> SpillPostings => Postings.Where(p => p.Role == PostingRole.Spill).ToList();

    /// <summary>The credit of a transfer; null for any other kind.</summary>
    public Posting? TransferTarget => _postings.SingleOrDefault(p => p.Role == PostingRole.TransferTarget);

    public bool IsCorrection => Kind == OperationKind.StatedBalanceCorrection;

    public bool IsTransfer => Kind == OperationKind.Transfer;

    /// <summary>Delta for a delta adjustment (the only input mode, ADR-0003 §6 п.9); null for any other kind.</summary>
    public AdjustmentMode? AdjustmentMode => Kind == OperationKind.DeltaAdjustment ? Domain.AdjustmentMode.Delta : null;

    /// <summary>Every account whose balance the transaction changes, in posting order.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds => Postings.Select(p => p.AccountId).ToList();

    /// <summary>Distinct wallets of the postings, the wallet of the primary posting first.</summary>
    public IReadOnlyList<WalletId> WalletIds => Postings.Select(p => p.WalletId).Distinct().ToList();

    private Operation()
    {
        // Только для EF Core.
    }

    // ---- Factories ----

    /// <summary>UC-11: an income on account C of the operation currency.</summary>
    /// <param name="description">Optional description (issue #130), normalized by <see cref="OperationDescription.Normalize"/>.</param>
    public static Operation CreateIncome(
        OperationId id, WalletId walletId, AccountId accountId, OperationTypeId operationTypeId, Money amount, DateOnly operationDate,
        string? description = null)
    {
        EnsurePositive(amount.Amount);
        var normalized = OperationDescription.Normalize(description);
        return New(id, OperationKind.Income, operationTypeId, amount, operationDate, statedBalance: null,
            [new PostingSpec(PostingRole.Main, walletId, accountId, amount.CurrencyId, amount.Amount)], normalized);
    }

    /// <summary>
    /// UC-12: an expense on account C, with the spill over other accounts of the same wallet (ADR-0012 §2, ADR-0013 §5);
    /// <paramref name="spillParts"/> empty — the whole amount from account C (it may go negative, М6).
    /// </summary>
    public static Operation CreateExpense(
        OperationId id, WalletId walletId, AccountId accountId, OperationTypeId operationTypeId, Money amount, DateOnly operationDate,
        IReadOnlyList<SpillPartSpec> spillParts, string? description = null)
    {
        EnsurePositive(amount.Amount);
        var normalized = OperationDescription.Normalize(description);
        return New(id, OperationKind.Expense, operationTypeId, amount, operationDate, statedBalance: null,
            ExpensePostings(walletId, accountId, amount, spillParts), normalized);
    }

    /// <summary>UC-24: a manual change of the balance by a signed amount (any sign).</summary>
    public static Operation CreateDeltaAdjustment(
        OperationId id, WalletId walletId, AccountId accountId, OperationTypeId operationTypeId, Money delta, DateOnly operationDate) =>
        New(id, OperationKind.DeltaAdjustment, operationTypeId, delta, operationDate, statedBalance: null,
            [new PostingSpec(PostingRole.Main, walletId, accountId, delta.CurrencyId, delta.Amount)]);

    /// <summary>
    /// UC-16 (ADR-0012 §3, ADR-0014 §3): <paramref name="transferAmount"/> (N) is transferred from the source account in
    /// its currency, <paramref name="targetAmount"/> (T) is credited to the target account in its currency. The optional
    /// <paramref name="fee"/> (issue #120) is charged on top of N in the source currency: the source account is debited
    /// G = N + F (exactly, never rounded) and <see cref="Amount"/> is G; the postings are −G / +T. Within one currency
    /// T = N. The accounts and their wallets are resolved by the caller. No type, no spill.
    /// </summary>
    /// <param name="isManualRate">The credited amount was entered by the user and differs from the current rate (М2).</param>
    /// <param name="fee">The fee, built by <see cref="TransferFee.Create"/> for this <paramref name="transferAmount"/>; null — none.</param>
    public static Operation CreateTransfer(
        OperationId id,
        WalletId sourceWalletId,
        AccountId sourceAccountId,
        WalletId targetWalletId,
        AccountId targetAccountId,
        Money transferAmount,
        Money targetAmount,
        DateOnly transferDate,
        bool isManualRate,
        TransferFee? fee = null)
    {
        if (sourceAccountId == targetAccountId)
        {
            throw new TransferSameAccountException();
        }

        EnsurePositive(transferAmount.Amount);

        if (targetAmount.Amount <= 0)
        {
            throw new TransferTargetAmountMustBePositiveException();
        }

        if (fee is not null && fee.Amount <= 0)
        {
            throw new TransferFeeInvalidException("Комиссия должна быть больше нуля.");
        }

        // Within one currency the credited amount is the transfer amount N (issue #120; without a fee — Q10).
        var sameCurrency = transferAmount.CurrencyId == targetAmount.CurrencyId;
        if (sameCurrency && transferAmount.Amount != targetAmount.Amount)
        {
            throw new TransferTargetAmountMismatchException();
        }

        var debit = new Money(TransferFee.DebitOf(transferAmount.Amount, fee), transferAmount.CurrencyId);
        var postingRate = TransferRateOf(targetAmount.Amount, debit.Amount);
        if (fee is not null)
        {
            // The conversion rate T / N of the response (N < G, so it is larger than T / G) must fit too: it is
            // computed from the stored amounts when the transfer is read (review #120 R1).
            _ = TransferRateOf(targetAmount.Amount, transferAmount.Amount);
        }

        var transfer = New(id, OperationKind.Transfer, operationTypeId: null, debit, transferDate, statedBalance: null,
        [
            new PostingSpec(PostingRole.TransferSource, sourceWalletId, sourceAccountId, debit.CurrencyId, -debit.Amount),
            new PostingSpec(
                PostingRole.TransferTarget, targetWalletId, targetAccountId, targetAmount.CurrencyId, targetAmount.Amount,
                Rate: postingRate, IsManualRate: !sameCurrency && isManualRate),
        ]);
        transfer.FeeMode = fee?.Mode;
        transfer.FeeValue = fee?.Value;
        transfer.FeeAmount = fee?.Amount;
        return transfer;
    }

    /// <summary>
    /// <paramref name="credited"/> / <paramref name="debited"/> of a transfer (review #120 R1): a quotient outside the
    /// <see cref="decimal"/> range, or one so small that it rounds to zero (the posting CHECK needs rate &gt; 0), is a
    /// <see cref="TransferAmountOutOfRangeException"/> (400), never an overflow or a database error (500).
    /// </summary>
    public static decimal TransferRateOf(decimal credited, decimal debited)
    {
        decimal rate;
        try
        {
            rate = credited / debited;
        }
        catch (OverflowException)
        {
            throw new TransferAmountOutOfRangeException();
        }

        return rate > 0 ? rate : throw new TransferAmountOutOfRangeException();
    }

    /// <summary>
    /// UC-24, ADR-0003 §6: the balance stated by the user for the end of <paramref name="operationDate"/> on an account
    /// (ADR-0012 §1). The amount starts at zero; the caller recalculates it from the account journal.
    /// </summary>
    public static Operation CreateStatedBalanceCorrection(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, DateOnly operationDate, decimal statedBalance) =>
        New(id, OperationKind.StatedBalanceCorrection, operationTypeId: null, new Money(0m, currencyId), operationDate, statedBalance,
            [new PostingSpec(PostingRole.Main, walletId, accountId, currencyId, 0m)]);

    /// <summary>
    /// The checks of an income, expense or delta-adjustment request that do not need the aggregate (callers run them
    /// before an account is created or unarchived): the kind must be a behavior of an operation type, a delta adjustment
    /// needs the Delta mode and only it may have one, an income and an expense have a positive amount.
    /// </summary>
    public static void ValidateRegularInput(OperationKind kind, decimal amount, AdjustmentMode? adjustmentMode)
    {
        if (!kind.IsOperationTypeBehavior())
        {
            throw new DirectOperationCreationNotAllowedForBehaviorException(kind.ToString());
        }

        if (kind == OperationKind.DeltaAdjustment)
        {
            if (adjustmentMode is null)
            {
                throw new AdjustmentModeRequiredException();
            }

            return;
        }

        if (adjustmentMode is not null)
        {
            throw new AdjustmentModeNotAllowedException();
        }

        EnsurePositive(amount);
    }

    // ---- Edit ----

    /// <summary>
    /// UC-13: edits an income, an expense or a delta adjustment, including moving it to another wallet or account,
    /// changing its currency and changing its type to one of another behavior (the kind follows,
    /// <paramref name="kind"/>). The caller reverses the previous postings and applies the new ones around this call.
    /// </summary>
    /// <param name="spillParts">The spill of an expense; null keeps the current spill (validated against the new values).</param>
    /// <param name="description">
    /// Issue #130: <see cref="DescriptionChange.Keep"/> leaves the current description (the request had no field);
    /// otherwise the given value (null — cleared) is normalized. The resulting description must be null unless the new
    /// kind is an income or an expense.
    /// </param>
    public void UpdateRegular(
        OperationKind kind,
        WalletId walletId,
        AccountId accountId,
        OperationTypeId operationTypeId,
        Money amount,
        DateOnly operationDate,
        IReadOnlyList<SpillPartSpec>? spillParts,
        DescriptionChange? description = null)
    {
        EnsureEditable();
        ValidateRegularInput(kind, amount.Amount, kind == OperationKind.DeltaAdjustment ? Domain.AdjustmentMode.Delta : null);
        var newDescription = description is { IsSet: true } change ? OperationDescription.Normalize(change.Value) : Description;
        if (newDescription is not null && !OperationDescription.IsAllowedFor(kind))
        {
            throw new OperationDescriptionNotAllowedException();
        }

        if (kind != OperationKind.Expense && spillParts is { Count: > 0 })
        {
            throw new InvalidSpillPartsException("Части списания с других счетов бывают только у расхода.");
        }


        IReadOnlyList<PostingSpec> postings = kind switch
        {
            OperationKind.Income => [new PostingSpec(PostingRole.Main, walletId, accountId, amount.CurrencyId, amount.Amount)],
            OperationKind.DeltaAdjustment => [new PostingSpec(PostingRole.Main, walletId, accountId, amount.CurrencyId, amount.Amount)],
            OperationKind.Expense => ExpensePostings(walletId, accountId, amount, spillParts ?? CurrentSpillParts()),
            _ => throw new InvalidOperationException($"Unreachable: {kind}."),
        };

        var previousKind = Kind;
        var previousDate = OperationDate;
        var previousAccounts = AffectedAccountIds;
        var previousWallets = WalletIds;
        var previousFacts = MoneyFacts();

        Kind = kind;
        OperationTypeId = operationTypeId;
        CurrencyId = amount.CurrencyId;
        _amount = amount.Amount;
        OperationDate = operationDate;
        Description = newDescription;
        UpdatedAt = DateTimeOffset.UtcNow;
        ReplacePostings(postings);

        Raise(new OperationUpdated(
            Id, Kind, previousKind, OperationDate, previousDate, AffectedAccountIds, previousAccounts, WalletIds, previousWallets)
        {
            MoneyFactsChanged = MoneyFacts() != previousFacts,
        });
    }

    /// <summary>
    /// The money facts of the transaction as one comparable value (#159): kind, currency, amount, date and every posting in order
    /// (role, wallet, account, currency, amount, covered amount, rate, manual flag). Amounts are normalized (100 = 100.00).
    /// Not included: the type and the description.
    /// </summary>
    private string MoneyFacts()
    {
        static string N(decimal? value) => value is { } v ? v.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture) : "-";
        var text = new System.Text.StringBuilder()
            .Append(Kind).Append('|').Append(CurrencyId.Value).Append('|').Append(N(_amount)).Append('|')
            .Append(OperationDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var p in _postings.OrderBy(p => p.Position))
        {
            text.Append("|P:").Append(p.Role).Append(':').Append(p.WalletId.Value).Append(':').Append(p.AccountId.Value)
                .Append(':').Append(p.CurrencyId.Value).Append(':').Append(N(p.Amount)).Append(':').Append(N(p.CoveredAmount))
                .Append(':').Append(N(p.Rate)).Append(':').Append(p.IsManualRate ? 'M' : '-');
        }

        return text.ToString();
    }

    // ---- Lifecycle ----

    /// <summary>
    /// UC-14, UC-16, ADR-0002 §3 — soft delete of any kind but a correction, any date; a transfer is deleted as a whole.
    /// The row and its postings stay; the caller reverses the postings on the accounts.
    /// </summary>
    public void SoftDelete()
    {
        EnsureNotCorrection();
        if (IsDeleted)
        {
            throw IsTransfer ? new TransferAlreadyDeletedException(Id.Value) : new OperationAlreadyDeletedException(Id.Value);
        }

        DeletedAt = DateTimeOffset.UtcNow;
        Raise(new OperationDeleted(Id, Kind, OperationDate, AffectedAccountIds, WalletIds));
    }

    /// <summary>Revokes soft deletion; the caller re-applies the stored postings (not recomputed, К10: no unarchiving).</summary>
    public void Restore()
    {
        EnsureNotCorrection();
        if (!IsDeleted)
        {
            throw IsTransfer ? new TransferNotDeletedException(Id.Value) : new OperationNotDeletedException(Id.Value);
        }

        DeletedAt = null;
        Raise(new OperationRestored(Id, Kind, OperationDate, AffectedAccountIds, WalletIds));
    }

    /// <summary>
    /// Throws if the transaction cannot be edited: a correction first (the system calculates it), then a transfer (it is
    /// never edited — "restore first" would be misleading), then soft deletion. Lets callers fail before touching other
    /// modules.
    /// </summary>
    public void EnsureEditable()
    {
        EnsureNotCorrection();
        if (IsTransfer)
        {
            throw new TransferNotEditableException(Id.Value);
        }

        EnsureNotDeleted();
    }

    /// <summary>Throws if the transaction is soft-deleted.</summary>
    public void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new OperationIsDeletedException(Id.Value);
        }
    }

    // ---- Stated-balance correction ----

    /// <summary>
    /// Replaces the stated balance of an existing correction (same row, same id). No change and no event when the value is
    /// the same. The caller then recalculates the amount.
    /// </summary>
    public void ReplaceStatedBalance(Money statedBalance)
    {
        EnsureIsCorrection();

        if (statedBalance.CurrencyId != CurrencyId)
        {
            throw new OperationCurrencyImmutableException();
        }

        if (_statedBalanceAmount == statedBalance.Amount)
        {
            return;
        }

        _statedBalanceAmount = statedBalance.Amount;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new OperationUpdated(
            Id, Kind, Kind, OperationDate, OperationDate, AffectedAccountIds, AffectedAccountIds, WalletIds, WalletIds));
    }

    /// <summary>
    /// Sets the system-calculated correction amount (the transaction amount and its Main posting); does nothing when it is
    /// unchanged. <see cref="CorrectionRecalculated"/> is raised only when the aggregate has no other unpublished event: a
    /// creation or replacement in the same command already reports the change, so a correction yields a single audit entry
    /// per command.
    /// </summary>
    public void ApplyRecalculatedDelta(decimal amount)
    {
        EnsureIsCorrection();

        var main = PrimaryPosting;
        if (_amount == amount && main.Amount == amount)
        {
            return;
        }

        _amount = amount;
        main.SetAmount(amount);
        UpdatedAt = DateTimeOffset.UtcNow;

        if (DomainEvents.Count == 0)
        {
            Raise(new CorrectionRecalculated(Id, WalletId, OperationDate, AccountId));
        }
    }

    /// <summary>
    /// The account (or its whole wallet) is being deleted: reports the correction as removed. The caller removes the row
    /// physically (a correction is not soft-deletable, ADR-0002, §3; ADR-0013 §9).
    /// </summary>
    public void MarkRemovedWithAccount()
    {
        EnsureIsCorrection();
        Raise(new CorrectionRemoved(Id, WalletId, OperationDate, AccountId));
    }

    // ---- Internals ----

    private static Operation New(
        OperationId id, OperationKind kind, OperationTypeId? operationTypeId, Money amount, DateOnly operationDate,
        decimal? statedBalance, IReadOnlyList<PostingSpec> postings, string? description = null)
    {
        var now = DateTimeOffset.UtcNow;
        var operation = new Operation
        {
            Id = id,
            Kind = kind,
            OperationTypeId = operationTypeId,
            CurrencyId = amount.CurrencyId,
            _amount = amount.Amount,
            _statedBalanceAmount = statedBalance,
            OperationDate = operationDate,
            Description = description,
            CreatedAt = now,
            UpdatedAt = now,
        };

        for (var i = 0; i < postings.Count; i++)
        {
            // The Main posting carries the transaction's id (as a migrated row does, ADR-0014 §5); others get their own.
            var postingId = postings[i].Role == PostingRole.Main ? id.Value : Guid.NewGuid();
            operation._postings.Add(Posting.Create(postingId, postings[i], i, operationDate, kind));
        }

        operation.Raise(new OperationCreated(id, kind, operationDate, operation.AffectedAccountIds, operation.WalletIds));
        return operation;
    }

    /// <summary>
    /// Replaces the postings of an edited transaction. A posting on an account that stays keeps its row (and id) and takes
    /// the new values, so the one-posting-per-account index never sees two rows of one account in a single save.
    /// </summary>
    private void ReplacePostings(IReadOnlyList<PostingSpec> specs)
    {
        var existing = _postings.ToDictionary(p => p.AccountId);
        for (var i = 0; i < specs.Count; i++)
        {
            var spec = specs[i];
            if (existing.Remove(spec.AccountId, out var posting))
            {
                posting.Reassign(spec, i, OperationDate, Kind);
            }
            else
            {
                _postings.Add(Posting.Create(Guid.NewGuid(), spec, i, OperationDate, Kind));
            }
        }

        foreach (var removed in existing.Values)
        {
            _postings.Remove(removed);
        }
    }

    private IReadOnlyList<SpillPartSpec> CurrentSpillParts() => SpillPostings
        .Select(p => new SpillPartSpec(p.AccountId, p.CurrencyId, -p.Amount, p.CoveredAmount ?? 0m, p.Rate ?? 0m, p.IsManualRate))
        .ToList();

    /// <summary>
    /// The postings of an expense (ADR-0012 §2, ADR-0013 §5): each spill part is taken from another account than C, at most
    /// one per account, with positive amounts and rate; together they cover at most the amount; account C carries the rest:
    /// −Main + Σ CoveredAmount = Amount.
    /// </summary>
    private static IReadOnlyList<PostingSpec> ExpensePostings(
        WalletId walletId, AccountId accountId, Money amount, IReadOnlyList<SpillPartSpec> parts)
    {
        if (parts.Any(p => p.AccountId == accountId))
        {
            throw new InvalidSpillPartsException("Часть списания не может относиться к счёту валюты операции — его доля считается как остаток.");
        }

        if (parts.Select(p => p.AccountId).Distinct().Count() != parts.Count)
        {
            throw new InvalidSpillPartsException("С одного счёта может быть только одна часть списания.");
        }

        if (parts.Any(p => p.TakenAmount <= 0 || p.CoveredAmount <= 0 || p.Rate <= 0))
        {
            throw new InvalidSpillPartsException("Суммы и курс части списания должны быть больше нуля.");
        }

        var covered = parts.Sum(p => p.CoveredAmount);
        if (covered > amount.Amount)
        {
            throw new InvalidSpillPartsException("Части с других счетов покрывают больше суммы расхода.");
        }

        var postings = new List<PostingSpec>(parts.Count + 1)
        {
            new(PostingRole.Main, walletId, accountId, amount.CurrencyId, -(amount.Amount - covered)),
        };
        postings.AddRange(parts.Select(p => new PostingSpec(
            PostingRole.Spill, walletId, p.AccountId, p.CurrencyId, -p.TakenAmount, p.CoveredAmount, p.Rate, p.IsManualRate)));
        return postings;
    }

    private static void EnsurePositive(decimal amount)
    {
        if (amount <= 0)
        {
            throw new OperationAmountMustBePositiveException();
        }
    }

    private void EnsureNotCorrection()
    {
        if (IsCorrection)
        {
            throw new CorrectionNotEditableException(Id.Value);
        }
    }

    private void EnsureIsCorrection()
    {
        if (!IsCorrection)
        {
            throw new InvalidOperationException("The transaction is not a stated-balance correction.");
        }
    }
}

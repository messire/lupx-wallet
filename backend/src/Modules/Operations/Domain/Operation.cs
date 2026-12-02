using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// Operation aggregate (ddd-model.md, §2.4). Stores both the user input (Amount +
/// AdjustmentMode — what the user requested) and AppliedDelta — the signed delta actually
/// applied to the account balance, so Update/Delete reverse exactly the effect applied before.
/// Deletion is soft only and reversible (ADR-0002, §3).
///
/// A balance correction (<see cref="IsCorrection"/>, ADR-0003, §6) is a system row created when the
/// user states the account balance at the end of a day: it carries the stated balance, has no
/// operation type, and its Amount = AppliedDelta is the system-calculated signed amount that makes
/// the balance equal the stated one. The user never edits, moves, soft-deletes or restores it; it
/// is removed only together with its account or wallet (ADR-0002, §2; ADR-0013 §9).
///
/// Stage 2 (ADR-0012, ADR-0013 §5): the operation is recorded on <see cref="AccountId"/> — the wallet's account of
/// the operation currency (account C); <see cref="AppliedDelta"/> is the effect on that account only. An expense
/// that account C does not cover is spilled over other accounts of the wallet (<see cref="SpillParts"/>), with the
/// invariant −AppliedDelta + Σ CoveredAmount = Amount. WalletId stays as a denormalization (filters, history, locks).
/// </summary>
public sealed class Operation : AggregateRoot<OperationId>
{
    private readonly List<OperationSpillPart> _spillParts = [];
    private decimal _amount;
    private decimal _appliedDeltaAmount;
    private decimal? _statedBalanceAmount;

    public WalletId WalletId { get; private set; }

    /// <summary>Account C: the wallet's account of the operation currency (ADR-0012 §2).</summary>
    public AccountId AccountId { get; private set; }

    /// <summary>Null only for a balance correction.</summary>
    public OperationTypeId? OperationTypeId { get; private set; }

    public CurrencyId CurrencyId { get; private set; }
    public DateOnly OperationDate { get; private set; }
    public AdjustmentMode? AdjustmentMode { get; private set; }
    public TransferId? TransferId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Soft-deletion moment (ADR-0002, §3); null while the operation is active.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>System row recording a stated balance and its calculated correction (ADR-0003, §6).</summary>
    public bool IsCorrection { get; private set; }

    /// <summary>The balance the user stated for <see cref="OperationDate"/>; set only for a correction.</summary>
    public Money? StatedBalance => _statedBalanceAmount is { } stated ? new Money(stated, CurrencyId) : null;

    public Money Amount => new(_amount, CurrencyId);

    /// <summary>The signed delta actually applied to the balance of account C.</summary>
    public Money AppliedDelta => new(_appliedDeltaAmount, CurrencyId);

    /// <summary>Parts of an expense taken from other accounts, in spilling order; empty for any other operation.</summary>
    public IReadOnlyList<OperationSpillPart> SpillParts => _spillParts.OrderBy(p => p.Position).ToList();

    /// <summary>Every account whose balance the operation changes: account C, then the accounts of the spill parts.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds =>
        [AccountId, .. _spillParts.OrderBy(p => p.Position).Select(p => p.AccountId)];

    private Operation()
    {
        // Только для EF Core.
    }

    /// <param name="spillParts">Parts taken from other accounts (expense only); null or empty — none.</param>
    public static Operation Create(
        OperationId id,
        WalletId walletId,
        AccountId accountId,
        OperationTypeId operationTypeId,
        OperationEffectKind effectKind,
        Money amount,
        DateOnly operationDate,
        AdjustmentMode? adjustmentMode,
        Money appliedDelta,
        IReadOnlyList<SpillPartSpec>? spillParts = null)
    {
        ValidateForStandaloneCreation(effectKind, transferId: null);
        ValidateAmountAndMode(effectKind, amount, adjustmentMode);
        var parts = spillParts ?? [];
        ValidateSpillParts(effectKind, accountId, amount, appliedDelta, parts);

        var now = DateTimeOffset.UtcNow;
        var operation = new Operation
        {
            Id = id,
            WalletId = walletId,
            AccountId = accountId,
            OperationTypeId = operationTypeId,
            CurrencyId = amount.CurrencyId,
            _amount = amount.Amount,
            OperationDate = operationDate,
            AdjustmentMode = adjustmentMode,
            TransferId = null,
            _appliedDeltaAmount = appliedDelta.Amount,
            CreatedAt = now,
            UpdatedAt = now,
        };

        operation.ReplaceSpillParts(parts);
        operation.Raise(new OperationCreated(id, walletId, operationDate, operation.AffectedAccountIds));
        return operation;
    }

    /// <summary>
    /// Creates the correction row for a balance stated for <paramref name="operationDate"/>
    /// (ADR-0003, §6) on an account (ADR-0012 §1). The amount starts at zero; the caller recalculates it from the
    /// account journal.
    /// </summary>
    public static Operation CreateCorrection(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, DateOnly operationDate, decimal statedBalance)
    {
        var now = DateTimeOffset.UtcNow;
        var operation = new Operation
        {
            Id = id,
            WalletId = walletId,
            AccountId = accountId,
            OperationTypeId = null,
            CurrencyId = currencyId,
            _amount = 0m,
            _appliedDeltaAmount = 0m,
            _statedBalanceAmount = statedBalance,
            IsCorrection = true,
            OperationDate = operationDate,
            AdjustmentMode = null,
            TransferId = null,
            CreatedAt = now,
            UpdatedAt = now,
        };

        operation.Raise(new OperationCreated(id, walletId, operationDate, [accountId]));
        return operation;
    }

    /// <summary>
    /// Creates an operation that is a leg of a transfer (called only from Transfer, never
    /// directly). Unlike Create, does not check "Transfer cannot be created directly" — this
    /// is that very leg.
    /// </summary>
    internal static Operation CreateForTransfer(
        OperationId id, WalletId walletId, AccountId accountId, OperationTypeId operationTypeId, Money amount,
        DateOnly operationDate, Money appliedDelta, TransferId transferId)
    {
        var now = DateTimeOffset.UtcNow;
        var operation = new Operation
        {
            Id = id,
            WalletId = walletId,
            AccountId = accountId,
            OperationTypeId = operationTypeId,
            CurrencyId = amount.CurrencyId,
            _amount = amount.Amount,
            OperationDate = operationDate,
            AdjustmentMode = null,
            TransferId = transferId,
            _appliedDeltaAmount = appliedDelta.Amount,
            CreatedAt = now,
            UpdatedAt = now,
        };

        operation.Raise(new OperationCreated(id, walletId, operationDate, [accountId]));
        return operation;
    }

    /// <summary>
    /// UC-13: edits the operation, including moving it to another wallet or account and changing its currency
    /// (ADR-0012 §2: the operation follows the account of its currency; moving to another wallet is equivalent to
    /// deleting from the old one and creating on the new one). The caller reverses the previous effect on the previous
    /// accounts and applies the new one (AppliedDelta on <paramref name="accountId"/> and the spill parts) around this
    /// call.
    /// </summary>
    /// <param name="spillParts">The new spill parts; null keeps the current ones (they are validated against the new values).</param>
    public void Update(
        WalletId walletId,
        AccountId accountId,
        OperationTypeId operationTypeId,
        OperationEffectKind effectKind,
        Money amount,
        DateOnly operationDate,
        AdjustmentMode? adjustmentMode,
        Money appliedDelta,
        IReadOnlyList<SpillPartSpec>? spillParts)
    {
        EnsureEditable();
        ValidateForStandaloneCreation(effectKind, TransferId);
        ValidateAmountAndMode(effectKind, amount, adjustmentMode);
        var parts = spillParts ?? SpillParts.Select(p => p.ToSpec()).ToList();
        ValidateSpillParts(effectKind, accountId, amount, appliedDelta, parts);

        var previousWalletId = WalletId;
        var previousOperationDate = OperationDate;
        var previousAffectedAccountIds = AffectedAccountIds;

        WalletId = walletId;
        AccountId = accountId;
        OperationTypeId = operationTypeId;
        CurrencyId = amount.CurrencyId;
        _amount = amount.Amount;
        OperationDate = operationDate;
        AdjustmentMode = adjustmentMode;
        _appliedDeltaAmount = appliedDelta.Amount;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (spillParts is not null)
        {
            ReplaceSpillParts(parts);
        }

        Raise(new OperationUpdated(
            Id, WalletId, OperationDate, previousOperationDate, previousWalletId, AffectedAccountIds, previousAffectedAccountIds));
    }

    /// <summary>
    /// UC-14, ADR-0002 §3 — soft delete, any date. The row stays (with its spill parts); the caller reverses
    /// AppliedDelta and the parts on the accounts. UpdatedAt is left untouched (DeletedAt carries the moment).
    /// </summary>
    public void SoftDelete()
    {
        EnsureNotCorrection();
        EnsureNotPartOfTransfer();
        MarkDeleted(DateTimeOffset.UtcNow);
    }

    /// <summary>Revokes soft deletion; the caller re-applies AppliedDelta and the parts on the accounts.</summary>
    public void Restore()
    {
        EnsureNotCorrection();
        EnsureNotPartOfTransfer();
        RevokeDeletion();
    }

    /// <summary>Transfer-only entry point (leg deleted together with its transfer, one shared DeletedAt).</summary>
    internal void SoftDeleteAsTransferLeg(DateTimeOffset deletedAt) => MarkDeleted(deletedAt);

    /// <summary>Transfer-only entry point (leg restored together with its transfer).</summary>
    internal void RestoreAsTransferLeg() => RevokeDeletion();

    /// <summary>
    /// Throws if the operation cannot be edited: a correction is checked first (the system
    /// calculates it), then a transfer leg (a leg cannot be restored on its own, so "restore
    /// first" would be misleading), then soft deletion. Lets callers fail before touching other
    /// modules.
    /// </summary>
    public void EnsureEditable()
    {
        EnsureNotCorrection();
        EnsureNotPartOfTransfer();
        EnsureNotDeleted();
    }

    /// <summary>Throws if the operation is soft-deleted.</summary>
    public void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new OperationIsDeletedException(Id.Value);
        }
    }

    /// <summary>
    /// Replaces the stated balance of an existing correction (same row, same id). No change and
    /// no event when the value is the same. The caller then recalculates the amount.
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
        Raise(new OperationUpdated(Id, WalletId, OperationDate, OperationDate, WalletId, [AccountId], [AccountId]));
    }

    /// <summary>
    /// Sets the system-calculated correction amount (Amount = AppliedDelta); does nothing when it
    /// is unchanged. <see cref="CorrectionRecalculated"/> is raised only when the aggregate has no
    /// other unpublished event: a creation or replacement in the same command already reports the
    /// change, so a correction yields a single audit entry per command.
    /// </summary>
    public void ApplyRecalculatedDelta(decimal amount)
    {
        EnsureIsCorrection();

        if (_amount == amount && _appliedDeltaAmount == amount)
        {
            return;
        }

        _amount = amount;
        _appliedDeltaAmount = amount;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (DomainEvents.Count == 0)
        {
            Raise(new CorrectionRecalculated(Id, WalletId, OperationDate, AccountId));
        }
    }

    /// <summary>
    /// The account's currency changed (the deprecated currency change of a wallet with one account, which has no
    /// operations): the stated balance and the amount keep their numbers and follow the currency. Does nothing when
    /// the currency is the same.
    /// </summary>
    public void RebaseCurrency(CurrencyId currencyId)
    {
        EnsureIsCorrection();

        if (CurrencyId == currencyId)
        {
            return;
        }

        CurrencyId = currencyId;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new CorrectionCurrencyChanged(Id, WalletId));
    }

    /// <summary>
    /// The account (or its whole wallet) is being deleted: reports the correction as removed. The caller removes the
    /// row physically (a correction is not soft-deletable, ADR-0002, §3; ADR-0013 §9).
    /// </summary>
    public void MarkRemovedWithAccount()
    {
        EnsureIsCorrection();
        Raise(new CorrectionRemoved(Id, WalletId, OperationDate, AccountId));
    }

    private void MarkDeleted(DateTimeOffset deletedAt)
    {
        if (IsDeleted)
        {
            throw new OperationAlreadyDeletedException(Id.Value);
        }

        DeletedAt = deletedAt;
        Raise(new OperationDeleted(Id, WalletId, OperationDate, AffectedAccountIds));
    }

    private void RevokeDeletion()
    {
        if (!IsDeleted)
        {
            throw new OperationNotDeletedException(Id.Value);
        }

        DeletedAt = null;
        Raise(new OperationRestored(Id, WalletId, OperationDate, AffectedAccountIds));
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
            throw new InvalidOperationException("The operation is not a balance correction.");
        }
    }

    private void EnsureNotPartOfTransfer()
    {
        if (TransferId is not null)
        {
            throw new OperationPartOfTransferException(Id.Value);
        }
    }

    private void ReplaceSpillParts(IReadOnlyList<SpillPartSpec> parts)
    {
        _spillParts.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            _spillParts.Add(OperationSpillPart.Create(parts[i], i));
        }
    }

    /// <summary>
    /// Spill parts (ADR-0012 §2, ADR-0013 §5): only an expense has them; each is taken from another account than C,
    /// at most one per account, with positive amounts and rate; together they cover at most the amount; account C
    /// carries the rest: −AppliedDelta + Σ CoveredAmount = Amount.
    /// </summary>
    private static void ValidateSpillParts(
        OperationEffectKind effectKind, AccountId accountId, Money amount, Money appliedDelta, IReadOnlyList<SpillPartSpec> parts)
    {
        if (parts.Count == 0)
        {
            return;
        }

        if (effectKind != OperationEffectKind.Expense)
        {
            throw new InvalidSpillPartsException("Части списания с других счетов бывают только у расхода.");
        }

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

        if (-appliedDelta.Amount + covered != amount.Amount)
        {
            throw new InvalidOperationException(
                "The share of account C does not match the spill parts: −AppliedDelta + Σ CoveredAmount must equal Amount.");
        }
    }

    private static void ValidateForStandaloneCreation(OperationEffectKind effectKind, TransferId? transferId)
    {
        if (transferId is null && effectKind == OperationEffectKind.Transfer)
        {
            throw new DirectOperationCreationNotAllowedForBehaviorException(nameof(OperationEffectKind.Transfer));
        }
    }

    private static void ValidateAmountAndMode(OperationEffectKind effectKind, Money amount, AdjustmentMode? adjustmentMode)
    {
        if (effectKind == OperationEffectKind.Adjustment)
        {
            if (adjustmentMode is null)
            {
                throw new AdjustmentModeRequiredException();
            }
        }
        else
        {
            if (adjustmentMode is not null)
            {
                throw new AdjustmentModeNotAllowedException();
            }

            if (effectKind != OperationEffectKind.Transfer && amount.Amount <= 0)
            {
                throw new OperationAmountMustBePositiveException();
            }
        }
    }
}

using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// Transfer aggregate (ddd-model.md, §2.5) — coordinates creating exactly two related
/// Operation rows (debit/credit) as a single action (requirements, §4). Holds only
/// references to both operations rather than embedding them — a deliberate trade-off: each
/// Operation stays a full aggregate in its own store, and atomicity is provided at the
/// Application/UnitOfWork level within one transaction.
///
/// Stage 2 (ADR-0012 §3, ADR-0013 §7): a transfer moves money between any two different accounts — of one wallet or
/// of two — possibly of different currencies. <see cref="Amount"/> is debited from the source account in its currency,
/// <see cref="TargetAmount"/> is credited to the target account in its currency; <see cref="Rate"/> = TargetAmount /
/// Amount. Within one currency the two amounts are equal (Q10, no fee). The wallets stay as a denormalization.
/// </summary>
public sealed class Transfer : AggregateRoot<TransferId>
{
    private decimal _amount;
    private decimal _targetAmount;

    public WalletId SourceWalletId { get; private set; }
    public WalletId TargetWalletId { get; private set; }
    public AccountId SourceAccountId { get; private set; }
    public AccountId TargetAccountId { get; private set; }
    public OperationId SourceOperationId { get; private set; }
    public OperationId TargetOperationId { get; private set; }

    /// <summary>Currency of the source account (of <see cref="Amount"/>).</summary>
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Currency of the target account (of <see cref="TargetAmount"/>).</summary>
    public CurrencyId TargetCurrencyId { get; private set; }

    public DateOnly TransferDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Soft-deletion moment (ADR-0002, §3), shared with both legs; null while active.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>Debited from the source account, in its currency.</summary>
    public Money Amount => new(_amount, CurrencyId);

    /// <summary>Credited to the target account, in its currency.</summary>
    public Money TargetAmount => new(_targetAmount, TargetCurrencyId);

    /// <summary>TargetAmount / Amount; 1 within one currency.</summary>
    public decimal Rate => _targetAmount / _amount;

    private Transfer()
    {
        // Только для EF Core.
    }

    /// <summary>
    /// Creates the transfer and both its operations atomically in memory (persistence of all three goes through
    /// Application/UnitOfWork in one transaction). The accounts and their wallets are resolved by the caller
    /// (Application, ADR-0001); <paramref name="amount"/> carries the source account currency,
    /// <paramref name="targetAmount"/> — the target account currency.
    /// </summary>
    public static (Transfer Transfer, Operation SourceOperation, Operation TargetOperation) Create(
        TransferId id,
        WalletId sourceWalletId,
        AccountId sourceAccountId,
        WalletId targetWalletId,
        AccountId targetAccountId,
        OperationTypeId operationTypeId,
        Money amount,
        Money targetAmount,
        DateOnly transferDate)
    {
        if (sourceAccountId == targetAccountId)
        {
            throw new TransferSameAccountException();
        }

        if (amount.Amount <= 0)
        {
            throw new OperationAmountMustBePositiveException();
        }

        if (targetAmount.Amount <= 0)
        {
            throw new TransferTargetAmountMustBePositiveException();
        }

        // Q10: within one currency the credited amount equals the debited one — no fee.
        if (amount.CurrencyId == targetAmount.CurrencyId && amount.Amount != targetAmount.Amount)
        {
            throw new TransferTargetAmountMismatchException();
        }

        var now = DateTimeOffset.UtcNow;
        var sourceOperationId = OperationId.New();
        var targetOperationId = OperationId.New();

        var transfer = new Transfer
        {
            Id = id,
            SourceWalletId = sourceWalletId,
            TargetWalletId = targetWalletId,
            SourceAccountId = sourceAccountId,
            TargetAccountId = targetAccountId,
            SourceOperationId = sourceOperationId,
            TargetOperationId = targetOperationId,
            CurrencyId = amount.CurrencyId,
            _amount = amount.Amount,
            TargetCurrencyId = targetAmount.CurrencyId,
            _targetAmount = targetAmount.Amount,
            TransferDate = transferDate,
            CreatedAt = now,
        };

        var sourceOperation = Operation.CreateForTransfer(
            sourceOperationId, sourceWalletId, sourceAccountId, operationTypeId, amount, transferDate, amount.Negate(), id);
        var targetOperation = Operation.CreateForTransfer(
            targetOperationId, targetWalletId, targetAccountId, operationTypeId, targetAmount, transferDate, targetAmount, id);

        transfer.Raise(new TransferCreated(id, sourceWalletId, targetWalletId, sourceAccountId, targetAccountId));
        return (transfer, sourceOperation, targetOperation);
    }

    /// <summary>
    /// UC-16, ADR-0002 §3 — soft-deletes the transfer and both legs as a whole, any date. All
    /// three rows get the same DeletedAt. The caller reverses each leg's AppliedDelta on its account.
    /// </summary>
    public void SoftDelete(Operation sourceOperation, Operation targetOperation)
    {
        EnsureLegs(sourceOperation, targetOperation);

        if (IsDeleted)
        {
            throw new TransferAlreadyDeletedException(Id.Value);
        }

        var deletedAt = DateTimeOffset.UtcNow;
        sourceOperation.SoftDeleteAsTransferLeg(deletedAt);
        targetOperation.SoftDeleteAsTransferLeg(deletedAt);

        DeletedAt = deletedAt;
        Raise(new TransferDeleted(Id));
    }

    /// <summary>Revokes soft deletion of the transfer and both legs; the caller re-applies each leg's AppliedDelta.</summary>
    public void Restore(Operation sourceOperation, Operation targetOperation)
    {
        EnsureLegs(sourceOperation, targetOperation);

        if (!IsDeleted)
        {
            throw new TransferNotDeletedException(Id.Value);
        }

        sourceOperation.RestoreAsTransferLeg();
        targetOperation.RestoreAsTransferLeg();

        DeletedAt = null;
        Raise(new TransferRestored(Id));
    }

    private void EnsureLegs(Operation sourceOperation, Operation targetOperation)
    {
        if (sourceOperation.Id != SourceOperationId || targetOperation.Id != TargetOperationId)
        {
            throw new TransferLegMismatchException(Id.Value);
        }
    }
}

using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// A posting of a financial transaction (ADR-0014 §1): a signed amount on one account, in that account's currency.
/// Child entity of <see cref="Operation"/> (table operations.postings): created, changed, deleted and restored only
/// through the transaction — it has no public mutators. The balance of an account is its initial balance plus the
/// postings of the non-deleted transactions.
/// <para>
/// <see cref="OperationDate"/> and <see cref="TransactionKind"/> repeat the transaction's values (written by the
/// aggregate only): they carry the index (account_id, operation_date) and the database-level uniqueness of a stated
/// balance per account and date (ux_postings_correction_account_date).
/// </para>
/// </summary>
public sealed class Posting
{
    /// <summary>
    /// The Main posting of a transaction created after issue #46 has the transaction's id; a migrated row keeps the id
    /// of its source: the operation, the spill part or the transfer leg (ADR-0014 §5).
    /// </summary>
    public Guid Id { get; private set; }

    public PostingRole Role { get; private set; }

    /// <summary>Wallet of <see cref="AccountId"/> (an account never changes its wallet); denormalized for filters and locks.</summary>
    public WalletId WalletId { get; private set; }

    public AccountId AccountId { get; private set; }

    /// <summary>Currency of the account.</summary>
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Signed change of the account balance, in the account currency.</summary>
    public decimal Amount { get; private set; }

    /// <summary>Order inside the transaction (0-based): the primary posting first, then the spill in spilling order or the transfer target.</summary>
    public int Position { get; private set; }

    /// <summary>Spill only: unsigned amount covered, in the transaction currency (&gt; 0).</summary>
    public decimal? CoveredAmount { get; private set; }

    /// <summary>
    /// Spill: account-currency units per one transaction-currency unit (the current rate for a computed part,
    /// |Amount| / CoveredAmount for a part sent by the client); TransferTarget: target / source amount. Null otherwise.
    /// </summary>
    public decimal? Rate { get; private set; }

    /// <summary>The rate was entered by the user (ADR-0012 М2, М7) — Spill and TransferTarget only.</summary>
    public bool IsManualRate { get; private set; }

    /// <summary>Date of the transaction (denormalized).</summary>
    public DateOnly OperationDate { get; private set; }

    /// <summary>Kind of the transaction (denormalized).</summary>
    public OperationKind TransactionKind { get; private set; }

    private Posting()
    {
        // Только для EF Core.
    }

    internal static Posting Create(Guid id, PostingSpec spec, int position, DateOnly operationDate, OperationKind kind) => new()
    {
        Id = id,
        Role = spec.Role,
        WalletId = spec.WalletId,
        AccountId = spec.AccountId,
        CurrencyId = spec.CurrencyId,
        Amount = spec.Amount,
        CoveredAmount = spec.CoveredAmount,
        Rate = spec.Rate,
        IsManualRate = spec.IsManualRate,
        Position = position,
        OperationDate = operationDate,
        TransactionKind = kind,
    };

    /// <summary>The same account takes a new role or amount inside the same transaction (an edit keeps the row).</summary>
    internal void Reassign(PostingSpec spec, int position, DateOnly operationDate, OperationKind kind)
    {
        Role = spec.Role;
        CurrencyId = spec.CurrencyId;
        Amount = spec.Amount;
        CoveredAmount = spec.CoveredAmount;
        Rate = spec.Rate;
        IsManualRate = spec.IsManualRate;
        Position = position;
        OperationDate = operationDate;
        TransactionKind = kind;
    }

    /// <summary>The system recalculated a stated-balance correction.</summary>
    internal void SetAmount(decimal amount) => Amount = amount;

    internal PostingSpec ToSpec() => new(Role, WalletId, AccountId, CurrencyId, Amount, CoveredAmount, Rate, IsManualRate);
}

/// <summary>The values of a posting the aggregate builds (internal: callers pass amounts and spill parts, never postings).</summary>
internal sealed record PostingSpec(
    PostingRole Role,
    WalletId WalletId,
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal? CoveredAmount = null,
    decimal? Rate = null,
    bool IsManualRate = false);

/// <summary>
/// Input for a spill part of an expense (ADR-0012 §2): <paramref name="TakenAmount"/> — taken from the account, in the
/// account currency, &gt; 0; <paramref name="CoveredAmount"/> — covered, in the transaction currency, &gt; 0. The
/// account belongs to the wallet of the expense.
/// </summary>
public sealed record SpillPartSpec(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal TakenAmount,
    decimal CoveredAmount,
    decimal Rate,
    bool IsManualRate);

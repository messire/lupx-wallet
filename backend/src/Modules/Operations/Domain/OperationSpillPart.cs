using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// A spill part of an expense (ADR-0012 §2, ADR-0013 §5): the share of the expense taken from another account of the
/// wallet when account C (the account of the operation currency) does not hold enough. Child entity of
/// <see cref="Operation"/> (table operations.operation_spill_parts): deleted, restored and audited together with the
/// operation; never changed on its own. Invariant of the operation: −AppliedDelta + Σ CoveredAmount = Amount.
/// </summary>
public sealed class OperationSpillPart
{
    /// <summary>Surrogate key: replacing the parts of an operation deletes the old rows and inserts new ones.</summary>
    public Guid Id { get; private set; }

    public AccountId AccountId { get; private set; }

    /// <summary>Currency of the account the part is taken from.</summary>
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Signed amount taken from the account, in the account currency (negative for an expense).</summary>
    public decimal Amount { get; private set; }

    /// <summary>Unsigned amount covered by this part, in the operation currency (&gt; 0).</summary>
    public decimal CoveredAmount { get; private set; }

    /// <summary>
    /// Account-currency units per one operation-currency unit. The rate applied: the current rate for a part computed by
    /// the server (an exhausted account is taken whole, so its CoveredAmount = |Amount| / Rate), |Amount| / CoveredAmount
    /// for a part sent by the client.
    /// </summary>
    public decimal Rate { get; private set; }

    /// <summary>The rate was set by the user (ADR-0012 М7) rather than the current one.</summary>
    public bool IsManualRate { get; private set; }

    /// <summary>Order of spilling (0-based): accounts are listed in the order they were taken from.</summary>
    public int Position { get; private set; }

    private OperationSpillPart()
    {
        // Только для EF Core.
    }

    internal static OperationSpillPart Create(SpillPartSpec spec, int position) => new()
    {
        Id = Guid.NewGuid(),
        AccountId = spec.AccountId,
        CurrencyId = spec.CurrencyId,
        Amount = -spec.TakenAmount,
        CoveredAmount = spec.CoveredAmount,
        Rate = spec.Rate,
        IsManualRate = spec.IsManualRate,
        Position = position,
    };

    internal SpillPartSpec ToSpec() => new(AccountId, CurrencyId, -Amount, CoveredAmount, Rate, IsManualRate);
}

/// <summary>
/// Input for a spill part. <paramref name="TakenAmount"/> — taken from the account, in the account currency, &gt; 0;
/// <paramref name="CoveredAmount"/> — covered, in the operation currency, &gt; 0.
/// </summary>
public sealed record SpillPartSpec(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal TakenAmount,
    decimal CoveredAmount,
    decimal Rate,
    bool IsManualRate);

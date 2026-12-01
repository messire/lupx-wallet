namespace LupexWallet.Planning.Domain;

/// <summary>
/// Plan amount from a date on (ADR-0010 §6, В12): occurrences whose original date is on or after
/// <see cref="EffectiveFrom"/> plan this amount until the next change. Earlier occurrences keep the
/// plan amount or an earlier change.
/// </summary>
public sealed class PlannedAmountChange
{
    public DateOnly EffectiveFrom { get; private set; }
    public decimal Amount { get; private set; }

    private PlannedAmountChange()
    {
        // Только для EF Core.
    }

    internal PlannedAmountChange(DateOnly effectiveFrom, decimal amount)
    {
        EffectiveFrom = effectiveFrom;
        Amount = amount;
    }
}

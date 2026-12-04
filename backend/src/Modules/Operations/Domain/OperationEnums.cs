namespace LupexWallet.Operations.Domain;

/// <summary>
/// Manual adjustment input mode. Only a change by an amount: stating the new balance for a date
/// is a separate action that creates a stated-balance correction (ADR-0003, §6). Since ADR-0014 the mode is not stored:
/// it is the input of a transaction of kind DeltaAdjustment and is reported back as Delta for that kind.
/// </summary>
public enum AdjustmentMode
{
    Delta,
}

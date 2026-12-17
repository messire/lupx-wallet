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

/// <summary>
/// How the optional fee of a transfer is given (issue #120, ADR-0012 §3): a fixed amount in the source currency, or a
/// percent of the transfer amount N (the fee is charged on top of N; owner's decision of 2026-12-16).
/// </summary>
public enum TransferFeeMode
{
    Fixed,
    Percent,
}

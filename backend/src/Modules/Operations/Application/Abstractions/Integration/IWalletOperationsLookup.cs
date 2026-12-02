using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Narrow read-only port published by Operations for BalanceHistory (ADR-0003, mirrors
/// ADR-0001) — signed daily deltas (including both transfer legs, stored as plain Operation
/// rows with AppliedDelta already set, see Transfer.Create) and balance corrections (ADR-0003, §6),
/// which are rows of the same table with the system-calculated amount, needed to reconstruct a wallet's
/// balance on an arbitrary date without recomputing operation-type behavior.
/// </summary>
public interface IWalletOperationsLookup
{
    /// <summary>
    /// Stage 2 (ADR-0012, ADR-0013 §3): signed daily deltas of one account up to and including
    /// <paramref name="throughDate"/>, ascending — AppliedDelta of non-deleted operations on the account plus
    /// the signed amounts of non-deleted spill parts taken from it (ADR-0012 §2), in the account currency.
    /// Soft-deleted operations are excluded (ADR-0002 §3).
    /// </summary>
    Task<IReadOnlyList<DailyOperationsDelta>> GetDailyAccountDeltasUpToAsync(
        AccountId accountId, DateOnly throughDate, CancellationToken cancellationToken);
}

public sealed record DailyOperationsDelta(DateOnly OperationDate, decimal DeltaAmount);

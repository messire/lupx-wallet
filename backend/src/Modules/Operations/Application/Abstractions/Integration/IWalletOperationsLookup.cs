using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Narrow read-only port published by Operations for BalanceHistory (ADR-0003, mirrors
/// ADR-0001) — signed daily sums of the postings of an account (every kind: incomes, expenses and their spill, both
/// sides of a transfer, delta adjustments and stated-balance corrections, ADR-0014 §1), needed to reconstruct an
/// account's balance on an arbitrary date without recomputing operation-type behavior.
/// </summary>
public interface IWalletOperationsLookup
{
    /// <summary>
    /// Stage 2 (ADR-0012, ADR-0013 §3): signed daily deltas of one account up to and including
    /// <paramref name="throughDate"/>, ascending — the postings on the account of the non-deleted transactions, in the
    /// account currency. Soft-deleted transactions are excluded (ADR-0002 §3).
    /// </summary>
    Task<IReadOnlyList<DailyOperationsDelta>> GetDailyAccountDeltasUpToAsync(
        AccountId accountId, DateOnly throughDate, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0017 §8 (batch closing balances, no N+1): the same daily deltas as
    /// <see cref="GetDailyAccountDeltasUpToAsync"/> for several accounts in one query, ascending per account; an account
    /// without postings is absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<AccountId, IReadOnlyList<DailyOperationsDelta>>> GetDailyDeltasOfAccountsUpToAsync(
        IReadOnlyCollection<AccountId> accountIds, DateOnly throughDate, CancellationToken cancellationToken);
}

public sealed record DailyOperationsDelta(DateOnly OperationDate, decimal DeltaAmount);

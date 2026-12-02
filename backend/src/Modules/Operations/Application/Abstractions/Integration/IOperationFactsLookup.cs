using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Read-only port published by Operations (ADR-0010): facts about real operations that other
/// modules link to (repayments, plan executions) or aggregate (budget execution).
/// </summary>
public interface IOperationFactsLookup
{
    /// <summary>Operations by id, including soft-deleted ones; unknown ids are omitted.</summary>
    Task<IReadOnlyList<OperationFact>> GetByIdsAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken);

    /// <summary>
    /// Non-deleted user operations (no balance corrections, no transfer legs) with
    /// <paramref name="from"/> ≤ OperationDate ≤ <paramref name="to"/>.
    /// </summary>
    Task<IReadOnlyList<OperationFact>> ListInRangeAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <param name="Amount">Unsigned amount as entered, in the operation currency.</param>
/// <param name="AppliedDelta">
/// Signed effect on the operation's own account (account C, negative for an expense). With spill parts
/// (ADR-0012 §2) it is only the share of account C: −AppliedDelta + Σ CoveredAmount = Amount.
/// </param>
/// <param name="AccountId">Account C of the operation (ADR-0013 §3). Null only until W1 fills it.</param>
/// <param name="Parts">Spill parts taken from other accounts; empty or null when there are none.</param>
public sealed record OperationFact(
    OperationId OperationId,
    WalletId WalletId,
    OperationTypeId? OperationTypeId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal AppliedDelta,
    DateOnly OperationDate,
    bool IsTransferLeg,
    bool IsCorrection,
    bool IsDeleted,
    AccountId? AccountId = null,
    IReadOnlyList<OperationPartFact>? Parts = null);

/// <summary>A spill part of an expense taken from another account (ADR-0012 §2, ADR-0013 §5).</summary>
/// <param name="Amount">Signed amount taken from the account, in the account currency (negative for an expense).</param>
/// <param name="CoveredAmount">Unsigned amount covered, in the operation currency.</param>
/// <param name="Rate">|Amount| / CoveredAmount — account-currency units per one operation-currency unit.</param>
public sealed record OperationPartFact(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal CoveredAmount,
    decimal Rate,
    bool IsManualRate);

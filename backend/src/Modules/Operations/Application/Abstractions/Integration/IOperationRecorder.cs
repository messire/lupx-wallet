using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Writing port published by Operations for modules that record a real operation as part of
/// their own command (ADR-0010: debt/loan repayment, execution of a planned transaction).
/// Runs the regular CreateOperation use case inside the caller's transaction, so balance,
/// balance history and audit behave exactly as for an operation created through the API.
/// </summary>
public interface IOperationRecorder
{
    Task<RecordedOperation> RecordAsync(
        WalletId walletId, OperationTypeId operationTypeId, decimal amount, DateOnly operationDate,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stage 2 (ADR-0012 §2, М17; ADR-0013 §3): records an operation in <see cref="OperationRecordRequest.CurrencyId"/>
    /// on the wallet's account of that currency (created when missing, К1); an expense is spilled over the other
    /// accounts exactly as POST /operations does, or by the explicit <see cref="OperationRecordRequest.Parts"/>.
    /// Replaces the overload above in W1 (Funds, Debts, Planning).
    /// </summary>
    Task<RecordedOperation> RecordAsync(OperationRecordRequest request, CancellationToken cancellationToken);
}

/// <param name="CurrencyId">Operation currency; null — the currency of the wallet's single account.</param>
/// <param name="Parts">Explicit spill parts (expense only); null — the server computes them.</param>
public sealed record OperationRecordRequest(
    WalletId WalletId,
    OperationTypeId OperationTypeId,
    CurrencyId? CurrencyId,
    decimal Amount,
    DateOnly OperationDate,
    IReadOnlyList<OperationPartInput>? Parts);

/// <summary>An explicit spill part from another account (ADR-0012 М7): Amount in the account currency, CoveredAmount in the operation currency, both &gt; 0.</summary>
public sealed record OperationPartInput(AccountId AccountId, decimal Amount, decimal CoveredAmount);

/// <param name="AccountId">Account C of the operation; null only until W1 fills it.</param>
/// <param name="Parts">Spill parts taken from other accounts; empty or null when there are none.</param>
public sealed record RecordedOperation(
    OperationId OperationId,
    WalletId WalletId,
    CurrencyId CurrencyId,
    decimal Amount,
    DateOnly OperationDate,
    AccountId? AccountId = null,
    IReadOnlyList<OperationPartFact>? Parts = null);

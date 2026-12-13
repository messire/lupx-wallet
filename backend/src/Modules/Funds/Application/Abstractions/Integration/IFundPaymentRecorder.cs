using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Writing port published by Funds for Planning (release blocker #96; ADR-0020 §2, §4; ADR-0001 §2, way c): the
/// execution of a planned payment linked to a fund (PlannedTransaction.FundId) is a spending of that fund. It runs the
/// same workflow as POST /funds/{id}/spendings — one expense operation, the spending linked to the fund (spent ↑) and the
/// fund's reserve released on every account the operation touched (B9) — inside the caller's transaction; the caller
/// links the returned operation to the occurrence. Funds' errors (fund-conflict, fund-validation-error, rate-required)
/// are answered as they are (api-design.md, «Ошибки вложенных команд»).
/// </summary>
public interface IFundPaymentRecorder
{
    Task<RecordedOperation> RecordAsync(FundPaymentRequest request, CancellationToken cancellationToken);
}

/// <param name="CurrencyId">The payment currency (the plan currency); may differ from the fund currency (ADR-0012 М8).</param>
/// <param name="ManualRate">Units of the fund currency per one unit of the payment currency; null — the current rate.</param>
/// <param name="Parts">Explicit spill parts from other accounts (ADR-0012 М7); null — the server computes them.</param>
public sealed record FundPaymentRequest(
    FundId FundId,
    WalletId WalletId,
    OperationTypeId OperationTypeId,
    CurrencyId CurrencyId,
    decimal Amount,
    DateOnly PaymentDate,
    decimal? ManualRate,
    IReadOnlyList<OperationPartInput>? Parts);

using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Records a spending towards a fund as a regular expense operation (ADR-0010 §4, B13) through
/// <see cref="IOperationRecorder"/>, inside the caller's transaction — the same mechanism as a loan
/// payment (Debts' ExpensePaymentRecorder). Checks what Operations would reject, up front, so the
/// client gets a Funds error instead of an Operations one.
/// </summary>
public sealed class FundSpendingRecorder(
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IOperationRecorder operationRecorder)
{
    /// <summary>Returns the wallet currency; the caller compares it with the fund currency.</summary>
    public async Task<CurrencyId> ValidateAsync(
        WalletId walletId, OperationTypeId operationTypeId, DateOnly spendingDate, CancellationToken cancellationToken)
    {
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new FundSpendingOperationTypeNotFoundException();
        if (!operationType.IsActive)
        {
            throw new FundSpendingOperationTypeInactiveException();
        }

        if (operationType.BehaviorKindCode != "Expense")
        {
            throw new FundSpendingOperationTypeNotExpenseException();
        }

        var wallet = await walletBalanceGateway.GetAsync(walletId, cancellationToken)
            ?? throw new FundWalletNotFoundException();

        // Same bounds as Operations' OperationDateValidator.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (spendingDate < wallet.AccountingStartDate || spendingDate > today)
        {
            throw new FundSpendingDateOutOfRangeException(spendingDate, wallet.AccountingStartDate, today);
        }

        return wallet.CurrencyId;
    }

    public Task<RecordedOperation> RecordAsync(
        WalletId walletId, OperationTypeId operationTypeId, decimal amount, DateOnly spendingDate, CancellationToken cancellationToken) =>
        operationRecorder.RecordAsync(walletId, operationTypeId, amount, spendingDate, cancellationToken);
}

using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Records a loan payment as a regular expense operation (ADR-0010 §3, B4) through <see cref="IOperationRecorder"/>,
/// inside the caller's transaction. Stage 2 (ADR-0012 М17, К9 = A): the expense is in the loan currency on the
/// wallet's account of that currency (created when missing, К1), spilled over the other accounts as POST /operations
/// does, or by the explicit parts — any wallet, no "wallet in the loan currency" restriction. Checks what Operations
/// would reject, up front, so the client gets a Debts error instead of an Operations one.
/// </summary>
public sealed class ExpensePaymentRecorder(
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IOperationRecorder operationRecorder,
    IBusinessDateProvider businessDateProvider)
{
    public async Task ValidateAsync(
        WalletId walletId, CurrencyId currencyId, OperationTypeId operationTypeId, DateOnly paymentDate, CancellationToken cancellationToken)
    {
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new PaymentOperationTypeNotFoundException();
        if (!operationType.IsActive)
        {
            throw new PaymentOperationTypeInactiveException();
        }

        if (operationType.Behavior != OperationKind.Expense)
        {
            throw new PaymentOperationTypeNotExpenseException();
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        if (accounts.Count == 0)
        {
            throw new PaymentWalletNotFoundException();
        }

        // Same bounds as Operations' OperationDateValidator, on the account of the loan currency. Without such an
        // account it is created with the wallet's date (К1) and Operations checks the date itself.
        if (accounts.FirstOrDefault(a => a.CurrencyId == currencyId) is { } account)
        {
            var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
            if (paymentDate < account.AccountingStartDate || paymentDate > today)
            {
                throw new PaymentDateOutOfRangeException(paymentDate, account.AccountingStartDate, today);
            }
        }
    }

    public Task<RecordedOperation> RecordAsync(
        WalletId walletId,
        OperationTypeId operationTypeId,
        CurrencyId currencyId,
        decimal amount,
        DateOnly paymentDate,
        IReadOnlyList<OperationPartInput>? parts,
        CancellationToken cancellationToken) =>
        operationRecorder.RecordAsync(
            new OperationRecordRequest(walletId, operationTypeId, currencyId, amount, paymentDate, parts), cancellationToken);
}

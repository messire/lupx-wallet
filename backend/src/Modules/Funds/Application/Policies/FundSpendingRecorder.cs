using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Records a spending towards a fund as a regular expense operation (ADR-0010 §4, B13) through
/// <see cref="IOperationRecorder"/>, inside the caller's transaction — the same mechanism as a loan payment (Debts'
/// ExpensePaymentRecorder). Stage 2 (ADR-0012 М8, §2): any wallet, the expense in the requested currency on the
/// wallet's account of that currency (created when missing, К1), spilled over the other accounts as POST /operations
/// does, or by the explicit parts. Checks what Operations would reject, up front, so the client gets a Funds error
/// instead of an Operations one.
/// </summary>
public sealed class FundSpendingRecorder(
    IOperationTypeLookup operationTypeLookup,
    ICurrencyLookup currencyLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IOperationRecorder operationRecorder,
    IBusinessDateProvider businessDateProvider)
{
    /// <param name="currencyId">The spending currency; a currency other than the fund's must be active.</param>
    public async Task ValidateAsync(
        WalletId walletId,
        CurrencyId currencyId,
        CurrencyId fundCurrencyId,
        OperationTypeId operationTypeId,
        DateOnly spendingDate,
        CancellationToken cancellationToken)
    {
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new FundSpendingOperationTypeNotFoundException();
        if (!operationType.IsActive)
        {
            throw new FundSpendingOperationTypeInactiveException();
        }

        if (operationType.Behavior != OperationKind.Expense)
        {
            throw new FundSpendingOperationTypeNotExpenseException();
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        if (accounts.Count == 0)
        {
            throw new FundWalletNotFoundException();
        }

        var account = accounts.FirstOrDefault(a => a.CurrencyId == currencyId);
        if (account is null && currencyId != fundCurrencyId)
        {
            // The account will be created (К1) — only in an active currency.
            _ = await currencyLookup.GetAsync(currencyId, cancellationToken) ?? throw new FundCurrencyNotFoundException();
        }

        // Same bounds as Operations' OperationDateValidator, on the account of the spending currency. Without such an
        // account it is created with the wallet's date (К1) and Operations checks the date itself.
        if (account is not null)
        {
            var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
            if (spendingDate < account.AccountingStartDate || spendingDate > today)
            {
                throw new FundSpendingDateOutOfRangeException(spendingDate, account.AccountingStartDate, today);
            }
        }
    }

    public Task<RecordedOperation> RecordAsync(
        WalletId walletId,
        OperationTypeId operationTypeId,
        CurrencyId currencyId,
        decimal amount,
        DateOnly spendingDate,
        IReadOnlyList<OperationPartInput>? parts,
        CancellationToken cancellationToken,
        string? description = null) =>
        operationRecorder.RecordAsync(
            new OperationRecordRequest(walletId, operationTypeId, currencyId, amount, spendingDate, parts, description), cancellationToken);
}

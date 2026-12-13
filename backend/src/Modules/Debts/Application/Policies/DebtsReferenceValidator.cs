using LupexWallet.Debts.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Debts.Application;

/// <summary>Validates references of Debts commands through other modules' ports (ADR-0001 §2).</summary>
public sealed class DebtsReferenceValidator(
    ICreditorRepository creditors,
    ICurrencyLookup currencyLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IOperationTypeLookup operationTypeLookup)
{
    /// <summary>The creditor must exist; it must be active unless it is the unchanged current one.</summary>
    public async Task EnsureCreditorAsync(CreditorId creditorId, CreditorId? currentCreditorId, CancellationToken cancellationToken)
    {
        var creditor = await creditors.GetByIdAsync(creditorId, cancellationToken)
            ?? throw new CreditorReferenceNotFoundException();
        if (!creditor.IsActive && creditorId != currentCreditorId)
        {
            throw new CreditorReferenceInactiveException();
        }
    }

    public async Task EnsureCurrencyAsync(CurrencyId currencyId, CancellationToken cancellationToken)
    {
        _ = await currencyLookup.GetAsync(currencyId, cancellationToken)
            ?? throw new DebtsCurrencyReferenceNotFoundException();
    }

    /// <summary>
    /// The default payment wallet (ADR-0020 §2, R1b) must exist; a newly chosen one must not be archived. The wallet need not
    /// have an account in the loan currency: the forecast then has no account and releases no reserve (no account is created).
    /// </summary>
    public async Task EnsureDefaultWalletAsync(WalletId? walletId, WalletId? currentWalletId, CancellationToken cancellationToken)
    {
        if (walletId is not { } id)
        {
            return;
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(id, cancellationToken);
        if (accounts.Count == 0)
        {
            throw new LoanDefaultWalletNotFoundException();
        }

        if (accounts[0].IsWalletArchived && id != currentWalletId)
        {
            throw new LoanDefaultWalletArchivedException();
        }
    }

    /// <summary>The expense type of a loan (ADR-0020 §2, R1b): exists, has the Expense behavior, active unless unchanged.</summary>
    public async Task EnsureExpenseTypeAsync(
        OperationTypeId? operationTypeId, OperationTypeId? currentOperationTypeId, CancellationToken cancellationToken)
    {
        if (operationTypeId is not { } id)
        {
            return;
        }

        var type = await operationTypeLookup.GetAsync(id, cancellationToken) ?? throw new LoanExpenseTypeNotFoundException();
        if (type.Behavior != OperationKind.Expense)
        {
            throw new LoanExpenseTypeNotExpenseException();
        }

        if (!type.IsActive && id != currentOperationTypeId)
        {
            throw new LoanExpenseTypeInactiveException();
        }
    }
}

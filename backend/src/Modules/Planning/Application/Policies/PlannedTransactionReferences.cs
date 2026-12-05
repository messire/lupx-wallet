using LupexWallet.Planning.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Validates the references of a plan through other modules' ports (ADR-0001 §2): operation type
/// (exists, Income/Expense, active unless unchanged), active currency (unless unchanged) and the
/// optional wallet — of any currency since stage 2 (ADR-0012 «Последствия»).
/// </summary>
public sealed class PlannedTransactionReferences(
    IOperationTypeLookup operationTypeLookup,
    ICurrencyLookup currencyLookup,
    IWalletBalanceGateway walletBalanceGateway)
{
    public async Task<PlannedDirection> ResolveDirectionAsync(
        OperationTypeId operationTypeId, OperationTypeId? currentOperationTypeId, CancellationToken cancellationToken)
    {
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new PlannedOperationTypeNotFoundException();

        if (!operationType.IsActive && operationTypeId != currentOperationTypeId)
        {
            throw new PlannedOperationTypeInactiveException();
        }

        return ToDirection(operationType.Behavior);
    }

    public async Task EnsureCurrencyAsync(CurrencyId currencyId, CurrencyId? currentCurrencyId, CancellationToken cancellationToken)
    {
        if (currencyId == currentCurrencyId)
        {
            return;
        }

        _ = await currencyLookup.GetAsync(currencyId, cancellationToken) ?? throw new PlannedCurrencyNotFoundException();
    }

    /// <summary>
    /// The wallet exists (stage 2, ADR-0012 «Последствия»: of any currency). Returns its accounts, archived included.
    /// </summary>
    public async Task<IReadOnlyList<AccountBalanceInfo>> GetWalletAccountsAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        return accounts.Count == 0 ? throw new PlannedWalletNotFoundException() : accounts;
    }

    /// <summary>A plan is an income or an expense (ADR-0010 §6); a DeltaAdjustment type is not supported.</summary>
    public static PlannedDirection ToDirection(OperationKind behavior) => behavior switch
    {
        OperationKind.Income => PlannedDirection.Income,
        OperationKind.Expense => PlannedDirection.Expense,
        _ => throw new PlannedOperationTypeBehaviorNotSupportedException(),
    };
}

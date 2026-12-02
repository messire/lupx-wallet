using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Pre-stage-2 shorthands for single-currency scenarios: a wallet with one account whose id is the wallet id (a migrated
/// wallet, ADR-0013 §2), so the tests written for per-wallet reserves keep their meaning on the per-account model.
/// </summary>
internal static class FundTestExtensions
{
    public static AccountId Account(this WalletId walletId) => AccountId.OfMigratedWallet(walletId);

    public static void Reserve(this Fund fund, WalletId walletId, CurrencyId currencyId, decimal amount) =>
        fund.Reserve(walletId, walletId.Account(), currencyId, amount);

    public static void Release(this Fund fund, WalletId walletId, decimal amount) => fund.Release(walletId.Account(), amount);

    public static decimal AllocatedOn(this Fund fund, WalletId walletId) => fund.AllocatedOn(walletId.Account());

    public static decimal ReleaseForPayment(
        this Fund fund, WalletId walletId, OperationId operationId, decimal amount, decimal? paymentAmount = null) =>
        fund.ReleaseForPayment(walletId, walletId.Account(), operationId, amount, paymentAmount);

    public static decimal ReleasedBy(this Fund fund, OperationId operationId, WalletId walletId) =>
        fund.ReleasedBy(operationId, walletId.Account());

    public static decimal RestoreLinkedRelease(this Fund fund, OperationId operationId, WalletId walletId, decimal maxAmount) =>
        fund.RestoreLinkedRelease(operationId, walletId.Account(), maxAmount);

    /// <summary>A spending in the fund currency (converted amount = amount).</summary>
    public static FundSpending RecordSpending(
        this Fund fund, OperationId operationId, WalletId walletId, Money amount, DateOnly spendingDate, decimal countedSpent) =>
        fund.RecordSpending(operationId, walletId, walletId.Account(), amount, null, amount.Amount, spendingDate, countedSpent);

    /// <summary>Sum of the allocations as stored (all in one currency in these scenarios).</summary>
    public static decimal ReservedTotal(this Fund fund) => fund.Allocations.Sum(a => a.Amount);
}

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

    /// <summary>
    /// A payment of <paramref name="amount"/> from the wallet's account releasing its addressed position in the account currency
    /// (one line, no rate; #159 — the distribution of PaymentReleaseService in the simplest case). Replaces the operation's lines.
    /// Returns the released amount (0 — no position or a closed fund).
    /// </summary>
    public static decimal ReleaseForPayment(this Fund fund, WalletId walletId, OperationId operationId, decimal amount)
    {
        var position = fund.Allocations.FirstOrDefault(a => a.AccountId == walletId.Account());
        var released = Math.Min(amount, (position?.Amount ?? 0m) + fund.ReleasedBy(operationId, walletId));
        if (position is null || released <= 0m || !fund.IsActive)
        {
            return 0m;
        }

        fund.ReleaseForPayment(operationId, [SameCurrencyLine(position.Id, walletId.Account(), released)]);
        return released;
    }

    public static PaymentReleaseLine SameCurrencyLine(Guid allocationId, AccountId sourceAccountId, decimal amount) =>
        new(allocationId, sourceAccountId, amount, amount, null, ReleaseRateKind.Same, null);

    /// <summary>What the operation keeps released now from the positions on the wallet's account.</summary>
    public static decimal ReleasedBy(this Fund fund, OperationId operationId, WalletId walletId) =>
        fund.LinkedReleases.Where(r => r.OperationId == operationId && r.AccountId == walletId.Account()).Sum(r => r.Amount);

    /// <summary>A spending in the fund currency (converted amount = amount).</summary>
    public static FundSpending RecordSpending(
        this Fund fund, OperationId operationId, WalletId walletId, Money amount, DateOnly spendingDate, decimal countedSpent) =>
        fund.RecordSpending(operationId, walletId, walletId.Account(), amount, null, amount.Amount, spendingDate, countedSpent);

    /// <summary>Sum of the allocations as stored (all in one currency in these scenarios).</summary>
    public static decimal ReservedTotal(this Fund fund) => fund.Allocations.Sum(a => a.Amount);
}

using LupexWallet.BalanceHistory.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>Builders shared by the BalanceHistory unit tests (stage 2: snapshots per account).</summary>
internal static class BalanceHistoryTestData
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public static AccountBalanceInfo Account(
        WalletId walletId,
        CurrencyId currency,
        decimal initialBalance = 0m,
        DateOnly? accountingStartDate = null,
        decimal currentBalance = 0m,
        AccountId? id = null,
        bool isArchived = false) => new(
        id ?? AccountId.New(),
        walletId,
        currency,
        new Money(initialBalance, currency),
        new Money(currentBalance, currency),
        accountingStartDate ?? Today.AddYears(-1),
        isArchived,
        IsWalletArchived: false);

    public static BalanceSnapshot Snapshot(AccountBalanceInfo account, DateOnly date, decimal balance) =>
        BalanceSnapshot.Create(account.WalletId, account.Id, date, new Money(balance, account.CurrencyId));

    public static IReadOnlyList<DailyOperationsDelta> Deltas(params (DateOnly Date, decimal Delta)[] deltas) =>
        deltas.Select(d => new DailyOperationsDelta(d.Date, d.Delta)).ToList();
}

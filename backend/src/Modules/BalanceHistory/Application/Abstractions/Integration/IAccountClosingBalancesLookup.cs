using LupexWallet.SharedKernel;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Read-only port published by BalanceHistory for Reporting (ADR-0017 §5, §8; ADR-0001 §2, way c): balances at the end of
/// a day for many (account, date) pairs at once — the starting and closing cash of the months of the financial plan.
/// </summary>
public interface IAccountClosingBalancesLookup
{
    /// <summary>
    /// The balance at the end of each date for each account, in the account currency, by the algorithm of
    /// <see cref="AccountBalanceOnDateCalculator"/> (a date before the account's accounting start → 0; on the start date
    /// InitialBalance is included; otherwise the snapshot, or InitialBalance + the account's deltas up to the date).
    /// One record per known account and distinct date; unknown accounts are absent. A fixed number of queries.
    /// </summary>
    Task<IReadOnlyList<AccountClosingBalance>> GetClosingBalancesAsync(
        IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken);
}

/// <param name="Balance">At the end of <paramref name="Date"/>, in the account currency.</param>
public sealed record AccountClosingBalance(AccountId AccountId, DateOnly Date, decimal Balance);

using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>An account of the scope with its balance and the reserves of the active funds on it, in the account currency.</summary>
public sealed record PositionAccount(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Balance, decimal Reserved);

/// <summary>
/// The position of a scope in the calculation currency (ADR-0010 §4 B7, §7; ADR-0020 §2): cash, reserved, free = cash − reserved,
/// deficit = Σ of account deficits (a surplus on one account does not cover a reserve on another, ADR-0012 М3). An account
/// without a rate is in <see cref="Excluded"/> — left out of every sum, never valued at 0 or 1:1 (partial coverage).
/// </summary>
public sealed record PositionResult(decimal Cash, decimal Reserved, decimal Deficit, IReadOnlyList<PositionAccount> Excluded)
{
    public decimal Free => ReservationCoverage.Free(Cash, Reserved);
    public bool IsPartial => Excluded.Count > 0;
}

/// <summary>The cash/reserved/free position of Reporting over the accounts of one scope (calculator: Funds.Application.ReservationCoverage).</summary>
public static class PositionPolicy
{
    /// <summary>Free of an account in its currency (reserves never leave the account; free may be negative).</summary>
    public static decimal Free(PositionAccount account) => ReservationCoverage.ForAccount(account.Balance, account.Reserved).Free;

    /// <summary>Deficit of an account in its currency: max(0, reserved − max(0, balance)).</summary>
    public static decimal Deficit(PositionAccount account) => ReservationCoverage.ForAccount(account.Balance, account.Reserved).Deficit;

    /// <summary>
    /// Sums the accounts in the calculation currency. <paramref name="rateOf"/> gives the rate of an account currency to the
    /// calculation currency (1 for the calculation currency itself) or null when unknown.
    /// </summary>
    public static PositionResult Calculate(IEnumerable<PositionAccount> accounts, Func<CurrencyId, decimal?> rateOf)
    {
        var summary = default(CoverageSummary);
        var excluded = new List<PositionAccount>();
        foreach (var account in accounts)
        {
            if (rateOf(account.CurrencyId) is not { } rate)
            {
                excluded.Add(account);
                continue;
            }

            summary = summary.Add(account.Balance * rate, account.Reserved * rate, Deficit(account) * rate);
        }

        return new PositionResult(summary.Balance, summary.Reserved, summary.Deficit, excluded);
    }
}

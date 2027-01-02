using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The single pure calculator of free funds and the reserve coverage deficit (ADR-0010 §4, B7; §7; #174 R2).
/// Expenses are never blocked, so the balance may drop below the reserves; the deficit is the uncovered part of the reserves.
/// Used by Funds and Reporting directly; Operations gets its results through IAccountReservedAmountSource (#174 R3: the single
/// reserve coverage read port IFundReservationsLookup extends it, implemented once by FundReserveCoverageSource in
/// Funds.Infrastructure), because Funds.Application already references Operations.Application.
/// </summary>
public static partial class ReservationCoverage
{
    /// <summary>Free funds = balance − reserved; negative when the balance is below the reserves.</summary>
    public static decimal Free(decimal balance, decimal reserved) => balance - reserved;

    /// <summary>
    /// Wallet deficit = reserved − balance when positive, capped at the reserves: a negative balance
    /// cannot leave more than the whole reserve uncovered.
    /// </summary>
    public static decimal WalletDeficit(decimal balance, decimal reserved) =>
        Math.Clamp(reserved - balance, 0m, Math.Max(reserved, 0m));

    /// <summary>
    /// Deficit of one fund's allocation on the wallet: the wallet deficit, capped at the allocation.
    /// Each fund sharing the wallet shows the part of the shortage it may be affected by.
    /// </summary>
    public static decimal AllocationDeficit(decimal allocation, decimal walletDeficit) =>
        Math.Min(allocation, walletDeficit);

    /// <summary>Coverage of one account in its currency: balance, reserved, free and deficit.</summary>
    public static AccountCoverage ForAccount(decimal balance, decimal reserved) => new(balance, reserved);

    /// <summary>
    /// Free funds per account (in the account currency) for the given balances; an account without a reserve has free = balance.
    /// </summary>
    public static IReadOnlyDictionary<AccountId, decimal> FreeByAccount(
        IReadOnlyDictionary<AccountId, decimal> balances, IReadOnlyDictionary<AccountId, decimal> reservedByAccount) =>
        balances.ToDictionary(b => b.Key, b => Free(b.Value, reservedByAccount.GetValueOrDefault(b.Key)));
}

/// <summary>Coverage of one account in its currency (reserves never leave the account; free may be negative).</summary>
public readonly record struct AccountCoverage(decimal Balance, decimal Reserved)
{
    public decimal Free => ReservationCoverage.Free(Balance, Reserved);

    public decimal Deficit => ReservationCoverage.WalletDeficit(Balance, Reserved);
}

/// <summary>
/// Summary of several accounts already valued in one currency: Σ balance, Σ reserved, free = Σ balance − Σ reserved and
/// deficit = Σ of the account deficits (a surplus on one account does not cover a reserve on another, ADR-0012 М3).
/// Start from <c>default</c> and <see cref="Add"/> each account in order.
/// </summary>
public readonly record struct CoverageSummary(decimal Balance, decimal Reserved, decimal Deficit)
{
    public decimal Free => ReservationCoverage.Free(Balance, Reserved);

    /// <summary>The summary with one more account (its balance, reserved and own deficit, already converted).</summary>
    public CoverageSummary Add(decimal balance, decimal reserved, decimal deficit) =>
        new(Balance + balance, Reserved + reserved, Deficit + deficit);
}

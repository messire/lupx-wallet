using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The single reserve coverage read port published by Funds (ADR-0010 §7; ADR-0001 §2, way c: port owned by the data owner;
/// #174 R3; ADR-0032 §3, #158). Reporting reads reserves per account over active funds through it; it also extends the
/// consumer-owned Operations.Application.<see cref="IAccountReservedAmountSource"/> (way d), so that Operations — which cannot
/// reference Funds.Application — gets free funds per account from the same implementation
/// (Funds.Infrastructure.FundReserveCoverageSource).
/// </summary>
public interface IFundReservationsLookup : IAccountReservedAmountSource
{
    /// <summary>
    /// Accounts of the given wallets (the caller has already read them with their balances, IWalletTotalsSource) with a
    /// non-zero reserve after the coverage of ADR-0032 §3, in the account currency: the full value of the addressed positions
    /// plus the parts of the general positions the account covers; the uncovered rest of the general positions is on the
    /// primary account — so Σ reserved is the full value of all reserves, subtracted once.
    /// </summary>
    Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(
        IReadOnlyList<WalletAccountsTotalInfo> wallets, CancellationToken cancellationToken);
}

/// <param name="Reserved">In the account currency (CurrencyId).</param>
/// <param name="IsProven">False — a rate needed by the coverage is missing: Reserved leaves out what cannot be valued
/// (ADR-0032 §3; shown by the Funds views, taken into Reporting with #160).</param>
public sealed record AccountReservation(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Reserved, bool IsProven = true);

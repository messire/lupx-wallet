using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The single reserve coverage read port published by Funds (ADR-0010 §7; ADR-0001 §2, way c: port owned by the data owner;
/// #174 R3). Reporting reads reserves per account over active funds through it; it also extends the consumer-owned
/// Operations.Application.<see cref="IAccountReservedAmountSource"/> (way d), so that Operations — which cannot reference
/// Funds.Application — gets reserved/free per account from the same implementation (Funds.Infrastructure.FundReserveCoverageSource).
/// </summary>
public interface IFundReservationsLookup : IAccountReservedAmountSource
{
    /// <summary>
    /// Stage 2 (ADR-0012 М3, ADR-0013 §3): accounts with a non-zero reserve of active funds; amounts are in the
    /// account currency (allocations are stored in it).
    /// </summary>
    Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken);
}

public sealed record AccountReservation(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Reserved);

using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0010 §7, free funds and total amount;
/// ADR-0001 §2, way c: port owned by the data owner). Reserved amount per account over active funds.
/// </summary>
public interface IFundReservationsLookup
{
    /// <summary>
    /// Stage 2 (ADR-0012 М3, ADR-0013 §3): accounts with a non-zero reserve of active funds; amounts are in the
    /// account currency (allocations are stored in it).
    /// </summary>
    Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken);
}

public sealed record AccountReservation(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Reserved);

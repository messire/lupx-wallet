using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// The single implementation of the reserve coverage read port (#174 R3): Funds.Application.IFundReservationsLookup and,
/// through it, Operations.Application.IAccountReservedAmountSource (ADR-0012 М10, К2 = Б; ADR-0013 §3). Reserves of active
/// funds per account come from one repository query shape each (<see cref="IFundRepository"/>, no SQL of its own), free
/// funds are computed by the single calculator <see cref="ReservationCoverage"/>. Registered once; both interfaces resolve
/// to the same scoped instance (FundsModuleExtensions).
/// </summary>
public sealed class FundReserveCoverageSource(IFundRepository repository) : IFundReservationsLookup
{
    /// <summary>Accounts with a non-zero reserve of active funds, in the account currency (ADR-0012 М3) — for Reporting.</summary>
    public Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken) =>
        repository.GetReservedByAccountAsync(cancellationToken);

    /// <summary>Reserved amount per requested account (accounts without a reserve are omitted = 0) — for Operations.</summary>
    public Task<IReadOnlyDictionary<AccountId, decimal>> GetReservedAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken) =>
        repository.GetReservedOnAccountsAsync(accountIds, cancellationToken);

    /// <summary>Free funds per given account (balance − reserves) — the expense spill takes only free funds (Operations).</summary>
    public async Task<IReadOnlyDictionary<AccountId, decimal>> GetFreeAsync(
        IReadOnlyDictionary<AccountId, decimal> balances, CancellationToken cancellationToken)
    {
        var reserved = await repository.GetReservedOnAccountsAsync(balances.Keys.ToList(), cancellationToken);
        return ReservationCoverage.FreeByAccount(balances, reserved);
    }
}

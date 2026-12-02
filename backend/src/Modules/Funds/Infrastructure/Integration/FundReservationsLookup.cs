using LupexWallet.Funds.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned read port for Reporting (ADR-0010 §7; ADR-0013 §3).</summary>
public sealed class FundReservationsLookup(IFundRepository repository) : IFundReservationsLookup
{
    /// <summary>Accounts with a non-zero reserve of active funds, in the account currency (ADR-0012 М3).</summary>
    public Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken) =>
        repository.GetReservedByAccountAsync(cancellationToken);
}

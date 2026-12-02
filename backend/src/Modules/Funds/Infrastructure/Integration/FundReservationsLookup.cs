using LupexWallet.Funds.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned read port for Reporting (ADR-0010 §7).</summary>
public sealed class FundReservationsLookup(IFundRepository repository) : IFundReservationsLookup
{
    public Task<IReadOnlyList<WalletReservation>> GetReservedByWalletAsync(CancellationToken cancellationToken) =>
        repository.GetReservedByWalletAsync(cancellationToken);

    // W0 stub (ADR-0013 §3): implemented in W1 (BE-D, Funds).
    public Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-D): IFundReservationsLookup.GetReservedByAccountAsync.");
}

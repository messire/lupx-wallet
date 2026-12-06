using LupexWallet.Funds.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned read port for Reporting (ADR-0017 §7, §8): a fixed number of queries.</summary>
public sealed class FundReservesSource(IFundRepository repository, FundReserveViewBuilder builder) : IFundReservesSource
{
    public async Task<IReadOnlyList<FundReserveView>> ListActiveFundReservesAsync(CancellationToken cancellationToken) =>
        await builder.BuildAsync(await repository.ListActiveAsync(cancellationToken), cancellationToken);
}

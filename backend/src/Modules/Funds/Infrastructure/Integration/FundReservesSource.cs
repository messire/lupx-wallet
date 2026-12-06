using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned read port for Reporting (ADR-0017 §7, §8): a fixed number of queries.</summary>
public sealed class FundReservesSource(IFundRepository repository, FundReserveViewBuilder builder, FundsDbContext dbContext) : IFundReservesSource
{
    public async Task<IReadOnlyList<FundReserveView>> ListActiveFundReservesAsync(CancellationToken cancellationToken) =>
        await builder.BuildAsync(await repository.ListActiveAsync(cancellationToken), cancellationToken);

    public async Task<IReadOnlyList<FundSpendingLink>> ListSpendingLinksAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken)
    {
        // Always one query, also for an empty input: the number of queries of the plan does not depend on the data.
        var ids = operationIds.Distinct().ToList();
        return await dbContext.FundSpendings.AsNoTracking()
            .Where(s => ids.Contains(s.OperationId))
            .Select(s => new FundSpendingLink(s.OperationId, s.FundId))
            .ToListAsync(cancellationToken);
    }
}

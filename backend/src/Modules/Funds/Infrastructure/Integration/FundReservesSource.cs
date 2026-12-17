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
        var rows = await (
                from s in dbContext.FundSpendings.AsNoTracking()
                join f in dbContext.Funds.AsNoTracking() on s.FundId equals f.Id
                where ids.Contains(s.OperationId)
                select new { s.OperationId, s.FundId, IsDebt = f.Kind == Domain.FundKind.Debt && f.LinkedLoanId == null })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new FundSpendingLink(r.OperationId, r.FundId) { IsDebt = r.IsDebt }).ToList();
    }
}

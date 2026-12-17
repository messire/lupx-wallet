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
        // Critic C2: a return of a debt by the fund type when the spending was recorded, never by the current type.
        var rows = await dbContext.FundSpendings.AsNoTracking()
            .Where(s => ids.Contains(s.OperationId))
            .Select(s => new { s.OperationId, s.FundId, IsDebt = s.FundKind == Domain.FundKind.Debt })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new FundSpendingLink(r.OperationId, r.FundId) { IsDebt = r.IsDebt }).ToList();
    }

    public async Task<IReadOnlyDictionary<FundId, DateOnly?>> ListReserveJournalStartsAsync(
        IReadOnlyCollection<FundId> fundIds, CancellationToken cancellationToken)
    {
        var ids = fundIds.Distinct().ToList();
        var rows = await dbContext.Funds.AsNoTracking()
            .Where(f => ids.Contains(f.Id))
            .Select(f => new { f.Id, f.ReserveJournalFrom })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => r.ReserveJournalFrom);
    }
}

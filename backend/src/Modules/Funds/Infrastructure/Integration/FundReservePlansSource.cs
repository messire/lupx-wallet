using Microsoft.EntityFrameworkCore;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Implementation of <see cref="IFundReservePlansSource"/> (ADR-0017 §8, §14; ADR-0020 §4): the active funds with their
/// plans and execution records (one repository read), the wallets of all accounts (IWalletDirectory) and the schedule rule
/// through <see cref="FundScheduleBuilder"/> (its wallets/facts/rates reads only for automatic strategies).
/// </summary>
public sealed class FundReservePlansSource(
    IFundRepository repository, IWalletDirectory walletDirectory, FundScheduleBuilder scheduleBuilder, FundsDbContext dbContext)
    : IFundReservePlansSource
{
    public async Task<IReadOnlyList<FundContributionFact>> ListContributionFactsAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var rows = await dbContext.FundContributionExecutions.AsNoTracking()
            .Where(e => e.OriginalDate >= from && e.OriginalDate <= to && e.ExecutedAmount > 0m)
            .OrderBy(e => e.OriginalDate)
            .ToListAsync(cancellationToken);
        return rows.Select(e => new FundContributionFact(e.FundId, e.OriginalDate, e.AccountId, e.CurrencyId, e.ExecutedAmount)).ToList();
    }

    public async Task<IReadOnlyList<FundReserveOccurrence>> ListReserveOccurrencesAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var funds = await repository.ListActiveAsync(cancellationToken);
        if (funds.Count == 0 || funds.All(f => f.ReservePlans.Count == 0 && f.Strategy == FundStrategy.Manual && f.ContributionExecutions.Count == 0))
        {
            return [];
        }

        var schedules = await scheduleBuilder.BuildAsync(funds, from, to, cancellationToken);
        var wallets = await FundReservePlanViewBuilder.WalletsByAccountAsync(walletDirectory, cancellationToken);
        return funds
            .SelectMany(fund => schedules[fund.Id].Contributions.Select(c => new FundReserveOccurrence(
                c.Key.ScheduleId,
                fund.Id,
                fund.CurrencyId,
                c.AccountId,
                c.AccountId is { } accountId && wallets.TryGetValue(accountId, out var walletId) ? walletId : c.WalletId,
                c.CurrencyId,
                c.ProjectionDate,
                c.OutstandingAmount,
                CreatedAt(fund, c))
            {
                Revision = c.Key.Revision,
                OriginalDate = c.Key.OriginalDate,
                IsStrategy = c.Kind == FundContributionScheduleKind.Strategy,
                Strategy = fund.Strategy.ToString(),
                Priority = fund.Priority,
                IsSurplus = c.IsSurplus,
                NeedsReconciliation = c.Status == FundContributionStatus.NeedsReconciliation,
                ExecutedAmount = c.ExecutedAmount,
                Status = c.Status.ToString(),
            }))
            .OrderBy(o => o.Date)
            .ThenByDescending(o => o.Priority)
            .ThenBy(o => o.FundId.Value)
            .ThenBy(o => o.PlanCreatedAt)
            .ThenBy(o => o.ReservePlanId)
            .ToList();
    }

    private static DateTimeOffset CreatedAt(Fund fund, FundScheduledContribution contribution) =>
        fund.ReservePlans.FirstOrDefault(p => p.Id.Value == contribution.Key.ScheduleId)?.CreatedAt ?? fund.CreatedAt;
}

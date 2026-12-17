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
    public async Task<IReadOnlyList<FundContributionRecord>> ListContributionRecordsAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var rows = await dbContext.FundContributionExecutions.AsNoTracking()
            .Where(e => e.OriginalDate >= from && e.OriginalDate <= to)
            .OrderBy(e => e.OriginalDate).ThenBy(e => e.CreatedAt)
            .ToListAsync(cancellationToken);
        return rows.Select(e => new FundContributionRecord(
                e.FundId, e.ScheduleId, e.Revision, e.OriginalDate, e.AccountId, e.CurrencyId, e.PlannedAmount, e.ExecutedAmount,
                e.RemainderCancelled))
            .ToList();
    }

    public async Task<IReadOnlyList<FundContributionLine>> ListContributionLinesAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var reasons = new[] { "Reserve:Manual", "Reserve:Contribution", "Release:Manual", "Release:ContributionUndone" };
        var rows = await (
                from e in dbContext.FundReserveEntries.AsNoTracking()
                join f in dbContext.Funds.AsNoTracking() on e.FundId equals f.Id into joined
                from f in joined.DefaultIfEmpty()
                where e.BusinessDate >= @from && e.BusinessDate <= to && reasons.Contains(e.Reason)
                orderby e.BusinessDate, e.RecordedAt
                select new { Entry = e, IsDebt = f != null && f.Kind == Domain.FundKind.Debt && f.LinkedLoanId == null })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new FundContributionLine(r.Entry.FundId, r.Entry.AccountId, r.Entry.CurrencyId, r.Entry.BusinessDate, r.Entry.Amount)
        {
            IsDebt = r.IsDebt,
        }).ToList();
    }

    public async Task<IReadOnlyList<FundScheduleView>> ListSchedulesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var funds = await repository.ListActiveAsync(cancellationToken);
        return funds.Select(fund =>
            {
                var dates = new List<FundScheduleDate>();
                if (fund.Strategy == FundStrategy.Manual)
                {
                    foreach (var plan in fund.ReservePlans)
                    {
                        var start = plan.EffectiveFrom > from ? plan.EffectiveFrom : from;
                        dates.AddRange(plan.OccurrencesBetween(start, to).Select(d => new FundScheduleDate(plan.Id.Value, plan.Revision, d)));
                    }
                }
                else
                {
                    var end = fund.Strategy == FundStrategy.Deadline && fund.TargetDate is { } deadline && deadline < to ? deadline : to;
                    dates.AddRange(FundContributionSchedule.StrategyDates(fund, from, end)
                        .Select(d => new FundScheduleDate(fund.Id.Value, fund.ScheduleRevision, d)));
                }

                var hasAmount = fund.Strategy switch
                {
                    FundStrategy.Manual => fund.ReservePlans.Count > 0,
                    FundStrategy.Surplus => false,
                    _ => true,
                };
                return new FundScheduleView(fund.Id, fund.Strategy.ToString(), hasAmount, dates.OrderBy(d => d.Date).ToList());
            })
            .ToList();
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

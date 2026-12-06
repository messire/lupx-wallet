using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Implementation of <see cref="IFundReservePlansSource"/> (ADR-0017 §8, §14): two queries — the plans of the active funds
/// with the fund currency, the wallets of all accounts (IWalletDirectory); occurrences by the pure rule of Funds.Domain.
/// </summary>
public sealed class FundReservePlansSource(FundsDbContext dbContext, IWalletDirectory walletDirectory) : IFundReservePlansSource
{
    public async Task<IReadOnlyList<FundReserveOccurrence>> ListReserveOccurrencesAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var plans = await (
                from plan in dbContext.FundReservePlans.AsNoTracking()
                join fund in dbContext.Funds on plan.FundId equals fund.Id
                where fund.Status == FundStatus.Active
                    && plan.StartDate <= to
                    && (plan.EndDate == null || plan.EndDate >= @from)
                select new { Plan = plan, FundCurrencyId = fund.CurrencyId })
            .ToListAsync(cancellationToken);
        if (plans.Count == 0)
        {
            return [];
        }

        var wallets = await FundReservePlanViewBuilder.WalletsByAccountAsync(walletDirectory, cancellationToken);
        return plans
            .SelectMany(x => x.Plan.OccurrencesBetween(from, to).Select(date => new FundReserveOccurrence(
                x.Plan.Id.Value,
                x.Plan.FundId,
                x.FundCurrencyId,
                x.Plan.AccountId,
                wallets.TryGetValue(x.Plan.AccountId, out var walletId) ? walletId : null,
                x.Plan.CurrencyId,
                date,
                x.Plan.Amount,
                x.Plan.CreatedAt)))
            .OrderBy(o => o.Date)
            .ThenBy(o => o.PlanCreatedAt)
            .ThenBy(o => o.ReservePlanId)
            .ToList();
    }
}

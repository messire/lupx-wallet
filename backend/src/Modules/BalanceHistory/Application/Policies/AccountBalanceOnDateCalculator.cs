using LupexWallet.Operations.Application;
using LupexWallet.Wallets.Application;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Account balance on a date, in the account currency — the read-side algorithm shared by
/// GET /wallets/{id}/balance, the display-currency chart and IWalletBalanceOnDateLookup (ADR-0003, ADR-0013 §8):
/// a date before the account's accounting start date → 0 (Q13, К4); otherwise the materialized snapshot,
/// or — when it is missing — InitialBalance + the account's daily deltas up to the date (operations on the
/// account plus spill parts taken from it, IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync). Never
/// writes: materialization belongs to BalanceRecalculationService and the scheduled pass.
/// </summary>
public sealed class AccountBalanceOnDateCalculator(
    IBalanceSnapshotRepository repository,
    IWalletOperationsLookup operationsLookup)
{
    public async Task<decimal> GetAsync(AccountBalanceInfo account, DateOnly date, CancellationToken cancellationToken)
    {
        if (date < account.AccountingStartDate)
        {
            return 0m;
        }

        var snapshot = await repository.GetAsync(account.Id, date, cancellationToken);
        if (snapshot is not null)
        {
            return snapshot.Balance.Amount;
        }

        var deltas = await operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, date, cancellationToken);
        return account.InitialBalance.Amount + deltas.Sum(d => d.DeltaAmount);
    }

    /// <summary>
    /// Balances for every date of [from, to] (from ≤ to): one snapshot query for the range and, only when
    /// some date after the accounting start has no snapshot, one deltas query for the whole range.
    /// </summary>
    public async Task<IReadOnlyDictionary<DateOnly, decimal>> GetRangeAsync(
        AccountBalanceInfo account, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var result = new Dictionary<DateOnly, decimal>();
        for (var date = from; date <= to && date < account.AccountingStartDate; date = date.AddDays(1))
        {
            result[date] = 0m;
        }

        var start = from < account.AccountingStartDate ? account.AccountingStartDate : from;
        if (start > to)
        {
            return result;
        }

        var snapshots = (await repository.GetRangeAsync(account.Id, start, to, cancellationToken))
            .ToDictionary(s => s.SnapshotDate, s => s.Balance.Amount);

        var rangeLength = to.DayNumber - start.DayNumber + 1;
        if (snapshots.Count < rangeLength)
        {
            var deltas = await operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, to, cancellationToken);
            var running = account.InitialBalance.Amount + deltas.Where(d => d.OperationDate < start).Sum(d => d.DeltaAmount);
            var deltasByDate = deltas.Where(d => d.OperationDate >= start)
                .GroupBy(d => d.OperationDate)
                .ToDictionary(g => g.Key, g => g.Sum(d => d.DeltaAmount));

            for (var date = start; date <= to; date = date.AddDays(1))
            {
                if (deltasByDate.TryGetValue(date, out var dayDelta))
                {
                    running += dayDelta;
                }

                result[date] = snapshots.TryGetValue(date, out var stored) ? stored : running;
            }
        }
        else
        {
            foreach (var (date, amount) in snapshots)
            {
                result[date] = amount;
            }
        }

        return result;
    }
}

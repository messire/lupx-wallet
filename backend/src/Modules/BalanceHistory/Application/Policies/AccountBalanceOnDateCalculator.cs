using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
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

    /// <summary>
    /// Balances at the end of every requested date for every given account (ADR-0017 §8) — the same rule as
    /// <see cref="GetAsync"/> for each (account, date) pair, with a fixed number of queries: one for the snapshots of all
    /// pairs and, only when some pair on or after its account's start has no snapshot, one for the deltas of those
    /// accounts up to the latest such date.
    /// </summary>
    public async Task<IReadOnlyDictionary<(AccountId AccountId, DateOnly Date), decimal>> GetManyAsync(
        IReadOnlyCollection<AccountBalanceInfo> accounts, IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(AccountId AccountId, DateOnly Date), decimal>();
        var days = dates.Distinct().OrderBy(d => d).ToList();
        var byId = accounts.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        if (byId.Count == 0 || days.Count == 0)
        {
            return result;
        }

        // Snapshots are read only for the pairs on or after the account's start (before it the balance is 0 anyway).
        var tracked = byId.Values.Where(a => days[^1] >= a.AccountingStartDate).ToList();
        var snapshots = new Dictionary<(AccountId AccountId, DateOnly Date), decimal>();
        if (tracked.Count > 0)
        {
            var earliestStart = tracked.Min(a => a.AccountingStartDate);
            var stored = await repository.GetForAccountsOnDatesAsync(
                tracked.Select(a => a.Id).ToList(), days.Where(d => d >= earliestStart).ToList(), cancellationToken);
            foreach (var snapshot in stored)
            {
                snapshots[(snapshot.AccountId, snapshot.SnapshotDate)] = snapshot.Balance.Amount;
            }
        }

        var missing = new List<(AccountBalanceInfo Account, DateOnly Date)>();
        foreach (var account in byId.Values)
        {
            foreach (var date in days)
            {
                if (date < account.AccountingStartDate)
                {
                    result[(account.Id, date)] = 0m;
                }
                else if (snapshots.TryGetValue((account.Id, date), out var stored))
                {
                    result[(account.Id, date)] = stored;
                }
                else
                {
                    missing.Add((account, date));
                }
            }
        }

        if (missing.Count == 0)
        {
            return result;
        }

        var deltas = await operationsLookup.GetDailyDeltasOfAccountsUpToAsync(
            missing.Select(m => m.Account.Id).Distinct().ToList(), missing.Max(m => m.Date), cancellationToken);
        foreach (var (account, date) in missing)
        {
            var accountDeltas = deltas.GetValueOrDefault(account.Id) ?? [];
            result[(account.Id, date)] = account.InitialBalance.Amount
                + accountDeltas.Where(d => d.OperationDate <= date).Sum(d => d.DeltaAmount);
        }

        return result;
    }
}

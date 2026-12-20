using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// #139: the part of each legacy execution record (R3) executed before the reserve journal of its fund started (ADR-0027 §4) — the
/// historical fact of the occurrence date. A record whose occurrence date is on or after the journal start was executed later still
/// (an execution never precedes its date), so the journal already has all of it; a fund without a journal start (created after the
/// journal) — the same. For the older records of one fund and account the journal has exactly the legacy execution lines written
/// after the start; what they changed on the older records = those lines − what the newer records reserved (their executed minus
/// reconciled part: a reconciliation never reserves). That change is taken from the records last updated on or after the start, the
/// latest first, so the total of the history plus the journal is the executed total — never counted twice, never lost. Pure.
/// </summary>
public static class FundContributionHistory
{
    /// <summary>A legacy record as stored: key data and amounts (account currency).</summary>
    public sealed record Record(
        Guid Id, FundId FundId, AccountId AccountId, DateOnly OriginalDate, decimal ExecutedAmount, decimal ReconciledAmount, DateOnly UpdatedOn);

    /// <summary>
    /// The pre-journal part of every record (by its id). <paramref name="journalStarts"/> — the first complete business date of the
    /// journal of each fund (null or absent — complete from the start); <paramref name="journalExecutionLines"/> — the sum of the legacy
    /// execution lines of the journal (reserve by an execution, minus its undo) per fund and account, all dates.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> PreJournalParts(
        IReadOnlyList<Record> records,
        IReadOnlyDictionary<FundId, DateOnly?> journalStarts,
        IReadOnlyDictionary<(FundId, AccountId), decimal> journalExecutionLines)
    {
        var result = records.ToDictionary(r => r.Id, _ => 0m);
        foreach (var group in records.GroupBy(r => (r.FundId, r.AccountId)))
        {
            if (!journalStarts.TryGetValue(group.Key.FundId, out var start) || start is not { } journalFrom)
            {
                continue;
            }

            var older = group.Where(r => r.OriginalDate < journalFrom).ToList();
            if (older.Count == 0)
            {
                continue;
            }

            var newerReserved = group.Where(r => r.OriginalDate >= journalFrom).Sum(r => r.ExecutedAmount - r.ReconciledAmount);
            var changedAfterStart = journalExecutionLines.GetValueOrDefault(group.Key) - newerReserved;
            foreach (var record in older)
            {
                result[record.Id] = record.ExecutedAmount;
            }

            // The change after the start belongs to the records touched after it (latest first); a decrease (an undo after the start)
            // gives back to the latest one what it had before.
            foreach (var record in older.Where(r => r.UpdatedOn >= journalFrom).OrderByDescending(r => r.UpdatedOn).ThenByDescending(r => r.OriginalDate))
            {
                if (changedAfterStart == 0m)
                {
                    break;
                }

                var taken = changedAfterStart > 0m ? Math.Min(changedAfterStart, result[record.Id]) : changedAfterStart;
                result[record.Id] -= taken;
                changedAfterStart -= taken;
            }
        }

        return result;
    }
}

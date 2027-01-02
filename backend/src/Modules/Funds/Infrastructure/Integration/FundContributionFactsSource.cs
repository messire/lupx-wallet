using Microsoft.EntityFrameworkCore;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Implementation of <see cref="IFundContributionFactsSource"/> (#139): the reserve journal (ADR-0027 §4) and the legacy execution
/// records (R3, read-only history) of funds.fund_contribution_executions with their pre-journal part (<see cref="FundContributionHistory"/>).
/// </summary>
public sealed class FundContributionFactsSource(FundsDbContext dbContext) : IFundContributionFactsSource
{
    public async Task<IReadOnlyList<FundReserveMovement>> ListReserveMovementsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var reasons = FundReserveEntry.ContributionReasons;
        // Critic C2: a line is a debt contribution by the type of the fund at the time of the line (a Debt never has a loan link,
        // CHECK ck_funds_kind_debt_no_loan) — never by the current type, so a later type change does not rewrite closed months.
        // #160 (ADR-0032 §2): the lines of addressed and whole-wallet positions (the consumer scopes a whole-wallet line by its wallet).
        // The releases by a linked payment and their undo are repayments, not contributions — not in ContributionReasons.
        var rows = await dbContext.FundReserveEntries.AsNoTracking()
            .Where(e => e.BusinessDate >= @from && e.BusinessDate <= to && reasons.Contains(e.Reason))
            .OrderBy(e => e.BusinessDate).ThenBy(e => e.RecordedAt)
            .ToListAsync(cancellationToken);
        return rows.Select(e => new FundReserveMovement(e.FundId, e.AccountId, e.CurrencyId, e.BusinessDate, e.Amount)
        {
            WalletId = e.WalletId,
            IsDebt = e.FundKind == FundKind.Debt,
            IsWithdrawal = e.Reason == FundReserveEntry.ManualRelease,
        }).ToList();
    }

    public async Task<IReadOnlyList<FundContributionRecord>> ListContributionRecordsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var rows = await dbContext.FundContributionExecutions.AsNoTracking()
            .Where(e => e.OriginalDate >= from && e.OriginalDate <= to)
            .OrderBy(e => e.OriginalDate).ThenBy(e => e.CreatedAt)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        // The pre-journal part needs every record of the same funds and accounts (also outside the range) and the legacy execution
        // lines of their journal: one more read of each, only with records in the range.
        var fundIds = rows.Select(r => r.FundId).Distinct().ToList();
        var starts = await dbContext.Funds.AsNoTracking()
            .Where(f => fundIds.Contains(f.Id))
            .Select(f => new { f.Id, f.ReserveJournalFrom })
            .ToDictionaryAsync(f => f.Id, f => f.ReserveJournalFrom, cancellationToken);
        var all = await dbContext.FundContributionExecutions.AsNoTracking()
            .Where(e => fundIds.Contains(e.FundId))
            .ToListAsync(cancellationToken);
        var legacyReasons = FundReserveEntry.LegacyExecutionReasons;
        var lineRows = await dbContext.FundReserveEntries.AsNoTracking()
            .Where(e => fundIds.Contains(e.FundId) && legacyReasons.Contains(e.Reason) && e.AccountId != null)
            .Select(e => new { e.FundId, e.AccountId, e.Amount, e.RecordedAt })
            .ToListAsync(cancellationToken);
        // Legacy execution lines are always addressed (written before #157).
        var addressedLines = lineRows.Select(e => new { e.FundId, AccountId = e.AccountId!.Value, e.Amount, e.RecordedAt }).ToList();
        var lines = addressedLines.GroupBy(e => (e.FundId, e.AccountId)).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var lineDates = addressedLines.GroupBy(e => (e.FundId, e.AccountId)).ToDictionary(
            g => g.Key, g => (IReadOnlySet<DateOnly>)g.Select(e => DateOnly.FromDateTime(e.RecordedAt.UtcDateTime)).ToHashSet());
        var parts = FundContributionHistory.PreJournalParts(
            all.Select(e => new FundContributionHistory.Record(
                e.Id.Value, e.FundId, e.AccountId, e.OriginalDate, e.ExecutedAmount, e.ReconciledAmount,
                DateOnly.FromDateTime(e.UpdatedAt.UtcDateTime))).ToList(),
            starts,
            lines,
            lineDates);

        return rows.Select(e => new FundContributionRecord(
                e.FundId, e.ScheduleId, e.Revision, e.OriginalDate, e.AccountId, e.CurrencyId, e.PlannedAmount, e.ExecutedAmount,
                e.RemainderCancelled)
            {
                PreJournalAmount = parts.GetValueOrDefault(e.Id.Value),
            })
            .ToList();
    }
}

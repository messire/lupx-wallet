using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>
/// Implementation of the Debts-owned read port <see cref="ILoanScheduleSource"/> (ADR-0017 §6, §8): every loan, cancelled
/// ones included, read in one query with its schedule and payments; facts of all payments and creditor names — one batch
/// each (no N+1).
/// </summary>
public sealed class LoanScheduleSource(DebtsDbContext dbContext, PaymentFactsReader factsReader) : ILoanScheduleSource
{
    public async Task<IReadOnlyList<LoanScheduleView>> ListLoanSchedulesAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        var loans = await dbContext.Loans.AsNoTracking().AsSplitQuery().ToListAsync(cancellationToken);
        if (loans.Count == 0)
        {
            return [];
        }

        var facts = await factsReader.ReadAsync(loans.SelectMany(l => l.Payments.Select(p => p.OperationId)), cancellationToken);
        var creditorIds = loans.Select(l => l.CreditorId).Distinct().ToList();
        var creditorNames = await dbContext.Creditors.AsNoTracking()
            .Where(c => creditorIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return loans
            .OrderBy(l => l.Name, StringComparer.Ordinal).ThenBy(l => l.Id.Value)
            .Select(l => LoanScheduleViewBuilder.Build(l, creditorNames.GetValueOrDefault(l.CreditorId, string.Empty), facts, asOf))
            .ToList();
    }
}

using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>
/// Implementation of the Debts-owned read port <see cref="ILoanScheduleSource"/> (ADR-0017 §6, §8): every loan, cancelled
/// ones included, read in one query with its schedule and payments (the creditor name is stored in the loan, issue #140);
/// facts of all payments — one batch (no N+1).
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

        return loans
            .OrderBy(l => l.Name, StringComparer.Ordinal).ThenBy(l => l.Id.Value)
            .Select(l => LoanScheduleViewBuilder.Build(l, facts, asOf))
            .ToList();
    }
}

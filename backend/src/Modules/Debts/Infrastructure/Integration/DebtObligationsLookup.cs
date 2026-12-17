using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>Implementation of the Debts-owned read port <see cref="IDebtObligationsLookup"/> (ADR-0010 §4, §7).</summary>
public sealed class DebtObligationsLookup(DebtsDbContext dbContext, PaymentFactsReader factsReader) : IDebtObligationsLookup
{
    public async Task<ObligationReference?> FindLoanAsync(Guid loanId, CancellationToken cancellationToken)
    {
        var id = new LoanId(loanId);
        var row = await dbContext.Loans.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.CurrencyId, x.CancelledAt })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : new ObligationReference(loanId, row.CurrencyId, row.CancelledAt != null);
    }

    public async Task<LinkedObligationPayment?> FindPaymentByOperationAsync(OperationId operationId, CancellationToken cancellationToken)
    {
        var loan = await dbContext.Loans.AsNoTracking().AsSplitQuery()
            .Where(l => l.Payments.Any(p => p.OperationId == operationId))
            .FirstOrDefaultAsync(cancellationToken);
        if (loan is not null)
        {
            var otherIds = loan.Payments.Where(p => p.OperationId != operationId).Select(p => p.OperationId).ToList();
            var facts = await factsReader.ReadAsync([.. otherIds, operationId], cancellationToken);
            var worth = facts.Find(operationId) is { } fact && fact.CurrencyId == loan.CurrencyId ? fact.Amount : (decimal?)null;
            return new LinkedObligationPayment(
                loan.Id.Value, worth, loan.IsCancelled,
                loan.RemainingAmount(facts.CountedTotal(otherIds, loan.CurrencyId)).Amount);
        }

        return null;
    }

    public async Task<IReadOnlyList<OpenObligation>> ListOpenObligationsAsync(CancellationToken cancellationToken)
    {
        var (loans, facts) = await LoadOpenAsync(cancellationToken);
        var creditorNames = await CreditorNamesAsync(loans.Select(l => l.CreditorId), cancellationToken);

        var result = new List<OpenObligation>();

        foreach (var loan in loans)
        {
            var remaining = loan.RemainingAmount(facts.CountedTotal(loan.Payments.Select(p => p.OperationId), loan.CurrencyId)).Amount;
            if (remaining > 0m)
            {
                result.Add(new OpenObligation(
                    loan.Id.Value, loan.Name, loan.CreditorId.Value,
                    creditorNames.GetValueOrDefault(loan.CreditorId, string.Empty), loan.CurrencyId, remaining));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<UnpaidLoanScheduleItem>> ListUnpaidScheduleItemsAsync(DateOnly to, CancellationToken cancellationToken)
    {
        var (loans, facts) = await LoadOpenAsync(cancellationToken);
        var creditorNames = await CreditorNamesAsync(loans.Select(l => l.CreditorId), cancellationToken);
        var today = await factsReader.TodayAsync(cancellationToken);

        var result = new List<UnpaidLoanScheduleItem>();
        foreach (var loan in loans)
        {
            var paid = facts.CountedTotal(loan.Payments.Select(p => p.OperationId), loan.CurrencyId);
            if (loan.Status(paid) != ObligationStatus.Active)
            {
                continue;
            }

            // A legacy schedule may add up to more than the amount to repay (open question 2, variant A): the remaining
            // amount is spread over the unpaid items in schedule order and the rest is not owed (review v0.4.0, R5).
            // ADR-0026: for a loan that is not legacy the amount to repay is Σ schedule, so this limit changes nothing.
            var unallocated = loan.RemainingAmount(paid).Amount;
            foreach (var item in loan.EvaluateSchedule(paid, today))
            {
                if (item.Status == LoanScheduleItemStatus.Paid)
                {
                    continue;
                }

                var outstanding = Math.Min(item.OutstandingAmount, unallocated);
                unallocated -= outstanding;
                if (outstanding <= 0m || item.DueDate > to)
                {
                    continue;
                }

                result.Add(new UnpaidLoanScheduleItem(
                    loan.Id.Value, loan.Name, loan.CreditorId.Value, creditorNames.GetValueOrDefault(loan.CreditorId, string.Empty),
                    loan.CurrencyId, item.DueDate, item.Amount, item.PaidAmount, outstanding,
                    item.Status.ToString(), item.Status == LoanScheduleItemStatus.Overdue, item.Position));
            }
        }

        return result.OrderBy(x => x.DueDate).ThenBy(x => x.LoanName).ToList();
    }

    private async Task<(List<Loan> Loans, PaymentFacts Facts)> LoadOpenAsync(CancellationToken cancellationToken)
    {
        var loans = await dbContext.Loans.AsNoTracking().AsSplitQuery().Where(x => x.CancelledAt == null).ToListAsync(cancellationToken);

        var facts = await factsReader.ReadAsync(loans.SelectMany(l => l.Payments.Select(p => p.OperationId)), cancellationToken);
        return (loans, facts);
    }

    private async Task<Dictionary<CreditorId, string>> CreditorNamesAsync(IEnumerable<CreditorId> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return [];
        }

        return await dbContext.Creditors.AsNoTracking()
            .Where(c => distinct.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
    }
}

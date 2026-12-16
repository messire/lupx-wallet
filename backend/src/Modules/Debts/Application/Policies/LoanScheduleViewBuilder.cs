using LupexWallet.Debts.Domain;

namespace LupexWallet.Debts.Application;

/// <summary>Builds the <see cref="ILoanScheduleSource"/> view of a loan from its operation facts (ADR-0017 §6, §8).</summary>
public static class LoanScheduleViewBuilder
{
    public static LoanScheduleView Build(Loan loan, string creditorName, PaymentFacts facts, DateOnly asOf)
    {
        var operationIds = loan.Payments.Select(p => p.OperationId).ToList();
        var countedPaid = facts.CountedTotal(operationIds, loan.CurrencyId);
        var projection = LoanScheduleCalculator.Project(
            loan.OrderedSchedule(), loan.AmountToRepay.Amount, countedPaid, loan.IsCancelled, asOf);

        var payments = operationIds
            .Select(id => new LoanSchedulePaymentView(
                id,
                facts.Find(id) is { } fact && fact.CurrencyId == loan.CurrencyId ? fact.Amount : null,
                facts.IsCounted(id, loan.CurrencyId)))
            .ToList();

        var items = projection.Items
            .Select(x => new LoanScheduleItemView(
                x.Position, x.DueDate, x.Amount, x.PayableAmount, x.OverLimitAmount, x.PaidAmount, x.RemainingAmount,
                x.CancelledAmount, x.Status.ToString(), x.OriginalStatus.ToString(), x.IsOverdue)
            {
                ExecutedAmount = x.ExecutedAmount,
                IsExecuted = x.IsExecuted,
            })
            .ToList();

        return new LoanScheduleView(
            loan.Id.Value, loan.Name, loan.CreditorId.Value, creditorName, loan.CurrencyId, loan.AmountToRepay.Amount,
            loan.Status(countedPaid).ToString(), countedPaid, payments, items,
            projection.UnscheduledAmount, projection.UnscheduledPaid, projection.UnscheduledRemaining,
            projection.UnscheduledCancelled, projection.OverpaidAmount)
        {
            DefaultWalletId = loan.DefaultWalletId,
            ExpenseOperationTypeId = loan.ExpenseOperationTypeId,
        };
    }
}

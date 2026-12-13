using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

public sealed record CreditorDto(Guid Id, string Name, bool IsActive)
{
    public static CreditorDto FromDomain(Creditor creditor) => new(creditor.Id.Value, creditor.Name, creditor.IsActive);
}

public sealed record CreditorPageDto(IReadOnlyList<CreditorDto> Data, string? NextCursor, bool HasMore);

/// <summary>
/// A linked loan payment, keyed by its operation (issue #46: no id of its own). Wallet, amount and date are taken from
/// the transaction as it is now (it may have been edited; the payment stores no copies — Р5).
/// </summary>
public sealed record PaymentDto(
    Guid OperationId, Guid WalletId, decimal Amount, DateOnly PaymentDate,
    bool IsCounted, bool IsOperationDeleted, DateTimeOffset CreatedAt);

public sealed record LoanScheduleItemDto(DateOnly DueDate, decimal Amount, decimal PaidAmount, decimal OutstandingAmount, string Status);

public sealed record LoanDto(
    Guid Id,
    Guid CreditorId,
    string Name,
    Guid CurrencyId,
    decimal AmountToRepay,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal ScheduledAmount,
    DateOnly StartDate,
    string Status,
    LoanScheduleItemDto? NextPayment,
    IReadOnlyList<LoanScheduleItemDto> Schedule,
    IReadOnlyList<PaymentDto> Payments,
    DateTimeOffset? CancelledAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>R1b (ADR-0020 §2): wallet of the future payments; null — unknown.</summary>
    public Guid? DefaultWalletId { get; init; }

    /// <summary>R1b (ADR-0020 §2): expense type of the payments for budgets; null — not mapped.</summary>
    public Guid? ExpenseOperationTypeId { get; init; }
}

public sealed record LoanPageDto(IReadOnlyList<LoanDto> Data, string? NextCursor, bool HasMore);

/// <summary>Builds DTOs from aggregates and the current operation facts.</summary>
public static class DebtsDtoMapper
{
    public static LoanDto ToDto(Loan loan, PaymentFacts facts, DateOnly today)
    {
        var paid = facts.CountedTotal(loan.Payments.Select(x => x.OperationId), loan.CurrencyId);
        var states = loan.EvaluateSchedule(paid, today);
        var next = LoanScheduleCalculator.NextPayment(states);
        return new LoanDto(
            loan.Id.Value, loan.CreditorId.Value, loan.Name, loan.CurrencyId.Value,
            loan.AmountToRepay.Amount, paid, loan.RemainingAmount(paid).Amount, states.Sum(x => x.Amount),
            loan.StartDate, loan.Status(paid).ToString(),
            loan.IsCancelled || next is null ? null : ToItem(next),
            states.Select(ToItem).ToList(),
            loan.Payments
                .Select(x => ToPayment(x, loan.CurrencyId, facts))
                .OfType<PaymentDto>()
                .OrderBy(x => x.PaymentDate).ThenBy(x => x.CreatedAt)
                .ToList(),
            loan.CancelledAt, loan.CreatedAt, loan.UpdatedAt)
        {
            DefaultWalletId = loan.DefaultWalletId?.Value,
            ExpenseOperationTypeId = loan.ExpenseOperationTypeId?.Value,
        };
    }

    private static LoanScheduleItemDto ToItem(LoanScheduleItemState state) =>
        new(state.DueDate, state.Amount, state.PaidAmount, state.OutstandingAmount, state.Status.ToString());

    /// <summary>
    /// Null when the facts have no such transaction — unreachable for consistent data (transactions are never physically
    /// deleted, ADR-0002 §3; migration check V7): such a payment is not shown and does not count.
    /// </summary>
    private static PaymentDto? ToPayment(LoanPayment payment, CurrencyId currencyId, PaymentFacts facts)
    {
        if (facts.Find(payment.OperationId) is not { } fact)
        {
            return null;
        }

        return new PaymentDto(
            payment.OperationId.Value, fact.PrimaryPosting.WalletId.Value, fact.Amount, fact.OperationDate,
            facts.IsCounted(payment.OperationId, currencyId), fact.IsDeleted, payment.CreatedAt);
    }
}

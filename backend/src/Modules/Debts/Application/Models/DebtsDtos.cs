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

/// <param name="Position">The item key with the loan (ADR-0026 §4): stable across amount changes and reloads.</param>
/// <param name="ChangeAmountUnavailableReason">Null — «change the payment amount» is available for the item (ADR-0026 §3).</param>
public sealed record LoanScheduleItemDto(
    int Position, DateOnly DueDate, decimal Amount, decimal PaidAmount, decimal OutstandingAmount, string Status,
    string? ChangeAmountUnavailableReason = null)
{
    public bool CanChangeAmount => ChangeAmountUnavailableReason is null;

    /// <summary>ADR-0026 §10: executed item — status Paid, settled at creation without payments (PaidAmount 0, nothing outstanding).</summary>
    public bool IsExecuted { get; init; }
}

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

    /// <summary>ADR-0026 §6: version of the schedule, total, status and payment facts; required by schedule writes.</summary>
    public string ScheduleRevision { get; init; } = string.Empty;

    /// <summary>ADR-0026 §7: EmptySchedule | Mismatch for a legacy record, null otherwise.</summary>
    public string? LegacyKind { get; init; }

    public bool IsLegacy => LegacyKind is not null;

    /// <summary>ADR-0026 §10: Σ executed items; remaining = max(0, amount to repay − paid − executed).</summary>
    public decimal ExecutedAmount { get; init; }
}

public sealed record LoanScheduleTotalsDto(decimal AmountToRepay, decimal ScheduledAmount, decimal PaidAmount, decimal RemainingAmount)
{
    /// <summary>ADR-0026 §10: Σ executed items.</summary>
    public decimal ExecutedAmount { get; init; }
}

public sealed record LoanScheduleChangeRowDto(
    int Position, DateOnly? OldDueDate, decimal? OldAmount, DateOnly? NewDueDate, decimal? NewAmount,
    decimal PaidAmount, string? Status, bool Affected)
{
    /// <summary>ADR-0026 §10: executed item (kept as is).</summary>
    public bool IsExecuted { get; init; }
}

/// <summary>Server preview of a schedule write (ADR-0026 §3): the same planning functions as the write itself.</summary>
public sealed record LoanScheduleChangePreviewDto(
    Guid LoanId,
    Guid CurrencyId,
    string Kind,
    string ScheduleRevision,
    string? LegacyKind,
    int AffectedCount,
    int ExcludedPaidCount,
    LoanScheduleTotalsDto Before,
    LoanScheduleTotalsDto After,
    IReadOnlyList<LoanScheduleChangeRowDto> Rows)
{
    public bool IsLegacy => LegacyKind is not null;

    /// <summary>The write is a legacy reconciliation and needs acceptLegacyReconciliation = true.</summary>
    public bool RequiresLegacyReconciliation => LegacyKind is not null;

    public static LoanScheduleChangePreviewDto From(Loan loan, LoanScheduleChangePlan plan, string revision) => new(
        loan.Id.Value, loan.CurrencyId.Value, plan.Kind.ToString(), revision, plan.LegacyKind?.ToString(),
        plan.AffectedCount, plan.ExcludedPaidCount, Totals(plan.Before), Totals(plan.After),
        plan.Rows.Select(r => new LoanScheduleChangeRowDto(
            r.Position, r.OldDueDate, r.OldAmount, r.NewDueDate, r.NewAmount, r.PaidAmount, r.Status?.ToString(), r.Affected)
        {
            IsExecuted = r.IsExecuted,
        }).ToList());

    private static LoanScheduleTotalsDto Totals(LoanScheduleTotals t) =>
        new(t.AmountToRepay, t.ScheduledAmount, t.PaidAmount, t.RemainingAmount) { ExecutedAmount = t.ExecutedAmount };
}

/// <param name="IsExecuted">ADR-0026 §10: due before the business date — will be stored executed when the loan is created.</param>
public sealed record LoanScheduleTermsItemDto(int Position, DateOnly DueDate, decimal Amount, bool IsExecuted = false);

/// <summary>
/// Schedule generated from the terms before the loan is created (ADR-0026 §2): the total and the derived term. ADR-0026 §10:
/// how many items are due before the business date (stored executed), their sum and the remaining amount after creation.
/// </summary>
public sealed record LoanSchedulePreviewDto(
    IReadOnlyList<LoanScheduleTermsItemDto> Items, int NumberOfPayments, DateOnly FirstPaymentDate, DateOnly LastPaymentDate, decimal TotalAmount)
{
    public int ExecutedCount { get; init; }

    public decimal ExecutedAmount { get; init; }

    public decimal RemainingAmount { get; init; }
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
        LoanScheduleItemDto ToItem(LoanScheduleItemState state) => new(
            state.Position, state.DueDate, state.Amount, state.PaidAmount, state.OutstandingAmount, state.Status.ToString(),
            loan.AmountChangeUnavailableReason(state, paid)?.ToString())
        {
            IsExecuted = state.IsExecuted,
        };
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
            ScheduleRevision = LoanScheduleRevision.Compute(loan, facts),
            LegacyKind = loan.LegacyKind?.ToString(),
            ExecutedAmount = loan.ExecutedAmount,
        };
    }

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

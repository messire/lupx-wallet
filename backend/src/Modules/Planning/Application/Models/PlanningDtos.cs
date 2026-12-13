using LupexWallet.Planning.Domain;

namespace LupexWallet.Planning.Application;

public sealed record RecurrenceDto(RecurrenceFrequency Frequency, int Interval, DateOnly? Until, int? Count, int? DayOfMonth);

public sealed record PlannedTransactionDto(
    Guid Id,
    Guid OperationTypeId,
    PlannedDirection Direction,
    decimal Amount,
    Guid CurrencyId,
    Guid? WalletId,
    string? Description,
    DateOnly StartDate,
    RecurrenceDto? Recurrence,
    PlannedTransactionStatus Status,
    bool HasExecutions,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? FinishedAt,
    IReadOnlyList<PlannedAmountChangeDto> AmountChanges)
{
    /// <summary>R1b (ADR-0020 §2): explicitly linked loan; null — no link.</summary>
    public Guid? LoanId { get; init; }

    /// <summary>R1b: state of the loan link; null — no link.</summary>
    public LoanLinkState? LoanLinkState { get; init; }

    /// <summary>R1b: the plan is a payment of this fund goal; null — not linked.</summary>
    public Guid? FundId { get; init; }

    public static PlannedTransactionDto FromDomain(PlannedTransaction plan) => new(
        plan.Id.Value,
        plan.OperationTypeId.Value,
        plan.Direction,
        plan.Amount,
        plan.CurrencyId.Value,
        plan.WalletId?.Value,
        plan.Description,
        plan.StartDate,
        plan.Recurrence is { } rule ? new RecurrenceDto(rule.Frequency, rule.Interval, rule.Until, rule.Count, rule.DayOfMonth) : null,
        plan.Status,
        plan.HasExecutions,
        plan.CreatedAt,
        plan.UpdatedAt,
        plan.FinishedAt,
        plan.AmountChanges.OrderBy(c => c.EffectiveFrom).Select(c => new PlannedAmountChangeDto(c.EffectiveFrom, c.Amount)).ToList())
    {
        LoanId = plan.LoanId?.Value,
        LoanLinkState = plan.LoanLinkState,
        FundId = plan.FundId?.Value,
    };
}

/// <summary>Plan amount from a date on (ADR-0010 §6, В12).</summary>
public sealed record PlannedAmountChangeDto(DateOnly EffectiveFrom, decimal Amount);

public sealed record PlannedTransactionPageDto(IReadOnlyList<PlannedTransactionDto> Data, string? NextCursor, bool HasMore);

public sealed record PlannedOccurrenceExecutionDto(Guid OperationId, decimal Amount, bool IsOperationDeleted, DateTimeOffset ExecutedAt);

/// <summary>One computed occurrence with the plan fields a client needs to show it.</summary>
public sealed record PlannedOccurrenceDto(
    Guid PlannedTransactionId,
    DateOnly OccurrenceDate,
    DateOnly EffectiveDate,
    Guid OperationTypeId,
    PlannedDirection Direction,
    Guid CurrencyId,
    Guid? WalletId,
    string? Description,
    decimal PlannedAmount,
    decimal ExecutedAmount,
    decimal ExpectedAmount,
    PlannedOccurrenceStatus Status,
    bool IsOverdue,
    bool IsMoved,
    bool IsAmountChanged,
    IReadOnlyList<PlannedOccurrenceExecutionDto> Executions)
{
    /// <summary>R1b: the plan's loan link state — Confirmed blocks a separate execution.</summary>
    public LoanLinkState? LoanLinkState { get; init; }

    /// <summary>The fund the plan pays (R1b); its execution is a spending of the fund (release blocker #96).</summary>
    public Guid? FundId { get; init; }

    public static PlannedOccurrenceDto From(PlannedTransaction plan, PlannedOccurrence occurrence) => new(
        plan.Id.Value,
        occurrence.OccurrenceDate,
        occurrence.EffectiveDate,
        plan.OperationTypeId.Value,
        plan.Direction,
        plan.CurrencyId.Value,
        plan.WalletId?.Value,
        plan.Description,
        occurrence.PlannedAmount,
        occurrence.ExecutedAmount,
        occurrence.ExpectedAmount,
        occurrence.Status,
        occurrence.IsOverdue,
        occurrence.IsMoved,
        occurrence.IsAmountChanged,
        occurrence.Executions
            .Select(e => new PlannedOccurrenceExecutionDto(e.OperationId.Value, e.Amount, e.IsOperationDeleted, e.ExecutedAt))
            .ToList())
    {
        LoanLinkState = plan.LoanLinkState,
        FundId = plan.FundId?.Value,
    };
}

public sealed record PlannedOccurrenceListDto(DateOnly From, DateOnly To, IReadOnlyList<PlannedOccurrenceDto> Data);

public sealed record PlannedOccurrenceExecutionResultDto(PlannedOccurrenceDto Occurrence, Guid OperationId);

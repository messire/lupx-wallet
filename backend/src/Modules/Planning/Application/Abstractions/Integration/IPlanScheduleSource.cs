using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Read-only port published by Planning for Reporting's financial plan (issue #58, ADR-0017 §8, ADR-0001 way 3):
/// the full schedule of plans — active and finished, every occurrence status — with the parts of the position identity
/// <c>assigned + overpaid = executed + remaining + cancelled</c> (ADR-0017 §5), where assigned is
/// <see cref="PlanScheduleItem.PlannedAmount"/> and remaining is <see cref="PlanScheduleItem.ExpectedAmount"/>.
/// «Today» is the <c>asOf</c> argument, never the clock (ADR-0017 §2). Implemented in Planning.Infrastructure;
/// <see cref="IPlannedOccurrencesSource"/> stays unchanged for the cash-flow forecast.
/// </summary>
public interface IPlanScheduleSource
{
    /// <summary>
    /// Occurrences with <paramref name="from"/> ≤ EffectiveDate ≤ <paramref name="to"/> of all plans, ordered by effective
    /// date. A finished plan gives only occurrences with counted executions and its stored skips: its other not executed
    /// occurrences are not reconstructed (ADR-0017, Q3 option A).
    /// </summary>
    Task<IReadOnlyList<PlanScheduleItem>> ListScheduleAsync(
        DateOnly from, DateOnly to, DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// Occurrences of active plans still expected (ExpectedAmount &gt; 0) with EffectiveDate &lt; <paramref name="before"/>,
    /// without a lower bound (read from the plans' start dates) — the overdue before the period, carried to asOf once (ADR-0017 §2).
    /// </summary>
    Task<IReadOnlyList<PlanScheduleItem>> ListOutstandingBeforeAsync(
        DateOnly before, DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// Связи «операция → наступление плана» для данных операций (ревью #58, R2): операция периода может исполнять
    /// наступление вне периода (полностью исполненное до from или досрочно исполненное после to) — такие наступления не
    /// входят ни в расписание периода, ни в просрочку, но факт всё равно связан с планом. Возвращаются только
    /// засчитанные исполнения (операция не удалена, её вид и валюта соответствуют плану — как у
    /// <see cref="PlannedOccurrenceReader.FulfilsPlan"/>). Ровно один запрос при любом входе.
    /// </summary>
    Task<IReadOnlyList<PlanExecutionLink>> ListExecutionLinksAsync(
        IReadOnlyCollection<OperationFact> operations, CancellationToken cancellationToken);
}

/// <summary>Засчитанное исполнение: операция <see cref="OperationId"/> исполняет наступление (план, исходная дата).</summary>
public sealed record PlanExecutionLink(OperationId OperationId, PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate);

public enum PlanScheduleDirection
{
    Income,
    Expense,
}

public enum PlanScheduleStatus
{
    Active,
    Finished,
}

public enum PlanScheduleOccurrenceStatus
{
    Expected,
    PartiallyExecuted,
    Executed,
    Skipped,
}

/// <summary>One occurrence of a plan; all amounts are in <see cref="CurrencyId"/> (the plan currency), never negative.</summary>
/// <param name="OccurrenceDate">Original date: with <see cref="PlannedTransactionId"/> the key of the occurrence, unchanged by a move.</param>
/// <param name="EffectiveDate">Date after a move: the occurrence belongs to the month of this date.</param>
/// <param name="WalletId">Default wallet of the plan; null when the plan has none.</param>
/// <param name="PlannedAmount">Assigned: the amount of the occurrence with its deviation; includes executed and cancelled parts.</param>
/// <param name="ExecutedAmount">Sum of the counted executions, wherever the operation date is.</param>
/// <param name="ExpectedAmount">Remaining: planned − executed for a pending occurrence of an active plan, otherwise 0.</param>
/// <param name="CancelledAmount">max(0, planned − executed) when the occurrence is skipped or the plan is finished, otherwise 0.</param>
/// <param name="OverpaidAmount">max(0, executed − planned).</param>
/// <param name="IsOverdue">Pending and EffectiveDate before <c>asOf</c>.</param>
public sealed record PlanScheduleItem(
    PlannedTransactionId PlannedTransactionId,
    DateOnly OccurrenceDate,
    DateOnly EffectiveDate,
    OperationTypeId OperationTypeId,
    PlanScheduleDirection Direction,
    CurrencyId CurrencyId,
    WalletId? WalletId,
    PlanScheduleStatus PlanStatus,
    PlanScheduleOccurrenceStatus OccurrenceStatus,
    decimal PlannedAmount,
    decimal ExecutedAmount,
    decimal ExpectedAmount,
    decimal CancelledAmount,
    decimal OverpaidAmount,
    bool IsOverdue,
    bool IsMoved,
    bool IsAmountChanged,
    IReadOnlyList<PlanScheduleExecution> Executions)
{
    /// <summary>R1b (ADR-0020 §2): explicitly linked loan; null — no link.</summary>
    public LoanId? LoanId { get; init; }

    /// <summary>R1b: state of the loan link; null — no link (an independent flow).</summary>
    public PlanScheduleLoanLinkState? LoanLinkState { get; init; }

    /// <summary>R1b: the plan is a payment of this fund goal; null — not linked.</summary>
    public FundId? FundId { get; init; }
}

/// <summary>State of the explicit plan ↔ loan link (ADR-0020 §2, R1b), as set by the user.</summary>
public enum PlanScheduleLoanLinkState
{
    Pending,
    Confirmed,
    Rejected,
    Independent,
}

/// <param name="Amount">Current amount of the operation in the plan currency; 0 when it does not count.</param>
/// <param name="IsCounted">False when the operation is soft-deleted or no longer fulfils the plan (kind or currency changed).</param>
public sealed record PlanScheduleExecution(OperationId OperationId, decimal Amount, bool IsCounted);

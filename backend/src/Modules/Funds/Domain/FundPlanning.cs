using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Planning fields of a fund (ADR-0020 §4, #139): the target date (a goal — when it is to be provided, a debt — the return date) and
/// the priority of the debt repayment queue. The planned amounts of a fund are set by the financial plan («Накопление на цель»,
/// «Погашение долгов»); a fund has no contribution schedule of its own since #139.
/// </summary>
public sealed record FundPlanningValues(DateOnly? TargetDate, int Priority)
{
    public const int MinPriority = 0;
    public const int MaxPriority = 100;

    /// <summary>Defaults of a request without planning fields.</summary>
    public static FundPlanningValues Default { get; } = new(null, 0);
}

/// <summary>Which schedule a legacy execution record belongs to: a manual reserve plan or the fund's former automatic strategy.</summary>
public enum FundContributionScheduleKind
{
    ReservePlan,
    Strategy,
}

/// <summary>Id of a legacy execution record.</summary>
public readonly record struct FundContributionExecutionId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>
/// #139: a legacy execution record of a contribution occurrence (R3, ADR-0023, removed by #139) — read-only history. One row per
/// occurrence key (schedule, revision, original date) with the account, its currency, the planned (null — Surplus), executed and
/// reconciled amounts. Kept so the planned intent and the fact of months before the reserve journal (ADR-0027 §4) stay as they
/// were; never created or changed any more. Not part of the fund aggregate: read only by the history port of Funds.
/// </summary>
public sealed class FundContributionExecution
{
    public FundContributionExecutionId Id { get; private set; }
    public FundId FundId { get; private set; }
    public Guid ScheduleId { get; private set; }
    public FundContributionScheduleKind ScheduleKind { get; private set; }
    public int Revision { get; private set; }
    public DateOnly OriginalDate { get; private set; }
    public AccountId AccountId { get; private set; }
    public CurrencyId CurrencyId { get; private set; }
    public decimal? PlannedAmount { get; private set; }
    public decimal ExecutedAmount { get; private set; }

    /// <summary>The part of <see cref="ExecutedAmount"/> bound to the initial reserve by a reconciliation (no allocation behind it).</summary>
    public decimal ReconciledAmount { get; private set; }

    public bool IsReconciliation { get; private set; }
    public bool AwaitsReconciliation { get; private set; }
    public bool RemainderCancelled { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundContributionExecution()
    {
        // EF Core only.
    }
}

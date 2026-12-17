using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0017 §8, §14; ADR-0020 §2, §4 — R3; ADR-0001 §2, way c): the open
/// occurrences of the reserve schedules of the active funds — manual reserve plans and automatic strategies, with their
/// execution state. The schedule rule stays in Funds (Funds.Domain.FundContributionSchedule); a closed fund gives no
/// occurrences. Coverage, shortfall, the Surplus amount and the account's availability in a scope are decided by the consumer.
/// </summary>
public interface IFundReservePlansSource
{
    /// <summary>
    /// Occurrences still expected on or after <paramref name="from"/> (the business date asOf of the consumer) up to
    /// <paramref name="to"/> (empty when from &gt; to): executed parts are left out, an open remainder of an earlier
    /// occurrence is dated <paramref name="from"/>. Ordered by date, then priority (higher first), then fund id and
    /// schedule id. A fixed number of queries.
    /// </summary>
    Task<IReadOnlyList<FundReserveOccurrence>> ListReserveOccurrencesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// #115 (ADR-0025 §2): every execution record of every fund, closed ones included, whose occurrence date is in
    /// [<paramref name="from"/>, <paramref name="to"/>] — executed, partly executed, reconciled as not executed (executed 0) and
    /// with a cancelled remainder — with its key, account, currency, planned and executed amounts (account currency). Replaces
    /// the executed-only facts of R5 (the fact is a record with a positive executed amount). One query.
    /// </summary>
    Task<IReadOnlyList<FundContributionRecord>> ListContributionRecordsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// #115 (ADR-0024 §3, §5): the schedule of every active fund over [<paramref name="from"/>, <paramref name="to"/>] without
    /// amounts — its strategy, whether it has a nominal contribution amount (Fixed, Deadline, Manual with a reserve plan) and the
    /// occurrence dates of the current schedule (strategy day from its effective start, current revision of each manual plan),
    /// past dates included. Deterministic; reads no facts or rates.
    /// </summary>
    Task<IReadOnlyList<FundScheduleView>> ListSchedulesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// #126: the contribution lines of the reserve journal of every fund (closed ones included) dated in [<paramref name="from"/>,
    /// <paramref name="to"/>] — a reserve by the user or by an executed occurrence (positive) and its undo (negative); releases by a
    /// spending, a loan payment, the closing of the fund or a manual release (a withdrawal, critic C1) are not contributions and are
    /// left out. One query.
    /// </summary>
    Task<IReadOnlyList<FundContributionLine>> ListContributionLinesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>#126: a dated contribution (or its undo, negative) of a fund on one account, in the account currency.</summary>
public sealed record FundContributionLine(FundId FundId, AccountId AccountId, CurrencyId CurrencyId, DateOnly Date, decimal Amount)
{
    /// <summary>
    /// The fund was a Debt (never loan-linked) when the line was written — the actual of a debt repayment item (critic C2: by the type
    /// at the time of the fact, not the current one).
    /// </summary>
    public bool IsDebt { get; init; }
}

/// <summary>
/// An execution record of a contribution occurrence (#115): the fund, the key (schedule, revision, original date), the account and
/// its currency, the planned amount (null — Surplus), the executed amount and whether the rest was cancelled.
/// </summary>
public sealed record FundContributionRecord(
    FundId FundId,
    Guid ScheduleId,
    int Revision,
    DateOnly OriginalDate,
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    bool RemainderCancelled);

/// <summary>An occurrence date of a fund schedule (key without an amount).</summary>
public sealed record FundScheduleDate(Guid ScheduleId, int Revision, DateOnly Date);

/// <summary>
/// The schedule of an active fund (#115): strategy (Manual, Fixed, Deadline, Surplus), whether its contributions have a nominal
/// planned amount (Surplus and Manual without a reserve plan have none) and the occurrence dates of the range.
/// </summary>
public sealed record FundScheduleView(FundId FundId, string Strategy, bool HasPlannedAmount, IReadOnlyList<FundScheduleDate> Dates);

/// <param name="ReservePlanId">Schedule id of the occurrence key: the reserve plan, or the fund itself for a strategy.</param>
/// <param name="AccountId">
/// The account: of the plan (also a deleted or archived one), or the active account of the strategy's wallet + currency;
/// null — the strategy has no such account (the consumer treats it as unavailable).
/// </param>
/// <param name="WalletId">Wallet of the account; null if the account was deleted.</param>
/// <param name="AccountCurrencyId">Currency of the account (= of <paramref name="Amount"/>).</param>
/// <param name="Date">Where the forecast puts it: the original date, or asOf for an open remainder of an earlier one.</param>
/// <param name="Amount">
/// What is still expected, in the account currency; null for a Surplus occurrence (the consumer computes it) or when the
/// amount of an automatic strategy needs a missing rate (the consumer marks the reserve as partial).
/// </param>
public sealed record FundReserveOccurrence(
    Guid ReservePlanId,
    FundId FundId,
    CurrencyId FundCurrencyId,
    AccountId? AccountId,
    WalletId? WalletId,
    CurrencyId AccountCurrencyId,
    DateOnly Date,
    decimal? Amount,
    DateTimeOffset PlanCreatedAt)
{
    /// <summary>R3 key: revision and original date (with <see cref="ReservePlanId"/>).</summary>
    public int Revision { get; init; } = 1;

    public DateOnly OriginalDate { get; init; }

    /// <summary>The occurrence belongs to the fund's automatic strategy (schedule id = fund id), not to a manual plan.</summary>
    public bool IsStrategy { get; init; }

    /// <summary>The fund's strategy name: Manual, Fixed, Deadline or Surplus.</summary>
    public string Strategy { get; init; } = "Manual";

    public int Priority { get; init; }

    public bool IsSurplus { get; init; }

    /// <summary>The occurrence of a legacy plan on the release date, not reconciled yet (the consumer marks it partial).</summary>
    public bool NeedsReconciliation { get; init; }

    /// <summary>Already executed part of the occurrence (account currency).</summary>
    public decimal ExecutedAmount { get; init; }

    /// <summary>Planned, NeedsReconciliation or PartiallyExecuted (open occurrences only).</summary>
    public string Status { get; init; } = "Planned";
}

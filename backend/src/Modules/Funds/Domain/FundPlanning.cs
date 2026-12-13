using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// How the future reserves of a fund are planned (ADR-0020 §4, R3). <see cref="Manual"/> — the fund's own reserve plans
/// (<see cref="FundReservePlan"/>); the other three are automatic: a monthly contribution on an explicit account
/// (wallet + currency) and day, the amount computed from what is left to provide. A fund kind is not implied (B13).
/// </summary>
public enum FundStrategy
{
    /// <summary>The fund's manual reserve plans (the only behaviour before R3; every existing fund).</summary>
    Manual,

    /// <summary>A positive monthly amount until the target is provided (the last one is cut to what is left).</summary>
    Fixed,

    /// <summary>What is left to provide is divided over the contribution dates up to <see cref="Fund.TargetDate"/>.</summary>
    Deadline,

    /// <summary>The free money left after the obligations and the necessary budgets, by priority (computed by Reporting).</summary>
    Surplus,
}

/// <summary>Which schedule an occurrence belongs to: a manual reserve plan or the fund's automatic strategy.</summary>
public enum FundContributionScheduleKind
{
    ReservePlan,
    Strategy,
}

/// <summary>
/// Planning fields of a fund (ADR-0020 §4): the provision date, the priority and the strategy with its schedule.
/// <see cref="ContributionAmount"/> — Fixed only, in the account currency (like a manual plan's amount).
/// <see cref="ContributionStartDate"/> — the first date the automatic schedule may produce (null — the business date of
/// the change); never earlier than the business date of the change (no retroactive contributions).
/// </summary>
public sealed record FundPlanningValues(
    DateOnly? TargetDate,
    int Priority,
    FundStrategy Strategy,
    WalletId? ContributionWalletId,
    CurrencyId? ContributionCurrencyId,
    int? ContributionDay,
    decimal? ContributionAmount,
    DateOnly? ContributionStartDate)
{
    public const int MinPriority = 0;
    public const int MaxPriority = 100;

    /// <summary>Defaults of every fund before R3 and of a request without planning fields.</summary>
    public static FundPlanningValues Default { get; } = new(null, 0, FundStrategy.Manual, null, null, null, null, null);

    public bool IsAutomatic => Strategy != FundStrategy.Manual;
}

/// <summary>Key of one occurrence of a schedule (ADR-0020 §4): (schedule id, revision, original date).</summary>
public readonly record struct FundContributionKey(Guid ScheduleId, int Revision, DateOnly OriginalDate);

/// <summary>State of an occurrence as the user sees it (computed, never stored).</summary>
public enum FundContributionStatus
{
    /// <summary>Not executed yet (also after an undo, or reconciled as not executed).</summary>
    Planned,

    /// <summary>The occurrence on the release date of a legacy plan: the user confirms what was already reserved.</summary>
    NeedsReconciliation,

    PartiallyExecuted,

    Executed,

    /// <summary>Partly executed, the rest explicitly cancelled.</summary>
    RemainderCancelled,
}

/// <summary>What changed an execution record (the action of its audit entry).</summary>
public enum FundContributionChange
{
    Executed,
    Reconciled,
    RemainderCancelled,
    RemainderRestored,
}

/// <summary>Id of an execution record.</summary>
public readonly record struct FundContributionExecutionId(Guid Value)
{
    public static FundContributionExecutionId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Execution of one occurrence of a reserve schedule (ADR-0020 §2, §4; R3). Child entity of <see cref="Fund"/>: one row
/// per occurrence key, created on the first execution or reconciliation and never deleted (history; an undo sets the
/// executed amount back to 0). Amounts are in the account currency. <see cref="PlannedAmount"/> is the occurrence amount
/// frozen at the first execution; null for a Surplus occurrence (its amount is computed by Reporting) — then the executed
/// amount closes the occurrence. The reserve itself is an allocation of the fund (<see cref="Fund.Reserve"/>); a
/// reconciliation binds an existing reserve and changes no allocation.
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

    /// <summary>
    /// Release blocker #97: the part of <see cref="ExecutedAmount"/> bound to the initial reserve by a reconciliation (no
    /// allocation behind it); the rest was reserved by executions. 0 for a record that is not a reconciliation.
    /// </summary>
    public decimal ReconciledAmount { get; private set; }

    /// <summary>Created by a reconciliation of a legacy occurrence (the reserve already existed).</summary>
    public bool IsReconciliation { get; private set; }

    /// <summary>
    /// Release blocker #97 (ADR-0023 §6, the owner's decision of 2026-12-13): the unreconciled cutoff occurrence of a legacy
    /// plan kept under its original key, with the plan's amount, account and currency before the change, when the plan's
    /// revision, amount, account or currency changed, its template dropped the date, the plan was deleted (#103) or the fund
    /// switched to an automatic strategy. It needs the reconciliation (<see cref="FundContributionStatus.NeedsReconciliation"/>)
    /// until the user reconciles it (any amount, 0 included); the remainder may also be cancelled. Never set again.
    /// </summary>
    public bool AwaitsReconciliation { get; private set; }

    public bool RemainderCancelled { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public FundContributionKey Key => new(ScheduleId, Revision, OriginalDate);

    /// <summary>What is still expected of the occurrence (0 when closed, cancelled or of an unknown amount).</summary>
    public decimal Outstanding =>
        RemainderCancelled || PlannedAmount is not { } planned ? 0m : Math.Max(0m, planned - ExecutedAmount);

    public FundContributionStatus Status => this switch
    {
        { PlannedAmount: null } => ExecutedAmount > 0m ? FundContributionStatus.Executed : FundContributionStatus.Planned,
        { RemainderCancelled: true } => FundContributionStatus.RemainderCancelled,
        { AwaitsReconciliation: true } => FundContributionStatus.NeedsReconciliation,
        _ when ExecutedAmount >= PlannedAmount => FundContributionStatus.Executed,
        _ when ExecutedAmount > 0m => FundContributionStatus.PartiallyExecuted,
        _ => FundContributionStatus.Planned,
    };

    private FundContributionExecution()
    {
        // EF Core only.
    }

    internal static FundContributionExecution Create(
        FundId fundId,
        FundContributionKey key,
        FundContributionScheduleKind kind,
        AccountId accountId,
        CurrencyId currencyId,
        decimal? plannedAmount,
        bool isReconciliation,
        DateTimeOffset now,
        bool awaitsReconciliation = false) => new()
    {
        Id = FundContributionExecutionId.New(),
        FundId = fundId,
        ScheduleId = key.ScheduleId,
        ScheduleKind = kind,
        Revision = key.Revision,
        OriginalDate = key.OriginalDate,
        AccountId = accountId,
        CurrencyId = currencyId,
        PlannedAmount = plannedAmount,
        ExecutedAmount = 0m,
        IsReconciliation = isReconciliation,
        AwaitsReconciliation = awaitsReconciliation,
        CreatedAt = now,
        UpdatedAt = now,
    };

    internal void SetExecuted(decimal amount, DateTimeOffset now)
    {
        ExecutedAmount = amount;
        UpdatedAt = now;
    }

    internal void SetReconciled(decimal reconciled, decimal executed, DateTimeOffset now)
    {
        AwaitsReconciliation = false;
        ReconciledAmount = reconciled;
        ExecutedAmount = executed;
        UpdatedAt = now;
    }

    internal void SetRemainderCancelled(bool cancelled, DateTimeOffset now)
    {
        RemainderCancelled = cancelled;
        UpdatedAt = now;
    }
}

/// <summary>
/// One open occurrence of a fund's reserve schedules as of the business date (pure output of
/// <see cref="FundContributionSchedule"/>). <see cref="ProjectionDate"/> — where the forecast puts it: the original date,
/// or the business date for an open remainder of an earlier occurrence (carried once). Amounts are in the account
/// currency (<see cref="CurrencyId"/>); <see cref="OutstandingAmount"/> is null for a Surplus occurrence (Reporting
/// computes it) or when the amount needs a rate that is missing. <see cref="AccountId"/> — the manual plan's account or the
/// account resolved from the strategy's wallet + currency (null — none, or the caller could not resolve it).
/// </summary>
public sealed record FundScheduledContribution(
    FundContributionKey Key,
    FundContributionScheduleKind Kind,
    DateOnly ProjectionDate,
    AccountId? AccountId,
    WalletId? WalletId,
    CurrencyId CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    decimal? OutstandingAmount,
    FundContributionStatus Status,
    bool IsSurplus);

/// <summary>
/// Result of <see cref="FundContributionSchedule.Build"/>: the open occurrences dated up to the horizon and, for a Deadline
/// fund, the part of what is left to provide that no contribution date can take (no dates before the deadline) — a deficit,
/// in the strategy's account currency.
/// </summary>
public sealed record FundScheduleResult(IReadOnlyList<FundScheduledContribution> Contributions, decimal? DeadlineDeficit);

/// <summary>
/// Inputs of a strategy schedule computed by the caller: what is left to provide in the strategy's account currency
/// (max(0, target − spent − reserved) at the current rate; null — no rate) and the resolved account of the wallet + currency.
/// </summary>
public sealed record FundStrategyContext(decimal? LeftToProvide, AccountId? AccountId);

/// <summary>
/// Pure rule of the fund's reserve schedule (ADR-0020 §2, §4; R3). Produces the occurrences still expected on or after the
/// business date <c>asOf</c>, up to <c>to</c>:
/// <list type="bullet">
/// <item>open execution records (partly executed, undone or reconciled as not executed, remainder not cancelled; a kept
/// unreconciled cutoff of a legacy plan — ADR-0023 §6) — their remainder, on max(original date, asOf);</item>
/// <item>a manual fund: occurrences of the current revision of each reserve plan from max(effectiveFrom, asOf); the
/// occurrence on the tracking start of a legacy plan needs a reconciliation until it has a record;</item>
/// <item>an automatic fund: monthly on the contribution day (clamped to the month's end) from max(effectiveFrom, asOf);
/// Fixed — min(amount, left), until nothing is left; Deadline — left divided over all dates up to the deadline, each
/// rounded down to 2 decimals and the last one taking the rest; no date — a deficit; Surplus — dates only (no amount).</item>
/// </list>
/// A date that already has a record of the same schedule (any revision) is not produced again. Past occurrences without a
/// record are not carried (a reserve not made is not a debt; Deadline spreads what is left anyway).
/// </summary>
public static class FundContributionSchedule
{
    public const int AmountDecimals = 2;

    public static FundScheduleResult Build(
        Fund fund, DateOnly asOf, DateOnly to, FundStrategyContext? strategy = null)
    {
        var result = new List<FundScheduledContribution>();
        if (!fund.IsActive)
        {
            return new FundScheduleResult(result, null);
        }

        var recorded = fund.ContributionExecutions.Select(e => (e.ScheduleId, e.OriginalDate)).ToHashSet();

        foreach (var record in fund.ContributionExecutions
                     .Where(e => e.Outstanding > 0m)
                     .OrderBy(e => e.OriginalDate).ThenBy(e => e.CreatedAt))
        {
            var date = record.OriginalDate < asOf ? asOf : record.OriginalDate;
            if (date > to)
            {
                continue;
            }

            result.Add(new FundScheduledContribution(
                record.Key, record.ScheduleKind, date, record.AccountId, null, record.CurrencyId, record.PlannedAmount,
                record.ExecutedAmount, record.Outstanding, record.Status, false));
        }

        decimal? deficit = null;
        if (fund.Strategy == FundStrategy.Manual)
        {
            AddManual(fund, asOf, to, recorded, result);
        }
        else
        {
            deficit = AddStrategy(fund, asOf, to, strategy ?? new FundStrategyContext(null, null), recorded, result);
        }

        return new FundScheduleResult(
            result.OrderBy(c => c.ProjectionDate).ThenBy(c => c.Key.OriginalDate).ThenBy(c => c.Key.ScheduleId).ToList(),
            deficit);
    }

    /// <summary>Contribution dates of the strategy's current revision in [from, to] (monthly on the day, clamped).</summary>
    public static IEnumerable<DateOnly> StrategyDates(Fund fund, DateOnly from, DateOnly to)
    {
        if (fund.ContributionDay is not { } day || fund.ScheduleEffectiveFrom is not { } effectiveFrom)
        {
            yield break;
        }

        var start = from < effectiveFrom ? effectiveFrom : from;
        if (start > to)
        {
            yield break;
        }

        var month = new DateOnly(start.Year, start.Month, 1);
        while (month <= to)
        {
            var date = new DateOnly(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
            if (date >= start && date <= to)
            {
                yield return date;
            }

            month = month.AddMonths(1);
        }
    }

    private static void AddManual(
        Fund fund, DateOnly asOf, DateOnly to, HashSet<(Guid, DateOnly)> recorded, List<FundScheduledContribution> result)
    {
        foreach (var plan in fund.ReservePlans)
        {
            var key = plan.Id.Value;
            // The cutoff of a legacy plan while its key and values are the current ones. A change that would move or drop
            // the key or change its amount/account (and a deletion of the plan) keeps the occurrence as a record under the old
            // key first (Fund.KeepReconciliationObligation, ADR-0023 §6).
            var reconcile = plan.HasReconciliationCutoff && !recorded.Contains((key, plan.TrackingStart));
            if (reconcile && plan.TrackingStart < asOf && asOf <= to)
            {
                result.Add(Planned(fund, plan, plan.TrackingStart, asOf, FundContributionStatus.NeedsReconciliation));
            }

            var from = plan.EffectiveFrom < asOf ? asOf : plan.EffectiveFrom;
            foreach (var date in plan.OccurrencesBetween(from, to).Where(d => !recorded.Contains((key, d))))
            {
                var status = reconcile && date == plan.TrackingStart
                    ? FundContributionStatus.NeedsReconciliation
                    : FundContributionStatus.Planned;
                result.Add(Planned(fund, plan, date, date, status));
            }
        }
    }

    private static FundScheduledContribution Planned(
        Fund fund, FundReservePlan plan, DateOnly originalDate, DateOnly projectionDate, FundContributionStatus status) =>
        new(
            new FundContributionKey(plan.Id.Value, plan.Revision, originalDate),
            FundContributionScheduleKind.ReservePlan,
            projectionDate,
            plan.AccountId,
            null,
            plan.CurrencyId,
            plan.Amount,
            0m,
            plan.Amount,
            status,
            false);

    private static decimal? AddStrategy(
        Fund fund,
        DateOnly asOf,
        DateOnly to,
        FundStrategyContext context,
        HashSet<(Guid, DateOnly)> recorded,
        List<FundScheduledContribution> result)
    {
        var scheduleId = fund.Id.Value;
        var currencyId = fund.ContributionCurrencyId!.Value;
        // Open remainders in the strategy's currency are already expected — not asked for again.
        var left = context.LeftToProvide is { } need
            ? Math.Max(0m, need - result.Where(c => c.CurrencyId == currencyId).Sum(c => c.OutstandingAmount ?? 0m))
            : (decimal?)null;

        var horizon = fund.Strategy == FundStrategy.Deadline && fund.TargetDate is { } targetDate ? targetDate : to;
        var dates = StrategyDates(fund, asOf, horizon).Where(d => !recorded.Contains((scheduleId, d))).ToList();

        FundScheduledContribution Item(DateOnly date, decimal? amount) => new(
            new FundContributionKey(scheduleId, fund.ScheduleRevision, date),
            FundContributionScheduleKind.Strategy,
            date,
            context.AccountId,
            fund.ContributionWalletId,
            currencyId,
            amount,
            0m,
            amount,
            FundContributionStatus.Planned,
            fund.Strategy == FundStrategy.Surplus);

        switch (fund.Strategy)
        {
            case FundStrategy.Fixed:
                foreach (var date in dates.Where(d => d <= to))
                {
                    if (left is not { } remaining)
                    {
                        result.Add(Item(date, null));
                        continue;
                    }

                    var amount = Math.Min(fund.ContributionAmount!.Value, remaining);
                    if (amount <= 0m)
                    {
                        break;
                    }

                    left = remaining - amount;
                    result.Add(Item(date, amount));
                }

                return null;

            case FundStrategy.Deadline:
                if (left is not { } total)
                {
                    result.AddRange(dates.Where(d => d <= to).Select(d => Item(d, null)));
                    return null;
                }

                if (total <= 0m)
                {
                    return 0m;
                }

                if (dates.Count == 0)
                {
                    return total;
                }

                var share = Math.Round(total / dates.Count, AmountDecimals, MidpointRounding.ToZero);
                for (var i = 0; i < dates.Count; i++)
                {
                    var amount = i == dates.Count - 1 ? total - share * (dates.Count - 1) : share;
                    if (dates[i] <= to && amount > 0m)
                    {
                        result.Add(Item(dates[i], amount));
                    }
                }

                return 0m;

            default:
                if (left is not 0m)
                {
                    result.AddRange(dates.Select(d => Item(d, null)));
                }

                return null;
        }
    }
}

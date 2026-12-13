using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>Id of a reserve plan of a fund (ADR-0017 §14).</summary>
public readonly record struct FundReservePlanId(Guid Value)
{
    public static FundReservePlanId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}

/// <summary>Repetition of a reserve plan (ADR-0017 §14).</summary>
public enum FundReservePlanFrequency
{
    /// <summary>One occurrence on the start date.</summary>
    Once,

    /// <summary>Every month on the day of the start date; in a shorter month — on its last day.</summary>
    Monthly,
}

/// <summary>
/// Reserve plan — the intention to set money of an account aside for the fund in the future (ADR-0017 §14). Child entity of
/// <see cref="Fund"/> (ADR-0010 §4), changed only through the fund. The plan never reserves by itself: allocations stay as
/// they are, the plan only feeds the financial plan forecast. The amount is in the account currency
/// (<see cref="CurrencyId"/> — the account currency, kept as a denormalized column like in <see cref="FundAllocation"/>:
/// the currency of an account never changes, ADR-0014 §7, and the plan still shows its amount after the account was
/// deleted). Occurrences are computed (<see cref="FundReservePlanSchedule"/>), never stored.
/// </summary>
public sealed class FundReservePlan
{
    public FundReservePlanId Id { get; private set; }
    public FundId FundId { get; private set; }
    public AccountId AccountId { get; private set; }

    /// <summary>Currency of the account (= of <see cref="Amount"/>).</summary>
    public CurrencyId CurrencyId { get; private set; }

    public decimal Amount { get; private set; }
    public FundReservePlanFrequency Frequency { get; private set; }
    public DateOnly StartDate { get; private set; }

    /// <summary>Monthly only: the last date an occurrence may fall on (inclusive); null — no end.</summary>
    public DateOnly? EndDate { get; private set; }

    /// <summary>R3: revision of the schedule — a new one when the start date or the frequency changes.</summary>
    public int Revision { get; private set; } = 1;

    /// <summary>R3: first date of the current revision (business date of the creation or of the change; never earlier).</summary>
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>
    /// R3 (ADR-0020 §2): occurrences before this date are not tracked — the reserves made before are the initial fact.
    /// A plan created before R3 — the business date of the migration; a new plan — the business date of its creation.
    /// </summary>
    public DateOnly TrackingStart { get; private set; }

    /// <summary>
    /// R3: a plan that existed before the migration — its occurrence on <see cref="TrackingStart"/> (the release date) needs a
    /// reconciliation (executed in full/in part without a new reserve, or not executed).
    /// </summary>
    public bool ReconcileOnTrackingStart { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A legacy plan whose template has an occurrence on <see cref="TrackingStart"/> — the cutoff to reconcile.</summary>
    public bool HasReconciliationCutoff =>
        ReconcileOnTrackingStart && OccurrencesBetween(TrackingStart, TrackingStart).Any();

    public FundReservePlanValues Values => new(AccountId, CurrencyId, Amount, Frequency, StartDate, EndDate);

    private FundReservePlan()
    {
        // EF Core only.
    }

    internal static FundReservePlan Create(
        FundReservePlanId id, FundId fundId, FundReservePlanValues values, DateTimeOffset now, DateOnly today)
    {
        var plan = new FundReservePlan
        {
            Id = id, FundId = fundId, CreatedAt = now, Revision = 1, EffectiveFrom = today, TrackingStart = today,
        };
        plan.Apply(values, now, today, isNew: true);
        return plan;
    }

    /// <summary>
    /// Replaces the fields. A change of the start date or the frequency is a new revision from <paramref name="today"/>
    /// (ADR-0020 §4): executed occurrences keep their keys, unexecuted future ones are replaced, past ones are not rewritten.
    /// </summary>
    internal void Apply(FundReservePlanValues values, DateTimeOffset now, DateOnly today, bool isNew = false)
    {
        Validate(values.Amount, values.Frequency, values.StartDate, values.EndDate);
        if (!isNew && IsNewRevision(values))
        {
            Revision++;
            EffectiveFrom = today > TrackingStart ? today : TrackingStart;
        }

        AccountId = values.AccountId;
        CurrencyId = values.CurrencyId;
        Amount = values.Amount;
        Frequency = values.Frequency;
        StartDate = values.StartDate;
        EndDate = values.EndDate;
        UpdatedAt = now;
    }

    /// <summary>The values change the start date or the frequency — a new revision of the schedule.</summary>
    public bool IsNewRevision(FundReservePlanValues values) => values.StartDate != StartDate || values.Frequency != Frequency;

    /// <summary>
    /// Release blockers #97, #103 (ADR-0023 §6): the values would change the unreconciled cutoff occurrence — replace its
    /// revision or drop it from the template (an end date before it), so its key (id, revision, tracking start) would no
    /// longer be produced, or change its amount, account or currency, which the occurrence would otherwise take
    /// retroactively from the template.
    /// </summary>
    public bool WouldMoveReconciliationCutoff(FundReservePlanValues values) =>
        HasReconciliationCutoff
        && (IsNewRevision(values)
            || values.Amount != Amount
            || values.AccountId != AccountId
            || values.CurrencyId != CurrencyId
            || !FundReservePlanSchedule.Occurrences(values.Frequency, values.StartDate, values.EndDate, TrackingStart, TrackingStart).Any());

    /// <summary>Occurrence dates within [<paramref name="from"/>, <paramref name="to"/>], ascending.</summary>
    public IEnumerable<DateOnly> OccurrencesBetween(DateOnly from, DateOnly to) =>
        FundReservePlanSchedule.Occurrences(Frequency, StartDate, EndDate, from, to);

    /// <summary>
    /// Own-field rules of a plan (ADR-0017 §14): amount &gt; 0, a known frequency, the end date only for Monthly and not
    /// earlier than the start date. Checked by the command before the account is resolved and again by the entity.
    /// </summary>
    public static void Validate(decimal amount, FundReservePlanFrequency frequency, DateOnly startDate, DateOnly? endDate)
    {
        if (amount <= 0m)
        {
            throw new FundAmountMustBePositiveException();
        }

        if (!Enum.IsDefined(frequency))
        {
            throw new FundReservePlanFrequencyInvalidException();
        }

        if (endDate is not { } end)
        {
            return;
        }

        if (frequency == FundReservePlanFrequency.Once)
        {
            throw new FundReservePlanEndDateNotAllowedException();
        }

        if (end < startDate)
        {
            throw new FundReservePlanEndDateBeforeStartException();
        }
    }
}

/// <summary>Editable values of a reserve plan (also the old/new snapshot in its events, for the audit).</summary>
public sealed record FundReservePlanValues(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    FundReservePlanFrequency Frequency,
    DateOnly StartDate,
    DateOnly? EndDate);

/// <summary>
/// Pure occurrence rule of a reserve plan (ADR-0017 §14). Monthly — the day of the start date in every month, clamped to the
/// month's last day; each month is counted from the start date, not from the previous occurrence (31 Jan → 28/29 Feb →
/// 31 Mar). This is the rule Planning uses for a monthly repetition by the day of the first occurrence
/// (Planning.Domain.RecurrenceRule.DayInMonth); the module boundary forbids a reference, so the one-line rule is repeated.
/// </summary>
public static class FundReservePlanSchedule
{
    public static IEnumerable<DateOnly> Occurrences(
        FundReservePlanFrequency frequency, DateOnly startDate, DateOnly? endDate, DateOnly from, DateOnly to)
    {
        var last = endDate is { } end && end < to ? end : to;
        if (from > last)
        {
            yield break;
        }

        if (frequency == FundReservePlanFrequency.Once)
        {
            if (startDate >= from && startDate <= to)
            {
                yield return startDate;
            }

            yield break;
        }

        // The first month that can hold an occurrence ≥ from (never before the start month).
        var index = Math.Max(0, MonthIndex(from) - MonthIndex(startDate));
        while (true)
        {
            var date = MonthlyOccurrence(startDate, index++);
            if (date > last)
            {
                yield break;
            }

            if (date >= from)
            {
                yield return date;
            }
        }
    }

    /// <summary>The occurrence <paramref name="monthsAfterStart"/> months after the start month.</summary>
    public static DateOnly MonthlyOccurrence(DateOnly startDate, int monthsAfterStart)
    {
        var monthIndex = MonthIndex(startDate) + monthsAfterStart;
        var year = monthIndex / 12;
        var month = monthIndex % 12 + 1;
        return new DateOnly(year, month, Math.Min(startDate.Day, DateTime.DaysInMonth(year, month)));
    }

    private static int MonthIndex(DateOnly date) => date.Year * 12 + date.Month - 1;
}

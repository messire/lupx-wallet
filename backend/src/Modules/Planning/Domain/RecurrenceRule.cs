namespace LupexWallet.Planning.Domain;

/// <summary>
/// Repetition rule of a planned transaction (ADR-0010 §6): frequency, interval N and an optional end —
/// until a date (inclusive) or after K occurrences. Day of week/year comes from the first occurrence date.
/// For Monthly the day of month is <see cref="DayOfMonth"/> when set (ADR-0010 §6), otherwise the day of the
/// first occurrence date; a missing day of month is clamped to the month's last day (see OccurrenceSchedule).
/// </summary>
public sealed record RecurrenceRule
{
    public const int MaxInterval = 1000;
    public const int MaxDayOfMonth = 31;

    public RecurrenceFrequency Frequency { get; }
    public int Interval { get; }

    /// <summary>Last date (inclusive) an occurrence may fall on; null — no end date.</summary>
    public DateOnly? Until { get; }

    /// <summary>Total number of occurrences including the first one; null — no limit.</summary>
    public int? Count { get; }

    /// <summary>
    /// Monthly only: day of month 1–31 of every occurrence; a day missing in a month falls on its last day,
    /// so 31 means «the last day of every month». Null — the day of the first occurrence date.
    /// </summary>
    public int? DayOfMonth { get; }

    private RecurrenceRule(RecurrenceFrequency frequency, int interval, DateOnly? until, int? count, int? dayOfMonth)
    {
        Frequency = frequency;
        Interval = interval;
        Until = until;
        Count = count;
        DayOfMonth = dayOfMonth;
    }

    public static RecurrenceRule Create(
        RecurrenceFrequency frequency, int interval, DateOnly? until, int? count, int? dayOfMonth = null)
    {
        if (!Enum.IsDefined(frequency))
        {
            throw new RecurrenceRuleInvalidException("Неизвестная частота повторения.");
        }

        if (interval < 1 || interval > MaxInterval)
        {
            throw new RecurrenceRuleInvalidException($"Интервал повторения должен быть от 1 до {MaxInterval}.");
        }

        if (until is not null && count is not null)
        {
            throw new RecurrenceRuleInvalidException("Укажите окончание повторения либо датой, либо числом повторов, но не обоими.");
        }

        if (count is < 1)
        {
            throw new RecurrenceRuleInvalidException("Число повторов должно быть не меньше 1.");
        }

        if (dayOfMonth is not null && frequency != RecurrenceFrequency.Monthly)
        {
            throw new RecurrenceRuleInvalidException("Число месяца задаётся только для ежемесячного повторения.");
        }

        if (dayOfMonth is < 1 or > MaxDayOfMonth)
        {
            throw new RecurrenceRuleInvalidException($"Число месяца должно быть от 1 до {MaxDayOfMonth}.");
        }

        return new RecurrenceRule(frequency, interval, until, count, dayOfMonth);
    }

    /// <summary>The day <paramref name="dayOfMonth"/> in the given month, clamped to the month's last day.</summary>
    public static DateOnly DayInMonth(int year, int month, int dayOfMonth) =>
        new(year, month, Math.Min(dayOfMonth, DateTime.DaysInMonth(year, month)));

    /// <summary>Whether <paramref name="date"/> falls on the rule's day of month (always true without one).</summary>
    public bool MatchesDayOfMonth(DateOnly date) =>
        DayOfMonth is not { } day || DayInMonth(date.Year, date.Month, day) == date;
}

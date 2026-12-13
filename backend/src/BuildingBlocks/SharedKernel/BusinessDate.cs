namespace LupexWallet.SharedKernel;

/// <summary>
/// ADR-0020 §1: the single business date of the application. Every financial date (operation validation, schedules,
/// budgets, spending plans, reports, financial dates inside background jobs) is «today» in the user's IANA time zone,
/// not «today in UTC». UTC timestamps (audit, CreatedAt/UpdatedAt) and the physical launch schedule of background jobs
/// stay UTC. Read-only port; the Host implements it over the ReferenceData user settings and <see cref="TimeProvider"/>.
/// </summary>
public interface IBusinessDateProvider
{
    /// <summary>One reading of the clock: the instant, the zone and the business date of that instant.</summary>
    Task<BusinessDateContext> GetAsync(CancellationToken cancellationToken);
}

/// <param name="Today">The business date: the calendar date of <paramref name="UtcNow"/> in <paramref name="TimeZoneId"/>.</param>
/// <param name="UtcNow">The instant the reading was taken (UTC) — for timestamps written together with the date.</param>
/// <param name="TimeZoneId">IANA id of the zone the date is computed in.</param>
public sealed record BusinessDateContext(DateOnly Today, DateTimeOffset UtcNow, string TimeZoneId);

/// <summary>Pure business-calendar helpers (ADR-0020 §1). No clock, no I/O: unit-testable with fixed instants.</summary>
public static class BusinessCalendar
{
    /// <summary>The zone of a database that has never had a choice made (the R0 migration value, shown as such).</summary>
    public const string DefaultTimeZoneId = "UTC";

    /// <summary>Calendar date of <paramref name="instant"/> in <paramref name="zone"/> (DST-aware).</summary>
    public static DateOnly ToBusinessDate(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    /// <summary>
    /// Resolves an IANA zone id (e.g. <c>Europe/Belgrade</c>, <c>UTC</c>). Windows ids and unknown ids are rejected:
    /// the stored value must mean the same zone on every platform and in the browser.
    /// </summary>
    public static bool TryFindIanaTimeZone(string? timeZoneId, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > 64 || timeZoneId != timeZoneId.Trim())
        {
            return false;
        }

        if (timeZoneId == DefaultTimeZoneId)
        {
            return true;
        }

        try
        {
            var found = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            if (!found.HasIanaId)
            {
                return false;
            }

            zone = found;
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    /// <summary>The Monday of the ISO week containing <paramref name="date"/>.</summary>
    public static DateOnly StartOfIsoWeek(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>The first day of the month containing <paramref name="date"/>.</summary>
    public static DateOnly StartOfMonth(DateOnly date) => new(date.Year, date.Month, 1);
}

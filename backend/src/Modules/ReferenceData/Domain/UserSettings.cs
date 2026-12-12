using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>
/// ADR-0020 §1: user settings — a singleton row of reference_data.user_settings with a fixed key. Holds the IANA time
/// zone that defines the business date of the whole application. The R0 migration creates the row with UTC and
/// <see cref="IsTimeZoneDefault"/> = true (the UI shows that the zone was not chosen); a choice of the user — UTC
/// included — clears the flag. Changing the zone never rewrites stored DateOnly values or history.
/// </summary>
public sealed class UserSettings : AggregateRoot<Guid>
{
    /// <summary>The fixed key of the only row (CHECK constraint in the table).</summary>
    public static readonly Guid SingletonId = new("00000000-0000-0000-0000-000000000001");

    public string TimeZoneId { get; private set; } = BusinessCalendar.DefaultTimeZoneId;

    /// <summary>True while the zone is the migration value, not a choice of the user.</summary>
    public bool IsTimeZoneDefault { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private UserSettings()
    {
        // Только для EF Core.
    }

    /// <summary>The value of a database without the row (the migration inserts the same).</summary>
    public static UserSettings CreateDefault(DateTimeOffset now) => new()
    {
        Id = SingletonId,
        TimeZoneId = BusinessCalendar.DefaultTimeZoneId,
        IsTimeZoneDefault = true,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>Explicit choice of the zone. Same zone chosen again only confirms the default flag.</summary>
    public void ChangeTimeZone(string timeZoneId, DateTimeOffset now)
    {
        if (!BusinessCalendar.TryFindIanaTimeZone(timeZoneId, out _))
        {
            throw new InvalidTimeZoneIdException(timeZoneId);
        }

        if (TimeZoneId == timeZoneId && !IsTimeZoneDefault)
        {
            return;
        }

        TimeZoneId = timeZoneId;
        IsTimeZoneDefault = false;
        UpdatedAt = now;
        Raise(new UserSettingsUpdated(Id));
    }
}

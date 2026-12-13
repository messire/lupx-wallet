using FluentAssertions;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.SharedKernel;

/// <summary>ADR-0020 §1: the business date is the calendar date of an instant in the user's IANA zone (DST-aware).</summary>
public sealed class BusinessCalendarTests
{
    private static TimeZoneInfo Zone(string id)
    {
        BusinessCalendar.TryFindIanaTimeZone(id, out var zone).Should().BeTrue();
        return zone;
    }

    [Theory]
    // Europe/Belgrade winter (UTC+1): the local day starts at 23:00 UTC of the previous day.
    [InlineData("2026-12-12T22:59:59Z", "2026-12-12")]
    [InlineData("2026-12-12T23:00:00Z", "2026-12-13")]
    // New year / month boundary.
    [InlineData("2026-12-31T23:30:00Z", "2027-01-01")]
    [InlineData("2026-11-30T23:00:00Z", "2026-12-01")]
    // Spring DST (2026-03-29, 02:00 CET → 03:00 CEST): the 23-hour day.
    [InlineData("2026-03-28T22:59:59Z", "2026-03-28")]
    [InlineData("2026-03-28T23:00:00Z", "2026-03-29")]
    [InlineData("2026-03-29T01:30:00Z", "2026-03-29")]
    [InlineData("2026-03-29T21:59:59Z", "2026-03-29")]
    [InlineData("2026-03-29T22:00:00Z", "2026-03-30")]
    // Autumn DST (2026-10-25, 03:00 CEST → 02:00 CET): the 25-hour day.
    [InlineData("2026-10-24T21:59:59Z", "2026-10-24")]
    [InlineData("2026-10-24T22:00:00Z", "2026-10-25")]
    [InlineData("2026-10-25T00:30:00Z", "2026-10-25")]
    [InlineData("2026-10-25T22:59:59Z", "2026-10-25")]
    [InlineData("2026-10-25T23:00:00Z", "2026-10-26")]
    public void Belgrade_BusinessDate_FollowsLocalMidnightAndDst(string instant, string expected) =>
        BusinessCalendar.ToBusinessDate(DateTimeOffset.Parse(instant), Zone("Europe/Belgrade"))
            .Should().Be(DateOnly.Parse(expected));

    [Theory]
    [InlineData("2026-12-01T03:00:00Z", "America/New_York", "2026-11-30")]
    [InlineData("2026-12-12T23:30:00Z", "UTC", "2026-12-12")]
    [InlineData("2026-12-12T15:30:00Z", "Pacific/Kiritimati", "2026-12-13")]
    public void OtherZones_BusinessDate(string instant, string zoneId, string expected) =>
        BusinessCalendar.ToBusinessDate(DateTimeOffset.Parse(instant), Zone(zoneId)).Should().Be(DateOnly.Parse(expected));

    [Theory]
    [InlineData("UTC", true)]
    [InlineData("Europe/Belgrade", true)]
    [InlineData("America/New_York", true)]
    [InlineData("Central Europe Standard Time", false)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("", false)]
    [InlineData(" Europe/Belgrade", false)]
    [InlineData(null, false)]
    public void TryFindIanaTimeZone_AcceptsIanaIdsOnly(string? id, bool expected) =>
        BusinessCalendar.TryFindIanaTimeZone(id, out _).Should().Be(expected);

    [Theory]
    [InlineData("2026-12-14", "2026-12-14")] // Monday
    [InlineData("2026-12-20", "2026-12-14")] // Sunday belongs to the week that started on Monday
    [InlineData("2027-01-01", "2026-12-28")] // across the year
    public void StartOfIsoWeek_IsMonday(string date, string monday) =>
        BusinessCalendar.StartOfIsoWeek(DateOnly.Parse(date)).Should().Be(DateOnly.Parse(monday));

    [Fact]
    public void IsoWeek_And_Month_AreTakenFromTheBusinessDate_NotFromUtc()
    {
        // Sunday 2026-11-29 23:30 UTC is already Monday 2026-11-30 in Belgrade, and 30 Nov 23:30 UTC is 1 Dec.
        var monday = BusinessCalendar.ToBusinessDate(DateTimeOffset.Parse("2026-11-29T23:30:00Z"), Zone("Europe/Belgrade"));
        BusinessCalendar.StartOfIsoWeek(monday).Should().Be(new DateOnly(2026, 11, 30));

        var firstOfMonth = BusinessCalendar.ToBusinessDate(DateTimeOffset.Parse("2026-11-30T23:30:00Z"), Zone("Europe/Belgrade"));
        BusinessCalendar.StartOfMonth(firstOfMonth).Should().Be(new DateOnly(2026, 12, 1));
    }
}

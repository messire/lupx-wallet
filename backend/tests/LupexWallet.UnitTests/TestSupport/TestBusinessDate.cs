using LupexWallet.SharedKernel;

namespace LupexWallet.UnitTests;

/// <summary>
/// ADR-0020 §1: business-date port for unit tests. <see cref="Utc"/> reproduces the pre-R0 behaviour (today in UTC from the
/// system clock) for tests that are not about the zone; <see cref="At"/> fixes the instant and the zone.
/// </summary>
public sealed class TestBusinessDate(Func<DateTimeOffset> now, string timeZoneId) : IBusinessDateProvider
{
    public static TestBusinessDate Utc { get; } = new(() => DateTimeOffset.UtcNow, BusinessCalendar.DefaultTimeZoneId);

    public static DateOnly UtcToday => DateOnly.FromDateTime(DateTime.UtcNow);

    public static TestBusinessDate At(DateTimeOffset instant, string timeZoneId = BusinessCalendar.DefaultTimeZoneId) =>
        new(() => instant, timeZoneId);

    public Task<BusinessDateContext> GetAsync(CancellationToken cancellationToken)
    {
        if (!BusinessCalendar.TryFindIanaTimeZone(timeZoneId, out var zone))
        {
            throw new InvalidOperationException($"Unknown zone {timeZoneId}");
        }

        var instant = now();
        return Task.FromResult(new BusinessDateContext(BusinessCalendar.ToBusinessDate(instant, zone), instant, timeZoneId));
    }
}

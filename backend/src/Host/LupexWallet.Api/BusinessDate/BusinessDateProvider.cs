using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Api.BusinessDate;

/// <summary>
/// ADR-0020 §1: the SharedKernel business-date port. The zone comes from the ReferenceData port
/// (<see cref="IUserTimeZoneSource"/>, never from its tables), the instant from the application <see cref="TimeProvider"/>.
/// Scoped and read on every call: a zone changed by one request is used by the next one, and background jobs read it in
/// their own scope. A stored zone this platform does not know falls back to UTC (logged), the date is never guessed.
/// </summary>
public sealed class BusinessDateProvider(
    IUserTimeZoneSource timeZoneSource,
    TimeProvider timeProvider,
    ILogger<BusinessDateProvider> logger) : IBusinessDateProvider
{
    public async Task<BusinessDateContext> GetAsync(CancellationToken cancellationToken)
    {
        var timeZoneId = await timeZoneSource.GetTimeZoneIdAsync(cancellationToken);
        if (!BusinessCalendar.TryFindIanaTimeZone(timeZoneId, out var zone))
        {
            logger.LogWarning("Часовой пояс {TimeZoneId} из настроек неизвестен на этой платформе — бизнес-дата считается в UTC.", timeZoneId);
            timeZoneId = BusinessCalendar.DefaultTimeZoneId;
            zone = TimeZoneInfo.Utc;
        }

        var now = timeProvider.GetUtcNow();
        return new BusinessDateContext(BusinessCalendar.ToBusinessDate(now, zone), now, timeZoneId);
    }
}

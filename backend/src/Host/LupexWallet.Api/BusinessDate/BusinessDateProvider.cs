using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Api.BusinessDate;

/// <summary>
/// ADR-0020 §1: the SharedKernel business-date port. The zone comes from the ReferenceData port
/// (<see cref="IUserTimeZoneSource"/>, never from its tables), the instant from the application <see cref="TimeProvider"/>.
/// Scoped and resolved once per scope: every reader of one request (or one background-job pass) sees the same business
/// date, even when the request crosses midnight of the zone (a period chosen from one date and calculated from another
/// would be wholly past). A zone changed by one request is used by the next one; background jobs read it in their own scope. A stored zone this platform does not know falls back to UTC (logged), the date is never guessed.
/// </summary>
public sealed class BusinessDateProvider(
    IUserTimeZoneSource timeZoneSource,
    TimeProvider timeProvider,
    ILogger<BusinessDateProvider> logger) : IBusinessDateProvider
{
    private BusinessDateContext? resolved;

    public async Task<BusinessDateContext> GetAsync(CancellationToken cancellationToken) =>
        resolved ??= await ResolveAsync(cancellationToken);

    private async Task<BusinessDateContext> ResolveAsync(CancellationToken cancellationToken)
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

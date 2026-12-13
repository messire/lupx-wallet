using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

/// <summary>ADR-0020 §1: the zone of the user settings for the Host business-date port. Untracked read.</summary>
public sealed class UserTimeZoneSource(ReferenceDataDbContext dbContext) : IUserTimeZoneSource
{
    public async Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken)
    {
        var zone = await dbContext.UserSettings
            .AsNoTracking()
            .Where(x => x.Id == UserSettings.SingletonId)
            .Select(x => x.TimeZoneId)
            .FirstOrDefaultAsync(cancellationToken);
        return zone ?? BusinessCalendar.DefaultTimeZoneId;
    }
}

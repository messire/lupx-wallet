using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

public sealed class UserSettingsRepository(ReferenceDataDbContext dbContext) : IUserSettingsRepository
{
    public void Add(UserSettings settings) => dbContext.UserSettings.Add(settings);

    public Task<UserSettings?> GetAsync(CancellationToken cancellationToken) =>
        dbContext.UserSettings.FirstOrDefaultAsync(x => x.Id == UserSettings.SingletonId, cancellationToken);
}

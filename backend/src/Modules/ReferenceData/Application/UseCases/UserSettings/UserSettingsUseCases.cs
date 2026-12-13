using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.ReferenceData.Application;

/// <param name="TimeZoneIsDefault">The zone is the migration value (UTC), not chosen by the user.</param>
/// <param name="BusinessDate">Today in the zone at the moment of the request.</param>
public sealed record UserSettingsDto(string TimeZoneId, bool TimeZoneIsDefault, DateOnly BusinessDate, DateTimeOffset UpdatedAt);

public interface IUserSettingsRepository
{
    void Add(UserSettings settings);

    /// <summary>The singleton row, tracked; null when the table is empty.</summary>
    Task<UserSettings?> GetAsync(CancellationToken cancellationToken);
}

internal static class UserSettingsMapping
{
    public static UserSettingsDto ToDto(UserSettings settings, DateTimeOffset now)
    {
        // A zone stored on another platform and unknown here falls back to UTC, as the business-date port does.
        BusinessCalendar.TryFindIanaTimeZone(settings.TimeZoneId, out var zone);
        return new UserSettingsDto(
            settings.TimeZoneId, settings.IsTimeZoneDefault, BusinessCalendar.ToBusinessDate(now, zone), settings.UpdatedAt);
    }
}

// ---- ADR-0020 §1: настройки пользователя ----
public sealed record GetUserSettingsQuery : IRequest<UserSettingsDto>;

public sealed class GetUserSettingsQueryHandler(IUserSettingsRepository repository, TimeProvider timeProvider)
    : IRequestHandler<GetUserSettingsQuery, UserSettingsDto>
{
    public async Task<UserSettingsDto> Handle(GetUserSettingsQuery request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var settings = await repository.GetAsync(cancellationToken) ?? UserSettings.CreateDefault(now);
        return UserSettingsMapping.ToDto(settings, now);
    }
}

/// <summary>Explicit choice of the IANA time zone. Stored DateOnly values and history are not touched.</summary>
public sealed record UpdateUserSettingsCommand(string? TimeZoneId) : IRequest<UserSettingsDto>, ICommand<UserSettingsDto>;

public sealed class UpdateUserSettingsCommandHandler(
    IUserSettingsRepository repository,
    IReferenceDataUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IRequestHandler<UpdateUserSettingsCommand, UserSettingsDto>
{
    public async Task<UserSettingsDto> Handle(UpdateUserSettingsCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var settings = await repository.GetAsync(cancellationToken);
        if (settings is null)
        {
            settings = UserSettings.CreateDefault(now);
            repository.Add(settings);
        }

        if (request.TimeZoneId is not null)
        {
            settings.ChangeTimeZone(request.TimeZoneId, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return UserSettingsMapping.ToDto(settings, now);
    }
}

namespace LupexWallet.ReferenceData.Application;

/// <summary>
/// ADR-0020 §1: read-only port published by ReferenceData — the IANA time zone of the user settings. The Host
/// implements the SharedKernel business-date port over it, so nothing outside ReferenceData reads its tables.
/// Returns <see cref="LupexWallet.SharedKernel.BusinessCalendar.DefaultTimeZoneId"/> when the row is absent.
/// </summary>
public interface IUserTimeZoneSource
{
    Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken);
}

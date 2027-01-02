using LupexWallet.Funds.Domain;

namespace LupexWallet.Funds.Application;

/// <summary>
/// #160 (contract #159/#160): the rate of a forecast release — kind Current, from the one set of rates of a plan (a future date has
/// no rate, ADR-0004). Lets Reporting build the rates of <see cref="PaymentReleasePlanner"/> without the Funds domain.
/// </summary>
public static class ForecastReleaseRate
{
    public static ReleaseRate Current(decimal value, DateOnly? asOf) => new(value, ReleaseRateKind.Current, asOf);
}

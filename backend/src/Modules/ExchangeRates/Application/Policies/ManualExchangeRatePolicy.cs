using LupexWallet.SharedKernel;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>The stored pair of a manually entered rate: <paramref name="FromCurrencyId"/> → the primary currency.</summary>
public sealed record ManualRateLeg(CurrencyId FromCurrencyId, decimal Rate);

/// <summary>
/// #142 (ADR-0031): which stored rate a manually entered pair becomes. Rates are stored to the primary currency P only
/// (ADR-0004 §4) and every other pair is resolved through P (<see cref="ExchangeRateResolver"/>: from→to = from→P / to→P), so:
/// <list type="bullet">
/// <item>from → P is stored as entered;</item>
/// <item>P → to is stored as its inverse, to → P = 1 / rate;</item>
/// <item>from → to (neither is P): the known leg decides — with to → P known, from → P = rate × (to → P); otherwise with
/// from → P known, to → P = (from → P) / rate; with neither known the pair cannot be stored (null).</item>
/// </list>
/// Pure, no I/O.
/// </summary>
public static class ManualExchangeRatePolicy
{
    public static ManualRateLeg? Resolve(
        CurrencyId from, CurrencyId to, decimal rate, CurrencyId primary, decimal? fromToPrimary, decimal? toToPrimary)
    {
        if (to == primary)
        {
            return new ManualRateLeg(from, rate);
        }

        if (from == primary)
        {
            return new ManualRateLeg(to, 1m / rate);
        }

        if (toToPrimary is { } toLeg)
        {
            return new ManualRateLeg(from, rate * toLeg);
        }

        return fromToPrimary is { } fromLeg ? new ManualRateLeg(to, fromLeg / rate) : null;
    }
}

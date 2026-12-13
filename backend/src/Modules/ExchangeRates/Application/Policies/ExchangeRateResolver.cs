using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>A resolved pair rate: units of "to" per 1 unit of "from".</summary>
/// <param name="RatesAsOfDate">Date the rate was fetched (latest) or the rate date (history); for a computed rate — the earlier of the two.</param>
/// <param name="IsCross">Not a stored direct quote: inverse or computed through the primary currency (ADR-0012 §5).</param>
public sealed record ResolvedExchangeRate(decimal Rate, DateOnly RatesAsOfDate, bool IsCross);

/// <summary>
/// Cross rates (ADR-0012 §5, ADR-0013 §6). Rates are stored to the primary currency P only (ADR-0004 §4), so every pair
/// is resolved through the CURRENT primary currency P (IWalletCurrencySet.GetPrimaryCurrencyIdAsync), deterministically:
/// rate(from→to) = rate(from→P) / rate(to→P), where rate(P→P) = 1 — so X→P is the stored quote itself, P→X is its
/// inverse; the date is the earlier of the two legs. Stored quotes to any other currency (left over from a former primary
/// currency until the next refresh removes them, ADR-0004 §9) are never used (review W3 R5). The same for the history,
/// with the closest stored rate on or before the date for each leg. No primary currency (no wallet) — no rate between
/// different currencies. Reads the database only (ADR-0004 §8).
/// </summary>
public sealed class ExchangeRateResolver(
    ILatestExchangeRateRepository latestRepository,
    IHistoricalExchangeRateRepository historicalRepository,
    IWalletCurrencySet walletCurrencySet,
    IBusinessDateProvider businessDateProvider)
{
    public async Task<ResolvedExchangeRate?> GetLatestAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return new ResolvedExchangeRate(1m, (await businessDateProvider.GetAsync(cancellationToken)).Today, IsCross: false);
        }

        if (await walletCurrencySet.GetPrimaryCurrencyIdAsync(cancellationToken) is not { } primary)
        {
            return null;
        }

        var fromLeg = from == primary ? null : await latestRepository.FindAsync(from, primary, cancellationToken);
        var toLeg = to == primary ? null : await latestRepository.FindAsync(to, primary, cancellationToken);

        return Combine(
            from == primary, fromLeg is null ? null : (fromLeg.Rate.Rate, DateOf(fromLeg.FetchedAt)),
            to == primary, toLeg is null ? null : (toLeg.Rate.Rate, DateOf(toLeg.FetchedAt)));
    }

    public async Task<ResolvedExchangeRate?> GetHistoricalAsync(
        CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return new ResolvedExchangeRate(1m, date, IsCross: false);
        }

        if (await walletCurrencySet.GetPrimaryCurrencyIdAsync(cancellationToken) is not { } primary)
        {
            return null;
        }

        var fromLeg = from == primary ? null : await historicalRepository.FindClosestBeforeAsync(from, primary, date, cancellationToken);
        var toLeg = to == primary ? null : await historicalRepository.FindClosestBeforeAsync(to, primary, date, cancellationToken);

        return Combine(
            from == primary, fromLeg is null ? null : (fromLeg.Rate.Rate, fromLeg.RateDate),
            to == primary, toLeg is null ? null : (toLeg.Rate.Rate, toLeg.RateDate));
    }

    /// <summary>
    /// <see cref="GetHistoricalAsync"/> for every date of [<paramref name="fromDate"/>; <paramref name="toDate"/>] in one pass
    /// (review W3 R3): per leg one query for the closest rate on or before <paramref name="fromDate"/> and one for the rows
    /// of the range, then the dates are walked in memory. A date without a rate is absent from the result.
    /// </summary>
    public async Task<IReadOnlyDictionary<DateOnly, ResolvedExchangeRate>> GetHistoricalRangeAsync(
        CurrencyId from, CurrencyId to, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var result = new Dictionary<DateOnly, ResolvedExchangeRate>();
        if (fromDate > toDate)
        {
            return result;
        }

        if (from == to)
        {
            for (var date = fromDate; date <= toDate; date = date.AddDays(1))
            {
                result[date] = new ResolvedExchangeRate(1m, date, IsCross: false);
            }

            return result;
        }

        if (await walletCurrencySet.GetPrimaryCurrencyIdAsync(cancellationToken) is not { } primary)
        {
            return result;
        }

        var fromLegs = from == primary ? null : await LegHistoryAsync(from, primary, fromDate, toDate, cancellationToken);
        var toLegs = to == primary ? null : await LegHistoryAsync(to, primary, fromDate, toDate, cancellationToken);

        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            var resolved = Combine(
                from == primary, fromLegs is null ? null : fromLegs[date.DayNumber - fromDate.DayNumber],
                to == primary, toLegs is null ? null : toLegs[date.DayNumber - fromDate.DayNumber]);
            if (resolved is not null)
            {
                result[date] = resolved;
            }
        }

        return result;
    }

    /// <summary>The closest stored rate of currency→primary on or before each date of the range (index = day offset).</summary>
    private async Task<(decimal Rate, DateOnly Date)?[]> LegHistoryAsync(
        CurrencyId currency, CurrencyId primary, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var seed = await historicalRepository.FindClosestBeforeAsync(currency, primary, fromDate, cancellationToken);
        var rows = await historicalRepository.ListRangeAsync(currency, primary, fromDate, toDate, cancellationToken);
        var byDate = rows.ToDictionary(r => r.RateDate, r => (r.Rate.Rate, r.RateDate));

        var legs = new (decimal Rate, DateOnly Date)?[toDate.DayNumber - fromDate.DayNumber + 1];
        (decimal Rate, DateOnly Date)? current = seed is null ? null : (seed.Rate.Rate, seed.RateDate);
        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            if (byDate.TryGetValue(date, out var row))
            {
                current = row;
            }

            legs[date.DayNumber - fromDate.DayNumber] = current;
        }

        return legs;
    }

    /// <summary>
    /// from→to through the primary currency P: X→P is the leg itself (a stored quote, not cross), P→X its inverse,
    /// otherwise leg(from) / leg(to) with the earlier date. null when a needed leg is missing.
    /// </summary>
    private static ResolvedExchangeRate? Combine(
        bool fromIsPrimary, (decimal Rate, DateOnly Date)? fromLeg, bool toIsPrimary, (decimal Rate, DateOnly Date)? toLeg)
    {
        if (toIsPrimary)
        {
            return fromLeg is { } direct ? new ResolvedExchangeRate(direct.Rate, direct.Date, IsCross: false) : null;
        }

        if (toLeg is not { } to)
        {
            return null;
        }

        if (fromIsPrimary)
        {
            return new ResolvedExchangeRate(1m / to.Rate, to.Date, IsCross: true);
        }

        return fromLeg is { } from
            ? new ResolvedExchangeRate(from.Rate / to.Rate, Min(from.Date, to.Date), IsCross: true)
            : null;
    }

    // Rates keep the dates of the provider (ADR-0020 §1): the UTC date of the fetch, not the business date.
    private static DateOnly DateOf(DateTimeOffset fetchedAt) => DateOnly.FromDateTime(fetchedAt.UtcDateTime);

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}

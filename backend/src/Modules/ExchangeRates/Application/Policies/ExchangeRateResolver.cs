using LupexWallet.SharedKernel;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>A resolved pair rate: units of "to" per 1 unit of "from".</summary>
/// <param name="RatesAsOfDate">Date the rate was fetched (latest) or the rate date (history); for a computed rate — the earlier of the two.</param>
/// <param name="IsCross">Not a stored direct quote: inverse or computed through the common target (primary) currency (ADR-0012 §5).</param>
public sealed record ResolvedExchangeRate(decimal Rate, DateOnly RatesAsOfDate, bool IsCross);

/// <summary>
/// Cross rates (ADR-0012 §5, ADR-0013 §6). Rates are stored to the primary currency P only (ADR-0004 §4), so a
/// pair without a stored quote is computed: rate(from→to) = rate(from→P) / rate(to→P), where rate(P→P) = 1
/// (so P→X is the inverse of X→P); the date is the earlier of the two. The same for the history, with the
/// closest stored rate on or before the date for each leg. Reads the database only (ADR-0004 §8).
/// </summary>
public sealed class ExchangeRateResolver(
    ILatestExchangeRateRepository latestRepository,
    IHistoricalExchangeRateRepository historicalRepository)
{
    public async Task<ResolvedExchangeRate?> GetLatestAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return new ResolvedExchangeRate(1m, Today(), IsCross: false);
        }

        var direct = await latestRepository.FindAsync(from, to, cancellationToken);
        if (direct is not null)
        {
            return new ResolvedExchangeRate(direct.Rate.Rate, DateOf(direct.FetchedAt), IsCross: false);
        }

        var quotes = await latestRepository.GetFromAsync([from, to], cancellationToken);
        var fromLegs = quotes.Where(q => q.FromCurrencyId == from).ToDictionary(q => q.ToCurrencyId);
        var toLegs = quotes.Where(q => q.FromCurrencyId == to).ToDictionary(q => q.ToCurrencyId);

        // Inverse: "from" is the common target (from = P), rate(P→P) = 1.
        if (toLegs.TryGetValue(from, out var inverse))
        {
            return new ResolvedExchangeRate(1m / inverse.Rate.Rate, DateOf(inverse.FetchedAt), IsCross: true);
        }

        // Cross through a common target currency (stored quotes all target the primary one).
        foreach (var (target, fromLeg) in fromLegs.OrderBy(kv => kv.Key.Value))
        {
            if (toLegs.TryGetValue(target, out var toLeg))
            {
                var date = Min(DateOf(fromLeg.FetchedAt), DateOf(toLeg.FetchedAt));
                return new ResolvedExchangeRate(fromLeg.Rate.Rate / toLeg.Rate.Rate, date, IsCross: true);
            }
        }

        return null;
    }

    public async Task<ResolvedExchangeRate?> GetHistoricalAsync(
        CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return new ResolvedExchangeRate(1m, date, IsCross: false);
        }

        var direct = await historicalRepository.FindClosestBeforeAsync(from, to, date, cancellationToken);
        if (direct is not null)
        {
            return new ResolvedExchangeRate(direct.Rate.Rate, direct.RateDate, IsCross: false);
        }

        var inverse = await historicalRepository.FindClosestBeforeAsync(to, from, date, cancellationToken);
        if (inverse is not null)
        {
            return new ResolvedExchangeRate(1m / inverse.Rate.Rate, inverse.RateDate, IsCross: true);
        }

        var fromTargets = await historicalRepository.GetTargetsAsync(from, cancellationToken);
        if (fromTargets.Count == 0)
        {
            return null;
        }

        var toTargets = await historicalRepository.GetTargetsAsync(to, cancellationToken);
        foreach (var target in fromTargets.Intersect(toTargets).OrderBy(id => id.Value))
        {
            var fromLeg = await historicalRepository.FindClosestBeforeAsync(from, target, date, cancellationToken);
            var toLeg = await historicalRepository.FindClosestBeforeAsync(to, target, date, cancellationToken);
            if (fromLeg is not null && toLeg is not null)
            {
                return new ResolvedExchangeRate(
                    fromLeg.Rate.Rate / toLeg.Rate.Rate, Min(fromLeg.RateDate, toLeg.RateDate), IsCross: true);
            }
        }

        return null;
    }

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);

    private static DateOnly DateOf(DateTimeOffset fetchedAt) => DateOnly.FromDateTime(fetchedAt.UtcDateTime);

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}

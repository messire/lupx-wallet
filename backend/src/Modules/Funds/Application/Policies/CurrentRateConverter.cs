using LupexWallet.ExchangeRates.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Converts amounts between currencies at the latest known rates (ADR-0012 М3, М8; open questions 9, 11: reserves and
/// spendings are converted into the fund currency when read, never stored converted), cross rates through the primary
/// currency included (ExchangeRates, ADR-0013 §6). One lookup per currency pair per request. A missing rate is never
/// replaced by 1:1 (ADR-0004 §9): the amount is left out and its currency reported. Not thread-safe — one per request.
/// </summary>
public sealed class CurrentRateConverter(IExchangeRateLookup exchangeRateLookup, IBusinessDateProvider businessDateProvider)
{
    private readonly Dictionary<(CurrencyId From, CurrencyId To), (decimal Rate, DateOnly Date)?> _rates = [];

    /// <summary>Latest known rate from → to (units of <paramref name="to"/> per one unit of <paramref name="from"/>), or null.</summary>
    public async Task<(decimal Rate, DateOnly Date)?> RateAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return (1m, (await businessDateProvider.GetAsync(cancellationToken)).Today);
        }

        if (!_rates.TryGetValue((from, to), out var rate))
        {
            rate = await exchangeRateLookup.GetLatestRateWithDateAsync(from, to, cancellationToken);
            _rates[(from, to)] = rate;
        }

        return rate;
    }

    /// <summary>Starts a conversion into <paramref name="targetCurrencyId"/> that collects applied rate dates and missing currencies.</summary>
    public ConversionScope Into(CurrencyId targetCurrencyId) => new(this, targetCurrencyId);

    public sealed class ConversionScope(CurrentRateConverter converter, CurrencyId targetCurrencyId)
    {
        private readonly HashSet<CurrencyId> _missing = [];
        private DateOnly? _ratesAsOfDate;

        public CurrencyId TargetCurrencyId => targetCurrencyId;

        /// <summary>The earliest date of the applied rates of other currencies; null when no conversion was needed.</summary>
        public DateOnly? RatesAsOfDate => _ratesAsOfDate;

        /// <summary>Currencies of the amounts left out of the totals (no rate).</summary>
        public IReadOnlyList<CurrencyId> MissingCurrencyIds => _missing.OrderBy(c => c.Value).ToList();

        /// <summary>
        /// The amount in the target currency, or null without a rate. With <paramref name="countsInTotals"/> the applied
        /// rate date and a missing currency are recorded (the amount goes into the totals); otherwise only converted.
        /// </summary>
        public async Task<decimal?> ConvertAsync(
            decimal amount, CurrencyId currencyId, CancellationToken cancellationToken, bool countsInTotals = true)
        {
            if (currencyId == targetCurrencyId)
            {
                return amount;
            }

            var rate = await converter.RateAsync(currencyId, targetCurrencyId, cancellationToken);
            if (rate is not { } applied)
            {
                if (countsInTotals)
                {
                    _missing.Add(currencyId);
                }

                return null;
            }

            if (countsInTotals)
            {
                _ratesAsOfDate = _ratesAsOfDate is { } date && date <= applied.Date ? date : applied.Date;
            }

            return amount * applied.Rate;
        }
    }
}

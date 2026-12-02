using LupexWallet.SharedKernel;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>
/// Public read-only contract of the ExchangeRates module for Reporting. Reads the database only —
/// no call to the rate service while data is being read (ADR-0004, §8).
/// </summary>
public interface IExchangeRateLookup
{
    /// <summary>Latest known rate for the pair (UC-08/UC-10). Same currency → 1. null if the pair was never requested.</summary>
    Task<decimal?> GetRateAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken);

    /// <summary>
    /// Latest known rate with the date it was fetched from the rate service (ADR-0010 §7: the rate date
    /// is shown with forecasts and summaries). Same currency → (1, today). null if the pair was never requested.
    /// </summary>
    Task<(decimal Rate, DateOnly RatesAsOfDate)?> GetLatestRateWithDateAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken);

    /// <summary>
    /// Rate as of a date (UC-21) from the loaded history: the rate of that date, or the closest
    /// earlier one when the date has none (weekend, holiday) — <c>RatesAsOfDate</c> carries the
    /// date actually applied. Same currency → (1, date). null when the history holds nothing
    /// on or before the date (not loaded yet, ADR-0004, §9).
    /// </summary>
    Task<(decimal Rate, DateOnly RatesAsOfDate)?> GetHistoricalRateAsync(
        CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken);

    /// <summary>
    /// <see cref="GetHistoricalRateAsync"/> for every date of [<paramref name="fromDate"/>; <paramref name="toDate"/>],
    /// loaded with a fixed number of queries whatever the length of the range (charts, review W3 R3). A date without a
    /// rate is absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>> GetHistoricalRatesAsync(
        CurrencyId from, CurrencyId to, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken);
}

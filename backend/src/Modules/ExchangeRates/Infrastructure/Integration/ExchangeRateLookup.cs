using LupexWallet.ExchangeRates.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.ExchangeRates.Infrastructure;

/// <summary>
/// Implementation of the public IExchangeRateLookup contract (Reporting, Budgeting, Funds, Operations,
/// BalanceHistory). Reads the database only: it neither calls the rate service nor writes anything (ADR-0004,
/// §8). History is filled by the background load (BackfillExchangeRateHistoryCommand, §9). Pairs without a
/// stored quote get a cross rate through the current primary currency (ExchangeRateResolver, ADR-0013 §6).
/// </summary>
public sealed class ExchangeRateLookup(
    ILatestExchangeRateRepository latestRepository,
    IHistoricalExchangeRateRepository historicalRepository,
    IWalletCurrencySet walletCurrencySet,
    IBusinessDateProvider businessDateProvider,
    ExchangeRateRequestCache cache) : IExchangeRateLookup
{
    private readonly ExchangeRateResolver _resolver = new(latestRepository, historicalRepository, walletCurrencySet, businessDateProvider, cache);

    public async Task<decimal?> GetRateAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken) =>
        (await _resolver.GetLatestAsync(from, to, cancellationToken))?.Rate;

    public async Task<(decimal Rate, DateOnly RatesAsOfDate)?> GetLatestRateWithDateAsync(
        CurrencyId from, CurrencyId to, CancellationToken cancellationToken) =>
        await _resolver.GetLatestAsync(from, to, cancellationToken) is { } resolved
            ? (resolved.Rate, resolved.RatesAsOfDate)
            : null;

    public async Task<(decimal Rate, DateOnly RatesAsOfDate)?> GetHistoricalRateAsync(
        CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken) =>
        await _resolver.GetHistoricalAsync(from, to, date, cancellationToken) is { } resolved
            ? (resolved.Rate, resolved.RatesAsOfDate)
            : null;

    public async Task<IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>> GetHistoricalRatesAsync(
        CurrencyId from, CurrencyId to, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken) =>
        (await _resolver.GetHistoricalRangeAsync(from, to, fromDate, toDate, cancellationToken))
            .ToDictionary(kv => kv.Key, kv => (kv.Value.Rate, kv.Value.RatesAsOfDate));
}

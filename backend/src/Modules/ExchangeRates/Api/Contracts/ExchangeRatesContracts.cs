namespace LupexWallet.ExchangeRates.Api;

// DTO по контракту docs/api/openapi.yaml (схемы ExchangeRateQuote, LatestExchangeRates).

public sealed record ExchangeRateQuoteResponse(Guid FromCurrencyId, Guid ToCurrencyId, string Rate);

/// <summary>Schema ExchangeRatePair (ADR-0012 §5).</summary>
public sealed record ExchangeRatePairResponse(
    Guid FromCurrencyId, Guid ToCurrencyId, string Rate, DateOnly RatesAsOfDate, string Source, bool IsCross);

public sealed record LatestExchangeRatesResponse(DateTimeOffset? LastSuccessfulUpdate, IReadOnlyList<ExchangeRateQuoteResponse> Rates);

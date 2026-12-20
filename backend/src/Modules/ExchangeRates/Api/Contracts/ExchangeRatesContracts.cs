namespace LupexWallet.ExchangeRates.Api;

// DTO по контракту docs/api/openapi.yaml (схемы ExchangeRateQuote, LatestExchangeRates).

public sealed record ExchangeRateQuoteResponse(Guid FromCurrencyId, Guid ToCurrencyId, string Rate)
{
    /// <summary>#142 (ADR-0031): the rate was entered by the user.</summary>
    public bool IsManual { get; init; }
}

/// <summary>Schema ManualExchangeRateRequest (#142, ADR-0031): units of «to» per 1 unit of «from»; date null — the latest rate.</summary>
public sealed record ManualExchangeRateRequest(Guid? FromCurrencyId, Guid? ToCurrencyId, string? Rate, DateOnly? Date);

/// <summary>Schema ManualExchangeRate: the pair as entered and the stored pair (to the primary currency) it became.</summary>
public sealed record ManualExchangeRateResponse(
    Guid FromCurrencyId, Guid ToCurrencyId, string Rate, DateOnly? Date, ExchangeRateQuoteResponse Stored);

/// <summary>Schema ExchangeRatePair (ADR-0012 §5).</summary>
public sealed record ExchangeRatePairResponse(
    Guid FromCurrencyId, Guid ToCurrencyId, string Rate, DateOnly RatesAsOfDate, string Source, bool IsCross);

public sealed record LatestExchangeRatesResponse(DateTimeOffset? LastSuccessfulUpdate, IReadOnlyList<ExchangeRateQuoteResponse> Rates);

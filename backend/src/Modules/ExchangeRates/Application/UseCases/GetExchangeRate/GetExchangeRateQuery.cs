using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>Schema ExchangeRatePair (docs/api/openapi.yaml).</summary>
public sealed record ExchangeRatePairDto(
    Guid FromCurrencyId, Guid ToCurrencyId, decimal Rate, DateOnly RatesAsOfDate, string Source, bool IsCross);

/// <summary>
/// GET /exchange-rates/rate?from=&amp;to= (ADR-0012 §3, §5; ADR-0013 §6): the latest known rate of a pair, a cross
/// rate through the current primary currency when there is no stored quote. Reads the database only (ADR-0004 §8).
/// null — no rate for the pair (404).
/// </summary>
public sealed record GetExchangeRateQuery(Guid FromCurrencyId, Guid ToCurrencyId)
    : IRequest<ExchangeRatePairDto?>, IQuery<ExchangeRatePairDto?>;

public sealed class GetExchangeRateQueryHandler(
    ILatestExchangeRateRepository latestRepository,
    IHistoricalExchangeRateRepository historicalRepository,
    IWalletCurrencySet walletCurrencySet,
    IBusinessDateProvider businessDateProvider,
    ExchangeRateRequestCache cache) : IRequestHandler<GetExchangeRateQuery, ExchangeRatePairDto?>
{
    /// <summary>The only rate source (ADR-0004); rates of every pair, cross ones included, come from it.</summary>
    public const string Source = "Frankfurter";

    public async Task<ExchangeRatePairDto?> Handle(GetExchangeRateQuery request, CancellationToken cancellationToken)
    {
        var resolved = await new ExchangeRateResolver(latestRepository, historicalRepository, walletCurrencySet, businessDateProvider, cache).GetLatestAsync(
            new CurrencyId(request.FromCurrencyId), new CurrencyId(request.ToCurrencyId), cancellationToken);

        return resolved is null
            ? null
            : new ExchangeRatePairDto(
                request.FromCurrencyId, request.ToCurrencyId, resolved.Rate, resolved.RatesAsOfDate, Source, resolved.IsCross);
    }
}

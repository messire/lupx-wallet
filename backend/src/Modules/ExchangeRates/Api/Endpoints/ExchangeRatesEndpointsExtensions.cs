using System.Globalization;
using LupexWallet.ExchangeRates.Application;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.ExchangeRates.Api;

/// <summary>
/// HTTP endpoints of the ExchangeRates module (docs/api/openapi.yaml, tag ExchangeRates) —
/// called from Host/Program.cs inside the /api/v1 group, already protected by RequireAuthorization().
/// </summary>
public static class ExchangeRatesEndpointsExtensions
{
    public static IEndpointRouteBuilder MapExchangeRatesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/exchange-rates").WithTags("ExchangeRates");

        group.MapGet("/latest", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var dto = await sender.Send(new GetLatestExchangeRatesQuery(), cancellationToken);
                return Results.Ok(ToResponse(dto));
            })
            .WithName("getLatestExchangeRates");

        // ADR-0012 §3, §5: rate of a pair, a cross rate through the primary currency if not stored directly.
        group.MapGet("/rate", async (Guid? from, Guid? to, ISender sender, CancellationToken cancellationToken) =>
            {
                if (from is not { } fromId || to is not { } toId)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Exchange rate validation failed",
                        detail: "Параметры from и to обязательны.",
                        type: "https://lupexwallet/errors/exchange-rate-validation-error");
                }

                var dto = await sender.Send(new GetExchangeRateQuery(fromId, toId), cancellationToken);
                return dto is null
                    ? Results.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Exchange rate not found",
                        detail: "Курса этой пары нет: валюта не поддерживается источником или курсы ещё не загружены.",
                        type: "https://lupexwallet/errors/exchange-rate-not-found")
                    : Results.Ok(new ExchangeRatePairResponse(
                        dto.FromCurrencyId,
                        dto.ToCurrencyId,
                        dto.Rate.ToString(CultureInfo.InvariantCulture),
                        dto.RatesAsOfDate,
                        dto.Source,
                        dto.IsCross));
            })
            .WithName("getExchangeRate");

        group.MapPost("/refresh", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.Send(new RefreshExchangeRatesCommand(IsManualTrigger: true), cancellationToken);
                var response = ToResponse(result);

                // openapi.yaml: 502 при недоступности Frankfurter, тело — те же
                // LatestExchangeRates (прежние курсы, lastSuccessfulUpdate не изменился).
                return result.HadFailures
                    ? Results.Json(response, statusCode: StatusCodes.Status502BadGateway)
                    : Results.Ok(response);
            })
            .WithName("refreshExchangeRates");

        return app;
    }

    private static LatestExchangeRatesResponse ToResponse(LatestExchangeRatesDto dto) => new(
        dto.LastSuccessfulUpdate,
        dto.Rates.Select(ToResponse).ToList());

    private static LatestExchangeRatesResponse ToResponse(RefreshExchangeRatesResult result) => new(
        result.LastSuccessfulUpdate,
        result.Rates.Select(ToResponse).ToList());

    private static ExchangeRateQuoteResponse ToResponse(ExchangeRateQuoteDto dto) =>
        new(dto.FromCurrencyId, dto.ToCurrencyId, dto.Rate.ToString(CultureInfo.InvariantCulture));
}

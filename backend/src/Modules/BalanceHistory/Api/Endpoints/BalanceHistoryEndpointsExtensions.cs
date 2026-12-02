using System.Globalization;
using LupexWallet.BalanceHistory.Application;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.BalanceHistory.Api;

/// <summary>HTTP endpoints of the BalanceHistory module (docs/api/openapi.yaml, tag BalanceHistory).</summary>
public static class BalanceHistoryEndpointsExtensions
{
    public static IEndpointRouteBuilder MapBalanceHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/wallets/{walletId:guid}").WithTags("BalanceHistory");

        group.MapGet("/balance", async (
            Guid walletId, ISender sender, CancellationToken ct, [FromQuery] DateOnly? date = null, [FromQuery] Guid? accountId = null) =>
        {
            var dto = await sender.Send(new GetWalletBalanceQuery(walletId, date, accountId), ct);
            if (dto is null)
            {
                return Results.NotFound();
            }

            return dto.IsWalletBalance ? Results.Ok(ToWalletResponse(dto)) : Results.Ok(ToResponse(dto));
        }).WithName("getWalletBalance");

        group.MapGet("/balance-history", async (
            Guid walletId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, ISender sender, CancellationToken ct,
            [FromQuery] string? cursor = null, [FromQuery] int limit = 20, [FromQuery] Guid? accountId = null) =>
        {
            if (from > to)
            {
                return InvalidRange(from, to);
            }

            var page = await sender.Send(new ListWalletBalanceHistoryQuery(walletId, from, to, cursor, limit, accountId), ct);
            return page is null ? Results.NotFound() : Results.Ok(ToResponse(page));
        }).WithName("listWalletBalanceHistory");

        group.MapGet("/display-balance-history", async (
            Guid walletId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, ISender sender, CancellationToken ct,
            [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            if (from > to)
            {
                return InvalidRange(from, to);
            }

            var page = await sender.Send(new ListWalletDisplayBalanceHistoryQuery(walletId, from, to, cursor, limit), ct);
            return page is null ? Results.NotFound() : Results.Ok(ToResponse(page));
        }).WithName("listWalletDisplayBalanceHistory");

        return app;
    }

    private static IResult InvalidRange(DateOnly from, DateOnly to) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid date range",
            detail: $"'from' ({from:yyyy-MM-dd}) должен быть не позже 'to' ({to:yyyy-MM-dd}).",
            type: "https://lupexwallet/errors/balance-history-invalid-range");

    private static MoneyResponse ToMoney(decimal amount, Guid currencyId) =>
        new(amount.ToString(CultureInfo.InvariantCulture), currencyId);

    private static BalanceSnapshotResponse ToResponse(BalanceSnapshotDto dto) =>
        new(dto.WalletId, dto.AccountId, dto.Date, ToMoney(dto.BalanceAmount, dto.CurrencyId));

    private static WalletBalanceResponse ToWalletResponse(BalanceSnapshotDto dto) =>
        new(dto.WalletId, null, dto.Date, ToMoney(dto.BalanceAmount, dto.CurrencyId), dto.RatesAsOfDate, dto.ExcludedAccountIds ?? []);

    private static BalanceSnapshotPageResponse ToResponse(BalanceSnapshotPageDto page) =>
        new(page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));

    private static WalletDisplayBalancePointPageResponse ToResponse(WalletDisplayBalancePointPageDto page) =>
        new(
            page.WalletId,
            page.DisplayCurrencyId,
            page.Data.Select(p => new WalletDisplayBalancePointResponse(
                p.Date, ToMoney(p.BalanceAmount, page.DisplayCurrencyId), p.RatesAsOfDate, p.ExcludedAccountIds)).ToList(),
            new CursorPageMeta(page.NextCursor, page.HasMore));
}

using System.Globalization;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.Wallets.Api;

/// <summary>
/// HTTP endpoints of the Wallets module (docs/api/openapi.yaml, tag Wallets) — mapped from
/// Host/Program.cs inside the /api/v1 group, already protected by RequireAuthorization().
/// UC-01…UC-07 and the account endpoints (stage 2) are implemented here; balance/balance-history live in BalanceHistory (tag
/// BalanceHistory in openapi.yaml).
/// </summary>
public static class WalletsEndpointsExtensions
{
    public static IEndpointRouteBuilder MapWalletsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/wallets").WithTags("Wallets");

        group.MapGet("/", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] bool includeArchived = false,
                [FromQuery] string? cursor = null,
                [FromQuery] int limit = 20) =>
            {
                var result = await sender.Send(
                    new ListWalletsQuery(includeArchived, cursor, limit == 0 ? 20 : limit),
                    cancellationToken);

                return Results.Ok(ToResponse(result));
            })
            .WithName("listWallets");

        group.MapPost("/", async (
                [FromBody] WalletCreateRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var command = new CreateWalletCommand(
                        request.Name,
                        request.WalletTypeId,
                        request.CurrencyCode,
                        request.InitialBalanceAmount,
                        request.AccountingStartDate,
                        request.PurposeDescription,
                        request.IncludeInTotal ?? true,
                        request.DisplayOrder ?? 0,
                        request.Color,
                        request.Icon);

                    var dto = await sender.Send(command, cancellationToken);
                    var response = ToResponse(dto);
                    return Results.Created($"/api/v1/wallets/{response.Id}", response);
                }
                catch (WalletDomainException ex)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Wallet validation failed",
                        detail: ex.Message,
                        type: "https://lupexwallet/errors/wallet-validation-error");
                }
            })
            .WithName("createWallet");

        group.MapGet("/{walletId:guid}", async (Guid walletId, ISender sender, CancellationToken cancellationToken) =>
            {
                var dto = await sender.Send(new GetWalletQuery(walletId), cancellationToken);
                return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
            })
            .WithName("getWallet");

        group.MapPatch("/{walletId:guid}", async (
                Guid walletId,
                [FromBody] WalletUpdateRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var command = new UpdateWalletCommand(
                        walletId,
                        request.Name,
                        request.WalletTypeId,
                        request.PurposeDescription,
                        request.IncludeInTotal,
                        request.DisplayOrder,
                        request.Color,
                        request.Icon,
                        request.DisplayCurrencyId);

                    var dto = await sender.Send(command, cancellationToken);
                    return Results.Ok(ToResponse(dto));
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (WalletDomainException ex)
                {
                    return ValidationProblem(ex);
                }
            })
            .WithName("updateWallet");

        group.MapPost("/{walletId:guid}/archive", async (Guid walletId, ISender sender, CancellationToken cancellationToken) =>
            {
                try
                {
                    var dto = await sender.Send(new ArchiveWalletCommand(walletId), cancellationToken);
                    return Results.Ok(ToResponse(dto));
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (WalletHasActiveReservationsException ex)
                {
                    return ReservationsConflictProblem(ex);
                }
                catch (CannotArchivePrimaryWalletException ex)
                {
                    return ConflictProblem(ex);
                }
            })
            .WithName("archiveWallet");

        group.MapPost("/{walletId:guid}/set-primary", async (Guid walletId, ISender sender, CancellationToken cancellationToken) =>
            {
                try
                {
                    var dto = await sender.Send(new SetPrimaryWalletCommand(walletId), cancellationToken);
                    return Results.Ok(ToResponse(dto));
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (CannotSetArchivedWalletAsPrimaryException ex)
                {
                    return ConflictProblem(ex);
                }
            })
            .WithName("setPrimaryWallet");

        group.MapPut("/{walletId:guid}/currency", async (
                Guid walletId,
                [FromBody] WalletChangeCurrencyRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var dto = await sender.Send(new ChangeWalletCurrencyCommand(walletId, request.CurrencyId), cancellationToken);
                    return Results.Ok(ToResponse(dto));
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (CurrencyReferenceNotFoundException ex)
                {
                    return ValidationProblem(ex);
                }
                catch (WalletHasActiveReservationsException ex)
                {
                    return ReservationsConflictProblem(ex);
                }
                catch (WalletHasSeveralAccountsException ex)
                {
                    return TypedConflictProblem(ex, "wallet-has-several-accounts", "Wallet has several accounts");
                }
                catch (WalletCurrencyChangeNotAllowedException ex)
                {
                    return ConflictProblem(ex);
                }
            })
            .WithName("changeWalletCurrency");

        group.MapDelete("/{walletId:guid}", async (Guid walletId, ISender sender, CancellationToken cancellationToken) =>
            {
                try
                {
                    await sender.Send(new DeleteWalletCommand(walletId), cancellationToken);
                    return Results.NoContent();
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (WalletHasActiveReservationsException ex)
                {
                    return ReservationsConflictProblem(ex);
                }
                catch (WalletDomainException ex) when (ex is WalletDeletionNotAllowedException or CannotDeletePrimaryWalletException)
                {
                    return ConflictProblem(ex);
                }
            })
            .WithName("deleteWallet");

        MapAccountEndpoints(group);

        return app;
    }

    /// <summary>Accounts of a wallet (ADR-0012 §1, М1, М16; К8; ADR-0013 §9).</summary>
    private static void MapAccountEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/{walletId:guid}/accounts", async (
                Guid walletId,
                [FromBody] AccountCreateRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var dto = await sender.Send(
                        new AddAccountCommand(walletId, request.CurrencyCode, request.InitialBalanceAmount, request.AccountingStartDate),
                        cancellationToken);
                    return Results.Created($"/api/v1/wallets/{walletId}", ToResponse(dto));
                }
                catch (WalletNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (AccountCurrencyExistsException ex)
                {
                    return TypedConflictProblem(ex, "account-currency-exists", "Account currency exists");
                }
                catch (CurrencyReferenceNotFoundException ex)
                {
                    return ValidationProblem(ex);
                }
            })
            .WithName("addAccount");

        group.MapDelete("/{walletId:guid}/accounts/{accountId:guid}", async (
                Guid walletId,
                Guid accountId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    await sender.Send(new DeleteAccountCommand(walletId, accountId), cancellationToken);
                    return Results.NoContent();
                }
                catch (WalletDomainException ex) when (ex is WalletNotFoundException or AccountNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (WalletDomainException ex) when (AccountConflictProblem(ex) is { } problem)
                {
                    return problem;
                }
            })
            .WithName("deleteAccount");

        group.MapPost("/{walletId:guid}/accounts/{accountId:guid}/archive", async (
                Guid walletId,
                Guid accountId,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var dto = await sender.Send(new ArchiveAccountCommand(walletId, accountId), cancellationToken);
                    return Results.Ok(ToResponse(dto));
                }
                catch (WalletDomainException ex) when (ex is WalletNotFoundException or AccountNotFoundException)
                {
                    return Results.NotFound();
                }
                catch (WalletDomainException ex) when (AccountConflictProblem(ex) is { } problem)
                {
                    return problem;
                }
            })
            .WithName("archiveAccount");
    }

    /// <summary>409 types of the account endpoints (docs/api/api-design.md, "Счета и мультивалютность").</summary>
    private static IResult? AccountConflictProblem(WalletDomainException ex) => ex switch
    {
        AccountHasHistoryException => TypedConflictProblem(ex, "account-has-history", "Account has history"),
        AccountIsLastException => TypedConflictProblem(ex, "account-is-last", "Account is the last one"),
        AccountHasReservationsException => TypedConflictProblem(ex, "account-has-reservations", "Account has fund reservations"),
        _ => null,
    };

    private static IResult TypedConflictProblem(WalletDomainException ex, string type, string title) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: title,
        detail: ex.Message,
        type: $"https://lupexwallet/errors/{type}");

    private static IResult ValidationProblem(WalletDomainException ex) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Wallet validation failed",
        detail: ex.Message,
        type: "https://lupexwallet/errors/wallet-validation-error");

    private static IResult ConflictProblem(WalletDomainException ex) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Wallet conflict",
        detail: ex.Message,
        type: "https://lupexwallet/errors/wallet-conflict");

    /// <summary>ADR-0010 §4: a separate type, so the client can offer to release the reserve.</summary>
    private static IResult ReservationsConflictProblem(WalletDomainException ex) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Wallet has fund reservations",
        detail: ex.Message,
        type: "https://lupexwallet/errors/wallet-has-reservations");

    private static WalletPageResponse ToResponse(WalletPageDto page) => new(
        page.Data.Select(ToResponse).ToList(),
        new CursorPageMeta(page.NextCursor, page.HasMore));

    private static WalletResponse ToResponse(WalletDto dto) => new(
        dto.Id,
        dto.Name,
        dto.WalletTypeId,
        dto.PurposeDescription,
        dto.CurrencyId,
        dto.DisplayCurrencyId,
        Money(dto.InitialBalanceAmount, dto.DisplayCurrencyId),
        dto.AccountingStartDate,
        Money(dto.CurrentBalanceAmount, dto.DisplayCurrencyId),
        dto.BalanceRatesAsOfDate,
        dto.ExcludedAccountIds,
        dto.Accounts.Select(ToResponse).ToList(),
        dto.IncludeInTotal,
        dto.IsPrimary,
        dto.IsArchived,
        dto.DisplayOrder,
        dto.Color,
        dto.Icon,
        dto.CreatedAt,
        dto.UpdatedAt);

    private static AccountResponse ToResponse(AccountDto dto) => new(
        dto.Id,
        dto.WalletId,
        dto.CurrencyId,
        Money(dto.InitialBalanceAmount, dto.CurrencyId),
        Money(dto.CurrentBalanceAmount, dto.CurrencyId),
        dto.AccountingStartDate,
        dto.HasHistory,
        dto.IsArchived,
        dto.CreatedAt);

    private static MoneyResponse Money(decimal amount, Guid currencyId) =>
        new(amount.ToString(CultureInfo.InvariantCulture), currencyId);
}

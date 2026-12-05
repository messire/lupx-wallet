using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.ReferenceData.Api;

/// <summary>
/// HTTP endpoints for the ReferenceData module (docs/api/openapi.yaml, tags WalletTypes,
/// OperationTypes, Currencies, OperationBehaviorKinds).
/// </summary>
public static class ReferenceDataEndpointsExtensions
{
    public static IEndpointRouteBuilder MapReferenceDataEndpoints(this IEndpointRouteBuilder app)
    {
        MapWalletTypes(app);
        MapOperationTypes(app);
        MapCurrencies(app);
        MapOperationBehaviorKinds(app);
        return app;
    }

    private static void MapWalletTypes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/wallet-types").WithTags("WalletTypes");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] bool includeInactive = false, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            var page = await sender.Send(new ListWalletTypesQuery(includeInactive, cursor, limit), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listWalletTypes");

        group.MapPost("/", async ([FromBody] ReferenceItemCreateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new CreateWalletTypeCommand(request.Name), ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/wallet-types/{response.Id}", response);
            }
            catch (ReferenceDataDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("createWalletType");

        group.MapPost("/{id:guid}/deactivate", async (Guid id, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new DeactivateWalletTypeCommand(id), ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
        }).WithName("deactivateWalletType");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.Send(new DeleteWalletTypeCommand(id), ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (ReferenceItemInUseException ex)
            {
                return ConflictProblem(ex);
            }
        }).WithName("deleteWalletType");
    }

    private static void MapOperationTypes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/operation-types").WithTags("OperationTypes");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] bool includeInactive = false, [FromQuery] string? behaviorKind = null,
            [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            OperationKind? behavior = null;
            if (behaviorKind is not null)
            {
                if (!OperationTypeBehaviors.TryParse(behaviorKind, out var parsed))
                {
                    return ValidationProblem(new OperationTypeBehaviorNotAllowedException(behaviorKind));
                }

                behavior = parsed;
            }

            var page = await sender.Send(new ListOperationTypesQuery(includeInactive, behavior, cursor, limit), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listOperationTypes");

        group.MapPost("/", async ([FromBody] OperationTypeCreateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                if (!OperationTypeBehaviors.TryParse(request.BehaviorKind, out var behavior))
                {
                    throw new OperationTypeBehaviorNotAllowedException(request.BehaviorKind);
                }

                var dto = await sender.Send(new CreateOperationTypeCommand(request.Name, behavior), ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/operation-types/{response.Id}", response);
            }
            catch (ReferenceDataDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("createOperationType");

        group.MapPost("/{id:guid}/deactivate", async (Guid id, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new DeactivateOperationTypeCommand(id), ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
        }).WithName("deactivateOperationType");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.Send(new DeleteOperationTypeCommand(id), ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (ReferenceItemInUseException ex)
            {
                return ConflictProblem(ex);
            }
        }).WithName("deleteOperationType");
    }

    private static void MapCurrencies(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/currencies").WithTags("Currencies");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            var page = await sender.Send(new ListCurrenciesQuery(cursor, limit), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listCurrencies");

        group.MapGet("/available", async (ISender sender, CancellationToken ct) =>
        {
            var items = await sender.Send(new ListAvailableCurrenciesQuery(), ct);
            return Results.Ok(items.Select(x => new AvailableCurrencyResponse(x.Code, x.Name, x.IsActive)));
        }).WithName("listAvailableCurrencies");

        group.MapPost("/", async ([FromBody] CurrencyCreateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new ActivateCurrencyCommand(request.Code), ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/currencies/{response.Id}", response);
            }
            catch (CurrencyCodeAlreadyExistsException ex)
            {
                return ConflictProblem(ex);
            }
            catch (ReferenceDataDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("createCurrency");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.Send(new DeleteCurrencyCommand(id), ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (ReferenceItemInUseException ex)
            {
                return ConflictProblem(ex);
            }
        }).WithName("deleteCurrency");
    }

    private static void MapOperationBehaviorKinds(IEndpointRouteBuilder app)
    {
        app.MapGet("/operation-behavior-kinds", async (ISender sender, CancellationToken ct) =>
        {
            var kinds = await sender.Send(new ListOperationBehaviorKindsQuery(), ct);
            return Results.Ok(kinds.Select(k => new OperationBehaviorKindResponse(k.Code.ToString(), k.Name)));
        }).WithTags("OperationBehaviorKinds").WithName("listOperationBehaviorKinds");
    }

    private static IResult ValidationProblem(ReferenceDataDomainException ex) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Reference data validation failed",
        detail: ex.Message,
        type: "https://lupexwallet/errors/reference-data-validation-error");

    private static IResult ConflictProblem(ReferenceDataDomainException ex) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Reference data conflict",
        detail: ex.Message,
        type: "https://lupexwallet/errors/reference-data-conflict");

    private static ReferenceItemResponse ToResponse(WalletTypeDto dto) => new(dto.Id, dto.Name, dto.IsActive);

    private static ReferenceItemPageResponse ToResponse(WalletTypePageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));

    private static OperationTypeResponse ToResponse(OperationTypeDto dto) => new(dto.Id, dto.Name, dto.BehaviorKind.ToString(), dto.IsActive);

    private static OperationTypePageResponse ToResponse(OperationTypePageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));

    private static CurrencyResponse ToResponse(CurrencyDto dto) => new(dto.Id, dto.Code, dto.Name);

    private static CurrencyPageResponse ToResponse(CurrencyPageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));
}

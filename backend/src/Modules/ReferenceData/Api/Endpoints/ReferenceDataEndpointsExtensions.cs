using System.Text.Json;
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
        MapUserSettings(app);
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
            if (!TryParseBehavior(behaviorKind, out var behavior))
            {
                return ValidationProblem(new OperationTypeBehaviorNotAllowedException(behaviorKind));
            }

            var page = await sender.Send(new ListOperationTypesQuery(includeInactive, behavior, cursor, limit), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listOperationTypes");

        // ADR-0018: the whole reference without pagination (roots first, grouped by parent, manual order).
        group.MapGet("/tree", async (
            ISender sender, CancellationToken ct,
            [FromQuery] string? behaviorKind = null, [FromQuery] bool includeInactive = false) =>
        {
            if (!TryParseBehavior(behaviorKind, out var behavior))
            {
                return ValidationProblem(new OperationTypeBehaviorNotAllowedException(behaviorKind));
            }

            var items = await sender.Send(new GetOperationTypeTreeQuery(includeInactive, behavior), ct);
            return Results.Ok(new OperationTypeTreeResponse(items.Select(ToResponse).ToList()));
        }).WithName("getOperationTypeTree");

        group.MapPost("/", async ([FromBody] OperationTypeCreateRequest request, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                if (!OperationTypeBehaviors.TryParse(request.BehaviorKind, out var behavior))
                {
                    throw new OperationTypeBehaviorNotAllowedException(request.BehaviorKind);
                }

                var dto = await sender.Send(
                    new CreateOperationTypeCommand(request.Name, behavior, request.ParentId, request.Icon, request.Color), ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/operation-types/{response.Id}", response);
            })).WithName("createOperationType");

        // PATCH { name?, icon?, color?, parentId? }: an absent field is unchanged, an explicit null clears icon/color;
        // parentId (null — the root) moves the branch to the end of the new parent in the same transaction (review #65 M4).
        group.MapPatch("/{id:guid}", async (Guid id, [FromBody] JsonElement body, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                if (body.ValueKind != JsonValueKind.Object)
                {
                    throw new OperationTypeAppearanceInvalidException("Тело запроса — объект { name?, icon?, color?, parentId? }.");
                }

                var (hasName, name) = ReadString(body, "name");
                if (hasName && name is null)
                {
                    throw new ReferenceItemNameRequiredException();
                }

                var (hasIcon, icon) = ReadString(body, "icon");
                var (hasColor, color) = ReadString(body, "color");
                var (hasParent, parentText) = ReadString(body, "parentId");
                Guid? parentId = null;
                if (parentText is not null)
                {
                    parentId = Guid.TryParse(parentText, out var parsed)
                        ? parsed
                        : throw new OperationTypeAppearanceInvalidException("Поле parentId должно быть UUID или null.");
                }

                var dto = await sender.Send(
                    new UpdateOperationTypeCommand(id, name, hasIcon, icon, hasColor, color, hasParent, parentId), ct);
                return Results.Ok(ToResponse(dto));
            })).WithName("updateOperationType");

        group.MapPost("/{id:guid}/move", async (Guid id, [FromBody] OperationTypeMoveRequest request, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var dto = await sender.Send(new MoveOperationTypeCommand(id, request.ParentId, request.Index), ct);
                return Results.Ok(ToResponse(dto));
            })).WithName("moveOperationType");

        group.MapGet("/{id:guid}/usage", async (Guid id, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var dto = await sender.Send(new GetOperationTypeUsageQuery(id), ct);
                return Results.Ok(new OperationTypeUsageResponse(
                    dto.OperationCount, dto.DeletedOperationCount, dto.PlanCount, dto.ActivePlanCount, dto.ChildCount,
                    dto.ActiveChildCount, ToResponse(dto.BudgetCategory)));
            })).WithName("getOperationTypeUsage");

        group.MapGet("/{id:guid}/archive-preview", async (Guid id, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var dto = await sender.Send(new GetOperationTypeArchivePreviewQuery(id), ct);
                return Results.Ok(new OperationTypeArchivePreviewResponse(
                    dto.Nodes.Select(n => new OperationTypeBranchNodeResponse(n.Id, n.Name, n.Path)).ToList(),
                    dto.ActivePlanCount,
                    dto.Plans.Select(p => new OperationTypePlanRefResponse(p.Id, p.Name)).ToList()));
            })).WithName("getOperationTypeArchivePreview");

        group.MapPost("/{id:guid}/archive", async (Guid id, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var archived = await sender.Send(new ArchiveOperationTypeCommand(id), ct);
                return Results.Ok(archived.Select(ToResponse).ToList());
            })).WithName("archiveOperationType");

        // Compatibility: the former deactivation, now archives the branch and returns the type itself.
        group.MapPost("/{id:guid}/deactivate", async (Guid id, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var dto = await sender.Send(new DeactivateOperationTypeCommand(id), ct);
                return Results.Ok(ToResponse(dto));
            })).WithName("deactivateOperationType");

        group.MapPost("/{id:guid}/restore", async (Guid id, [FromBody] OperationTypeRestoreRequest? request, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var restored = await sender.Send(new RestoreOperationTypeCommand(id, request?.IncludeDescendants ?? false), ct);
                return Results.Ok(restored.Select(ToResponse).ToList());
            })).WithName("restoreOperationType");

        group.MapGet("/{id:guid}/merge-preview", async (Guid id, [FromQuery] Guid? targetId, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                if (targetId is not { } target)
                {
                    throw new OperationTypeMergeTargetNotFoundException(Guid.Empty);
                }

                var dto = await sender.Send(new GetOperationTypeMergePreviewQuery(id, target), ct);
                return Results.Ok(new OperationTypeMergePreviewResponse(
                    ToResponse(dto.Source),
                    ToResponse(dto.Target),
                    dto.MovedChildren.Select(ToResponse).ToList(),
                    dto.OperationCount,
                    dto.DeletedOperationCount,
                    dto.PlanCount,
                    new OperationTypeMergeBudgetResponse(ToResponse(dto.Budget.SourceCategory), ToResponse(dto.Budget.TargetCategory), dto.Budget.Conflict),
                    dto.NameConflicts,
                    dto.CanMerge,
                    dto.BlockingReasons));
            })).WithName("getOperationTypeMergePreview");

        group.MapPost("/{id:guid}/merge", async (Guid id, [FromBody] OperationTypeMergeRequest request, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                var dto = await sender.Send(new MergeOperationTypeCommand(id, request.TargetId), ct);
                return Results.Ok(new OperationTypeMergeResponse(
                    ToResponse(dto.Target), ToResponse(dto.ArchivedSource), dto.MovedOperations, dto.MovedPlans, dto.MovedChildren));
            })).WithName("mergeOperationType");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
            await Handle(async () =>
            {
                await sender.Send(new DeleteOperationTypeCommand(id), ct);
                return Results.NoContent();
            })).WithName("deleteOperationType");
    }

    /// <summary>Common error mapping of the operation-type endpoints: 404 / 409 conflict / 400 validation.</summary>
    private static async Task<IResult> Handle(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (ReferenceDataConflictException ex)
        {
            return ConflictProblem(ex);
        }
        catch (ReferenceDataDomainException ex)
        {
            return ValidationProblem(ex);
        }
    }

    private static bool TryParseBehavior(string? code, out OperationKind? behavior)
    {
        behavior = null;
        if (code is null)
        {
            return true;
        }

        if (!OperationTypeBehaviors.TryParse(code, out var parsed))
        {
            return false;
        }

        behavior = parsed;
        return true;
    }

    /// <summary>(present, value) of a string property, matched case-insensitively; a non-string non-null value is invalid.</summary>
    private static (bool Present, string? Value) ReadString(JsonElement body, string name)
    {
        foreach (var property in body.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.Null => (true, null),
                    JsonValueKind.String => (true, property.Value.GetString()),
                    _ => throw new OperationTypeAppearanceInvalidException($"Поле {name} должно быть строкой или null."),
                };
            }
        }

        return (false, null);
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

    // ADR-0020 §1: user settings (IANA time zone of the business date).
    private static void MapUserSettings(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/settings").WithTags("Settings");

        group.MapGet("/", async (ISender sender, CancellationToken ct) =>
            Results.Ok(ToResponse(await sender.Send(new GetUserSettingsQuery(), ct))))
            .WithName("getUserSettings");

        group.MapPatch("/", async ([FromBody] UserSettingsUpdateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(ToResponse(await sender.Send(new UpdateUserSettingsCommand(request.TimeZoneId), ct)));
            }
            catch (ReferenceDataDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("updateUserSettings");
    }

    private static UserSettingsResponse ToResponse(UserSettingsDto dto) =>
        new(dto.TimeZoneId, dto.TimeZoneIsDefault, dto.BusinessDate, dto.UpdatedAt);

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

    private static OperationTypeResponse ToResponse(OperationTypeDto dto) =>
        new(dto.Id, dto.Name, dto.BehaviorKind.ToString(), dto.IsActive, dto.ParentId, dto.SortOrder, dto.Icon, dto.Color);

    private static OperationTypeBudgetCategoryResponse? ToResponse(OperationTypeBudgetCategory? category) =>
        category is null ? null : new OperationTypeBudgetCategoryResponse(category.Id, category.Name);

    private static OperationTypePageResponse ToResponse(OperationTypePageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));

    private static CurrencyResponse ToResponse(CurrencyDto dto) => new(dto.Id, dto.Code, dto.Name);

    private static CurrencyPageResponse ToResponse(CurrencyPageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));
}

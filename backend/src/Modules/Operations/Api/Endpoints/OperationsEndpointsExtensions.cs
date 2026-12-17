using System.Globalization;
using System.Text.Json;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.Operations.Api;

/// <summary>HTTP endpoints of the Operations module (docs/api/openapi.yaml, tags Operations, Transfers).</summary>
public static class OperationsEndpointsExtensions
{
    public static IEndpointRouteBuilder MapOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        MapOperations(app);
        MapTransfers(app);
        MapStatedBalances(app);
        return app;
    }

    private static void MapStatedBalances(IEndpointRouteBuilder app)
    {
        // The path without an account (/wallets/{walletId}/stated-balances/{date}) is removed (ADR-0014 §7).
        app.MapPut("/wallets/{walletId:guid}/accounts/{accountId:guid}/stated-balances/{date}", (
            Guid walletId, Guid accountId, DateOnly date, [FromBody] StatedBalanceRequest request, ISender sender, CancellationToken ct) =>
            SetStatedBalanceAsync(walletId, accountId, date, request, sender, ct))
            .WithTags("Operations").WithName("setAccountStatedBalance");
    }

    private static async Task<IResult> SetStatedBalanceAsync(
        Guid walletId, Guid accountId, DateOnly date, StatedBalanceRequest request, ISender sender, CancellationToken ct)
    {
        if (request.Amount is not { } amount)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Operation validation failed",
                detail: "Укажите баланс на конец дня.",
                type: OperationsProblemDetails.ValidationType);
        }

        try
        {
            var result = await sender.Send(new SetStatedBalanceCommand(walletId, accountId, date, amount), ct);
            var response = ToResponse(result.Operation);
            return result.Created
                ? Results.Created($"/api/v1/operations/{response.Id}", response)
                : Results.Ok(response);
        }
        catch (OperationsDomainException ex) when (ex is WalletReferenceNotFoundException or AccountReferenceNotFoundException)
        {
            return Results.NotFound();
        }
        catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
        {
            return ConflictProblem(ex);
        }
        catch (OperationsDomainException ex)
        {
            return ValidationProblem(ex);
        }
    }

    private static void MapOperations(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/operations").WithTags("Operations");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] Guid? walletId = null, [FromQuery] Guid? operationTypeId = null,
            [FromQuery] DateOnly? dateFrom = null, [FromQuery] DateOnly? dateTo = null,
            [FromQuery] string? cursor = null, [FromQuery] int limit = 20, [FromQuery] Guid? accountId = null,
            [FromQuery] string? kind = null, [FromQuery] bool includeTypeDescendants = false,
            [FromQuery] string? search = null) =>
        {
            OperationKind? kindFilter = null;
            if (kind is not null)
            {
                if (!TryParseName<OperationKind>(kind, out var parsed))
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Operation validation failed",
                        detail: "Неизвестный вид транзакции.",
                        type: OperationsProblemDetails.ValidationType);
                }

                kindFilter = parsed;
            }

            var page = await sender.Send(
                new ListOperationsQuery(
                    walletId, operationTypeId, dateFrom, dateTo, cursor, limit, accountId, kindFilter, includeTypeDescendants,
                    search), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listOperations");

        // Issue #130: descriptions already used in operations of the type, for autosuggest in the form.
        group.MapGet("/description-suggestions", async (
            ISender sender, CancellationToken ct,
            [FromQuery] Guid? operationTypeId = null, [FromQuery] string? query = null,
            [FromQuery] int limit = GetDescriptionSuggestionsQuery.DefaultLimit) =>
        {
            if (operationTypeId is not { } typeId)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Operation validation failed",
                    detail: "Укажите тип операции (operationTypeId).",
                    type: OperationsProblemDetails.ValidationType);
            }

            var data = await sender.Send(new GetDescriptionSuggestionsQuery(typeId, query, limit), ct);
            return Results.Ok(new DescriptionSuggestionsResponse(data));
        }).WithName("listOperationDescriptionSuggestions");

        group.MapPost("/", async ([FromBody] OperationCreateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var adjustmentMode = ParseAdjustmentMode(request.AdjustmentMode);
                var currencyId = request.CurrencyId ?? throw new CurrencyRequiredException();
                var command = new CreateOperationCommand(
                    request.WalletId, request.OperationTypeId, request.Amount, request.OperationDate,
                    adjustmentMode, currencyId, ToPartInputs(request.Parts), ParseDescription(request.Description).Value);
                var dto = await sender.Send(command, ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/operations/{response.Id}", response);
            }
            catch (OperationsDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("createOperation");

        group.MapPost("/expense-split", async ([FromBody] ExpenseSplitRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(
                    new ProposeExpenseSplitQuery(
                        request.WalletId, request.CurrencyId, request.Amount, request.OperationId, request.OperationDate),
                    ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (WalletReferenceNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("proposeExpenseSplit");

        group.MapGet("/{operationId:guid}", async (Guid operationId, ISender sender, CancellationToken ct) =>
        {
            var dto = await sender.Send(new GetOperationQuery(operationId), ct);
            return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
        }).WithName("getOperation");

        group.MapPatch("/{operationId:guid}", async (Guid operationId, [FromBody] OperationUpdateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                // A rejected mode travels with the command, so 404 and 409 (correction, deleted) win over this 400.
                var adjustmentMode = TryParseAdjustmentMode(request.AdjustmentMode, out var adjustmentModeError);
                var command = new UpdateOperationCommand(
                    operationId, request.WalletId, request.OperationTypeId, request.Amount, request.OperationDate,
                    adjustmentMode, adjustmentModeError, request.CurrencyId, ToPartInputs(request.Parts),
                    ParseDescription(request.Description));
                var dto = await sender.Send(command, ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
            {
                // A correction, a transfer, soft-deleted (restore first) or changed concurrently — same 409 as DELETE/restore.
                return ConflictProblem(ex, $"/api/v1/operations/{operationId}");
            }
            catch (OperationsDomainException ex)
            {
                return ValidationProblem(ex);
            }
        }).WithName("updateOperation");

        group.MapDelete("/{operationId:guid}", async (Guid operationId, ISender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.Send(new DeleteOperationCommand(operationId), ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
            {
                return ConflictProblem(ex, $"/api/v1/operations/{operationId}");
            }
        }).WithName("deleteOperation");

        group.MapPost("/{operationId:guid}/restore", async (Guid operationId, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new RestoreOperationCommand(operationId), ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
            {
                return ConflictProblem(ex, $"/api/v1/operations/{operationId}");
            }
        }).WithName("restoreOperation");
    }

    private static void MapTransfers(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/transfers").WithTags("Transfers");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] Guid? walletId = null, [FromQuery] string? cursor = null, [FromQuery] int limit = 20,
            [FromQuery] Guid? accountId = null) =>
        {
            var page = await sender.Send(new ListTransfersQuery(walletId, cursor, limit, accountId), ct);
            return Results.Ok(ToResponse(page));
        }).WithName("listTransfers");

        group.MapPost("/", async ([FromBody] TransferCreateRequest request, ISender sender, CancellationToken ct) =>
        {
            try
            {
                // Issue #130: a transfer has no description — a non-blank one is refused, never dropped silently.
                OperationDescription.NormalizeFor(OperationKind.Transfer, ParseDescription(request.Description).Value);
                var sourceAccountId = request.SourceAccountId
                    ?? throw new AccountRequiredException("Укажите счёт списания.");
                var amount = ParseTransferAmount(request.Amount, "сумма перевода (amount)")
                    ?? throw new TransferAmountInvalidException("Укажите сумму перевода (amount).");
                var targetAmount = ParseTransferAmount(request.TargetAmount, "сумма зачисления (targetAmount)");
                var command = new CreateTransferCommand(
                    sourceAccountId, request.TargetWalletId, amount, request.TransferDate,
                    request.TargetAccountId, request.TargetCurrencyId, targetAmount, ParseFee(request.Fee));
                var dto = await sender.Send(command, ct);
                var response = ToResponse(dto);
                return Results.Created($"/api/v1/transfers/{response.Id}", response);
            }
            catch (OperationsDomainException ex)
            {
                return ex is TransferSameAccountException
                    ? ConflictProblem(ex)
                    : ValidationProblem(ex);
            }
        }).WithName("createTransfer");

        group.MapGet("/{transferId:guid}", async (Guid transferId, ISender sender, CancellationToken ct) =>
        {
            var dto = await sender.Send(new GetTransferQuery(transferId), ct);
            return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
        }).WithName("getTransfer");

        group.MapDelete("/{transferId:guid}", async (Guid transferId, ISender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.Send(new DeleteTransferCommand(transferId), ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
            {
                return ConflictProblem(ex, $"/api/v1/transfers/{transferId}");
            }
        }).WithName("deleteTransfer");

        group.MapPost("/{transferId:guid}/restore", async (Guid transferId, ISender sender, CancellationToken ct) =>
        {
            try
            {
                var dto = await sender.Send(new RestoreTransferCommand(transferId), ct);
                return Results.Ok(ToResponse(dto));
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (OperationsDomainException ex) when (IsLifecycleConflict(ex))
            {
                return ConflictProblem(ex, $"/api/v1/transfers/{transferId}");
            }
        }).WithName("restoreTransfer");
    }

    private static bool IsLifecycleConflict(OperationsDomainException ex) => OperationsProblemDetails.IsLifecycleConflict(ex);

    /// <summary>
    /// The description field of a request (issue #130): absent — <see cref="DescriptionChange.Keep"/>; null — set to
    /// null; a string — set to it (normalized later); any other JSON value — 400 operation-description-invalid.
    /// </summary>
    private static DescriptionChange ParseDescription(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Undefined => DescriptionChange.Keep,
        JsonValueKind.Null => DescriptionChange.Set(null),
        JsonValueKind.String => DescriptionChange.Set(element.GetString()),
        _ => throw new OperationDescriptionInvalidException("Описание — строка (или null, чтобы очистить)."),
    };

    /// <summary>
    /// The fee of a new transfer (issue #120): absent, null or both fields empty — none; only one of the two — 400; the
    /// mode only by its name (numbers are refused); the value a plain decimal string or JSON number, parsed exactly from
    /// its raw text (no double, no rounding) — a value <see cref="decimal"/> cannot hold exactly is refused.
    /// </summary>
    private static TransferFeeInput? ParseFee(TransferFeeRequest? fee)
    {
        if (fee is null)
        {
            return null;
        }

        var hasMode = !string.IsNullOrWhiteSpace(fee.Mode);
        var value = fee.Value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } element ? element : (JsonElement?)null;
        if (!hasMode && value is null)
        {
            return null;
        }

        if (!hasMode || value is null)
        {
            throw new TransferFeeInvalidException("Укажите и способ, и размер комиссии.");
        }

        if (!TryParseName<TransferFeeMode>(fee.Mode!.Trim(), out var mode))
        {
            throw new TransferFeeInvalidException("Неизвестный способ комиссии.");
        }

        var raw = value.Value.ValueKind switch
        {
            JsonValueKind.String => value.Value.GetString(),
            JsonValueKind.Number => value.Value.GetRawText(),
            _ => null,
        };
        if (!ExactDecimal.TryParse(raw, out var parsed))
        {
            throw new TransferFeeInvalidException("Неверный размер комиссии: нужно десятичное число без потери знаков.");
        }

        return new TransferFeeInput(mode, parsed);
    }

    /// <summary>
    /// An amount of a new transfer (review #120 R2): absent or null — null; a decimal string or a JSON number (an exponent
    /// is accepted, as the decimal binding did before), parsed exactly from its raw text — a value <see cref="decimal"/>
    /// cannot hold without losing a digit, or anything else, is answered with 400 operation-validation-error.
    /// </summary>
    private static decimal? ParseTransferAmount(JsonElement? element, string name)
    {
        if (element is not { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } value)
        {
            return null;
        }

        var raw = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return ExactDecimal.TryParse(raw, allowExponent: true, out var parsed)
            ? parsed
            : throw new TransferAmountInvalidException(
                $"Неверная {name}: нужно десятичное число, которое хранится без потери знаков (не более 28 знаков после точки и 29 значащих цифр).");
    }

    private static TransferFeeResponse? FeeResponse(TransferFeeMode? mode, decimal? value, decimal? amount, Guid currencyId) =>
        mode is { } feeMode && value is { } feeValue && amount is { } feeAmount
            ? new TransferFeeResponse(feeMode.ToString(), Format(feeValue), Money(feeAmount, currencyId))
            : null;

    /// <summary>
    /// Absolute is recognized before enum binding and answered with 400: the balance for a date is
    /// stated through a separate action (ADR-0003, §6).
    /// </summary>
    private static AdjustmentMode? ParseAdjustmentMode(string? value)
    {
        var mode = TryParseAdjustmentMode(value, out var error);
        return error is null ? mode : throw error;
    }

    /// <summary>
    /// Only the names of <see cref="AdjustmentMode"/> are accepted (case-insensitive): numeric
    /// strings that <c>Enum.Parse</c> would map to a member or an undefined value are rejected.
    /// </summary>
    private static AdjustmentMode? TryParseAdjustmentMode(string? value, out OperationsDomainException? error)
    {
        error = null;
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (string.Equals(value, "Absolute", StringComparison.OrdinalIgnoreCase))
        {
            error = new AbsoluteAdjustmentNotSupportedException();
            return null;
        }

        if (TryParseName<AdjustmentMode>(value, out var mode))
        {
            return mode;
        }

        error = new AdjustmentModeUnknownException();
        return null;
    }

    /// <summary>Only the member names (case-insensitive): numeric strings, which <c>Enum.Parse</c> would accept, are refused.</summary>
    private static bool TryParseName<TEnum>(string value, out TEnum result)
        where TEnum : struct, Enum
    {
        foreach (var member in Enum.GetValues<TEnum>())
        {
            if (string.Equals(member.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                result = member;
                return true;
            }
        }

        result = default;
        return false;
    }

    private static IResult ValidationProblem(OperationsDomainException ex) => Results.Problem(OperationsProblemDetails.Validation(ex));

    private static IResult ConflictProblem(OperationsDomainException ex, string? instance = null) =>
        Results.Problem(OperationsProblemDetails.Conflict(ex, instance));

    private static IReadOnlyList<OperationPartInput>? ToPartInputs(IReadOnlyList<OperationPartRequest>? parts) =>
        parts?.Select(p => new OperationPartInput(new SharedKernel.AccountId(p.AccountId), p.Amount, p.CoveredAmount)).ToList();

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static MoneyResponse Money(decimal amount, Guid currencyId) => new(Format(amount), currencyId);

    private static OperationResponse ToResponse(OperationDto dto)
    {
        var target = dto.TransferTarget;
        return new OperationResponse(
            dto.Id,
            dto.Kind.ToString(),
            dto.WalletId,
            dto.AccountId,
            dto.OperationTypeId,
            Money(dto.Amount, dto.CurrencyId),
            dto.Postings.Select(p => new PostingResponse(
                p.Role.ToString(),
                p.WalletId,
                p.AccountId,
                Money(p.Amount, p.CurrencyId),
                p.CoveredAmount is { } covered ? Money(covered, dto.CurrencyId) : null,
                p.Rate is { } rate ? Format(rate) : null,
                p.IsManualRate)).ToList(),
            dto.OperationDate,
            dto.AdjustmentMode,
            dto.StatedBalanceAmount is { } stated ? Money(stated, dto.CurrencyId) : null,
            target is null
                ? null
                : TransferInfo(dto, target),
            dto.CreatedAt,
            dto.UpdatedAt,
            dto.IsDeleted,
            dto.DeletedAt,
            dto.Description);
    }

    private static OperationTransferInfoResponse TransferInfo(OperationDto dto, PostingDto target)
    {
        var rate = target.Rate ?? target.Amount / dto.Amount;
        return new OperationTransferInfoResponse(
            target.WalletId, target.AccountId, Money(target.Amount, target.CurrencyId), Format(rate), target.IsManualRate,
            FeeResponse(dto.FeeMode, dto.FeeValue, dto.FeeAmount, dto.CurrencyId),
            Money(dto.TransferAmount, dto.CurrencyId),
            Format(TransferDto.ConversionRateOf(target.Amount, dto.TransferAmount, dto.FeeAmount, rate)));
    }

    private static OperationPageResponse ToResponse(OperationPageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));

    private static ExpenseSplitProposalResponse ToResponse(ExpenseSplitProposalDto dto) => new(
        dto.WalletId,
        Money(dto.Amount, dto.CurrencyId),
        dto.Parts.Select(p => new ExpenseSplitProposalPartResponse(
            p.AccountId, p.CurrencyId, Money(p.Amount, p.CurrencyId), Money(p.CoveredAmount, dto.CurrencyId), Format(p.Rate),
            Money(p.Free, p.CurrencyId))).ToList(),
        Money(dto.UncoveredAmount, dto.CurrencyId),
        dto.AccountsWithoutRate,
        dto.RatesAsOfDate);

    private static TransferResponse ToResponse(TransferDto dto) => new(
        dto.Id, dto.SourceWalletId, dto.TargetWalletId, dto.SourceAccountId, dto.TargetAccountId,
        Money(dto.Amount, dto.CurrencyId), Money(dto.TargetAmount, dto.TargetCurrencyId), Format(dto.Rate), dto.IsManualRate,
        dto.TransferDate, dto.CreatedAt, dto.IsDeleted, dto.DeletedAt,
        FeeResponse(dto.FeeMode, dto.FeeValue, dto.FeeAmount, dto.CurrencyId),
        Money(dto.TransferAmount, dto.CurrencyId), Format(dto.ConversionRate));

    private static TransferPageResponse ToResponse(TransferPageDto page) => new(
        page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore));
}

using System.Globalization;
using System.Text.Json;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace LupexWallet.Funds.Api;

/// <summary>
/// HTTP endpoints of the Funds module (docs/api/openapi.yaml, tag Funds; ADR-0010 §4) — mapped
/// from Host/Program.cs inside the /api/v1 group protected by RequireAuthorization().
/// </summary>
public static class FundsEndpointsExtensions
{
    public static IEndpointRouteBuilder MapFundsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/funds").WithTags("Funds");

        group.MapGet("/", async (
                ISender sender,
                CancellationToken ct,
                [FromQuery] bool includeClosed = false,
                [FromQuery] string? cursor = null,
                [FromQuery] int limit = 20,
                [FromQuery] string? kind = null) =>
            {
                FundKind? only = null;
                if (kind is not null)
                {
                    if (!Enum.TryParse<FundKind>(kind, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed) || int.TryParse(kind, out _))
                    {
                        return Validation("Параметр kind — Goal, Debt или Unclassified.");
                    }

                    only = parsed;
                }

                var page = await sender.Send(new ListFundsQuery(includeClosed, cursor, limit) { Kind = only }, ct);
                return Results.Ok(new FundPageResponse(
                    page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore)));
            })
            .WithName("listFunds");

        group.MapPost("/", ([FromBody] FundCreateRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    if (request.TargetAmount is not { } target)
                    {
                        return Validation("Укажите целевую сумму фонда.");
                    }

                    var planning = new FundPlanningValues(request.TargetDate, request.Priority ?? 0);
                    if (!TryParseKind(request.Kind, out var kind))
                    {
                        return KindInvalid(request.Kind);
                    }

                    var dto = await sender.Send(
                        new CreateFundCommand(
                            request.Name ?? string.Empty, target, request.CurrencyId, request.CreditorName, request.StartDate, request.LinkedLoanId)
                        {
                            Planning = planning,
                            Kind = kind,
                        },
                        ct);
                    var response = ToResponse(dto);
                    return Results.Created($"/api/v1/funds/{response.Id}", response);
                }))
            .WithName("createFund");

        group.MapGet("/wallet-reservations", async (ISender sender, CancellationToken ct) =>
            {
                var items = await sender.Send(new ListWalletReservationsQuery(), ct);
                return Results.Ok(items.Select(ToResponse).ToList());
            })
            .WithName("listWalletReservations");

        group.MapGet("/wallet-reservations/{walletId:guid}", async (Guid walletId, ISender sender, CancellationToken ct) =>
            {
                var dto = await sender.Send(new GetWalletReservationQuery(walletId), ct);
                return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
            })
            .WithName("getWalletReservation");

        group.MapGet("/{fundId:guid}", async (Guid fundId, ISender sender, CancellationToken ct) =>
            {
                var dto = await sender.Send(new GetFundQuery(fundId), ct);
                return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
            })
            .WithName("getFund");

        // Critic M8: PATCH keeps what is absent — the body is read as JSON so that an absent field (unchanged) differs from an
        // explicit null (cleared) for targetDate, priority and creditorName (#125 DoD «без случайного обнуления»).
        group.MapPatch("/{fundId:guid}", (
                Guid fundId,
                [FromBody] JsonElement body,
                IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                ISender sender,
                CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    if (body.ValueKind != JsonValueKind.Object)
                    {
                        return Validation("Тело запроса — JSON-объект.");
                    }

                    FundUpdateRequest? request;
                    try
                    {
                        request = body.Deserialize<FundUpdateRequest>(json.Value.SerializerOptions);
                    }
                    catch (JsonException)
                    {
                        return Validation("Некорректное значение поля в теле запроса.");
                    }

                    if (request is null)
                    {
                        return Validation("Тело запроса — JSON-объект.");
                    }

                    var present = body.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (request.TargetAmount is not { } target)
                    {
                        return Validation("Укажите целевую сумму фонда.");
                    }

                    var planning = new FundPlanningValues(request.TargetDate, request.Priority ?? 0);
                    if (!TryParseKind(request.Kind, out var kind))
                    {
                        return KindInvalid(request.Kind);
                    }

                    var dto = await sender.Send(
                        new UpdateFundCommand(
                            fundId, request.Name ?? string.Empty, target, request.CurrencyId, request.CreditorName, request.StartDate,
                            request.LinkedLoanId)
                        {
                            Planning = planning,
                            Kind = kind,
                            Omitted = new FundUpdateOmissions(
                                TargetDate: !present.Contains("targetDate"),
                                Priority: !present.Contains("priority"),
                                CreditorName: !present.Contains("creditorName")),
                        },
                        ct);
                    return Results.Ok(ToResponse(dto));
                }))
            .WithName("updateFund");

        group.MapDelete("/{fundId:guid}", (Guid fundId, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    await sender.Send(new DeleteFundCommand(fundId), ct);
                    return Results.NoContent();
                }))
            .WithName("deleteFund");

        group.MapPost("/{fundId:guid}/close", (Guid fundId, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => Results.Ok(ToResponse(await sender.Send(new CloseFundCommand(fundId), ct)))))
            .WithName("closeFund");

        group.MapPost("/{fundId:guid}/reserve", (Guid fundId, [FromBody] FundAllocationRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => request switch
                {
                    // #161 (ADR-0032 §2): without an account the reserve is a position of the whole wallet in the chosen currency.
                    { AccountId: null, WalletId: null } => Validation("Укажите кошелёк или счёт."),
                    { AccountId: null, CurrencyId: null } => Validation("Укажите валюту резерва."),
                    { Amount: null } => Validation("Укажите сумму."),
                    _ => Results.Ok(ToResponse(await sender.Send(
                        new ReserveFundCommand(fundId, request.AccountId, request.Amount.Value, request.WalletId, request.CurrencyId), ct))),
                }))
            .WithName("reserveFund");

        group.MapPost("/{fundId:guid}/release", (Guid fundId, [FromBody] FundAllocationRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => request switch
                {
                    { AllocationId: null, AccountId: null } => Validation("Укажите позицию резерва или счёт."),
                    { Amount: null } => Validation("Укажите сумму."),
                    // #161 (ADR-0032 §4): the chosen position in its own currency; the account, if sent too, is not used.
                    { AllocationId: { } allocationId } => Results.Ok(ToResponse(await sender.Send(
                        new ReleaseFundCommand(fundId, request.AccountId ?? Guid.Empty, request.Amount.Value, allocationId), ct))),
                    _ => Results.Ok(ToResponse(await sender.Send(new ReleaseFundCommand(fundId, request.AccountId!.Value, request.Amount.Value), ct))),
                }))
            .WithName("releaseFund");

        group.MapPost("/{fundId:guid}/spendings", (Guid fundId, [FromBody] FundSpendingCreateRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    if (request is not { WalletId: { } walletId, OperationTypeId: { } typeId, Amount: { } amount, SpendingDate: { } date })
                    {
                        return Validation("Обязательные поля: walletId, operationTypeId, amount, spendingDate.");
                    }

                    if (request.Parts is { } parts && parts.Any(p => p is not { AccountId: not null, Amount: not null, CoveredAmount: not null }))
                    {
                        return Validation("Обязательные поля части: accountId, amount, coveredAmount.");
                    }

                    var dto = await sender.Send(
                        new RecordFundSpendingCommand(fundId, walletId, typeId, amount, date)
                        {
                            CurrencyId = request.CurrencyId,
                            ManualRate = request.ManualRate,
                            Parts = request.Parts?
                                .Select(p => new OperationPartInput(new AccountId(p.AccountId!.Value), p.Amount!.Value, p.CoveredAmount!.Value))
                                .ToList(),
                            Description = request.Description,
                        },
                        ct);
                    return Results.Created($"/api/v1/funds/{fundId}", ToResponse(dto));
                }))
            .WithName("recordFundSpending");

        return app;
    }

    /// <summary>#125: Goal or Debt (case-insensitive); omitted — null. Unclassified is a state, never a requested value.</summary>
    private static bool TryParseKind(string? value, out FundKind? kind)
    {
        kind = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, nameof(FundKind.Goal), StringComparison.OrdinalIgnoreCase))
        {
            kind = FundKind.Goal;
            return true;
        }

        if (string.Equals(trimmed, nameof(FundKind.Debt), StringComparison.OrdinalIgnoreCase))
        {
            kind = FundKind.Debt;
            return true;
        }

        return false;
    }

    private static IResult KindInvalid(string? value) =>
        Validation($"Недопустимое значение kind: '{value}' (ожидается Goal или Debt).");

    private static async Task<IResult> ExecuteAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (FundNotFoundException)
        {
            return Results.NotFound();
        }
        catch (Exception ex) when (FundsProblemDetails.TryCreate(ex) is { } problem)
        {
            return Results.Problem(problem);
        }
    }

    private static IResult Validation(string detail) => Results.Problem(FundsProblemDetails.Validation(detail));

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static MoneyResponse Money(decimal amount, Guid currencyId) => new(Format(amount), currencyId);

    private static FundResponse ToResponse(FundDto dto) => new(
        dto.Id,
        dto.Name,
        dto.CurrencyId,
        Money(dto.TargetAmount, dto.CurrencyId),
        Money(dto.ReservedAmount, dto.CurrencyId),
        Money(dto.SpentAmount, dto.CurrencyId),
        Format(dto.Progress),
        Money(dto.RemainingAmount, dto.CurrencyId),
        Money(dto.ToReserveAmount, dto.CurrencyId),
        Money(dto.DeficitAmount, dto.CurrencyId),
        dto.IsReached,
        dto.CreditorName,
        dto.StartDate,
        dto.LinkedLoanId,
        dto.Status.ToString(),
        dto.HasAllocationHistory,
        dto.HasSpendings,
        dto.Allocations
            .Select(a => new FundAllocationResponse(
                a.Id,
                a.WalletId,
                a.AccountId,
                Money(a.Amount, a.CurrencyId),
                a.ConvertedAmount is { } converted ? Money(converted, dto.CurrencyId) : null,
                Money(a.DeficitAmount, a.CurrencyId))
            {
                Coverage = a.Coverage
                    .Select(p => new FundAllocationCoverageResponse(p.AccountId, Money(p.Amount, p.CurrencyId), Money(p.PositionAmount, a.CurrencyId)))
                    .ToList(),
                MissingRates = a.MissingRates.Select(ToResponse).ToList(),
            })
            .ToList(),
        dto.Spendings
            .Select(x => new FundSpendingResponse(
                x.OperationId,
                x.WalletId,
                x.AccountId,
                Money(x.Amount, x.CurrencyId),
                x.ManualRate is { } rate ? Format(rate) : null,
                x.ConvertedAmount is { } converted ? Money(converted, dto.CurrencyId) : null,
                x.SpendingDate,
                x.IsCounted))
            .ToList(),
        dto.RatesAsOfDate,
        dto.MissingRateCurrencyIds,
        dto.CreatedAt,
        dto.UpdatedAt,
        dto.ClosedAt)
    {
        Covered = Money(dto.CoveredAmount, dto.CurrencyId),
        TargetDate = dto.TargetDate,
        Priority = dto.Priority,
        Kind = dto.Kind.ToString(),
        IsOverdue = dto.IsOverdue,
        InDebtQueue = dto.InDebtQueue,
    };

    private static WalletReservationResponse ToResponse(WalletReservationDto dto) => new(
        dto.WalletId,
        dto.CurrencyId,
        Money(dto.BalanceAmount, dto.CurrencyId),
        Money(dto.ReservedAmount, dto.CurrencyId),
        Money(dto.FreeAmount, dto.CurrencyId),
        Money(dto.DeficitAmount, dto.CurrencyId),
        dto.Accounts
            .Select(a => new AccountReservationResponse(
                a.AccountId,
                a.CurrencyId,
                a.IsArchived,
                Money(a.BalanceAmount, a.CurrencyId),
                Money(a.ReservedAmount, a.CurrencyId),
                Money(a.FreeAmount, a.CurrencyId),
                Money(a.DeficitAmount, a.CurrencyId)))
            .ToList(),
        dto.RatesAsOfDate,
        dto.ExcludedAccountIds)
    {
        GeneralDeficit = Money(dto.GeneralDeficitAmount, dto.CurrencyId),
        MissingRates = dto.MissingRates.Select(ToResponse).ToList(),
    };

    private static MissingRateResponse ToResponse(MissingRateDto dto) =>
        new(dto.FromCurrencyId, dto.ToCurrencyId, Money(dto.Amount, dto.FromCurrencyId));
}

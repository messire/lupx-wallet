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

                    if (ToPlanning(request.TargetDate, request.Priority, request.Strategy, request.Contribution) is not { } planning)
                    {
                        return StrategyInvalid(request.Strategy);
                    }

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
        // explicit null (cleared) for targetDate, priority, strategy, contribution and creditorName (#125 DoD «без случайного обнуления»).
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

                    if (ToPlanning(request.TargetDate, request.Priority, request.Strategy, request.Contribution) is not { } planning)
                    {
                        return StrategyInvalid(request.Strategy);
                    }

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
                                Strategy: !present.Contains("strategy"),
                                Contribution: !present.Contains("contribution"),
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
                    { AccountId: null } => Validation("Укажите счёт."),
                    { Amount: null } => Validation("Укажите сумму."),
                    _ => Results.Ok(ToResponse(await sender.Send(new ReserveFundCommand(fundId, request.AccountId.Value, request.Amount.Value), ct))),
                }))
            .WithName("reserveFund");

        group.MapPost("/{fundId:guid}/release", (Guid fundId, [FromBody] FundAllocationRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => request switch
                {
                    { AccountId: null } => Validation("Укажите счёт."),
                    { Amount: null } => Validation("Укажите сумму."),
                    _ => Results.Ok(ToResponse(await sender.Send(new ReleaseFundCommand(fundId, request.AccountId.Value, request.Amount.Value), ct))),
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

        MapReservePlans(group);
        MapContributions(group);
        return app;
    }

    /// <summary>Execution of the schedule occurrences (ADR-0020 §4, R3; openapi.yaml, /funds/{fundId}/contributions/*).</summary>
    private static void MapContributions(RouteGroupBuilder group)
    {
        group.MapGet("/contribution-executions", async (ISender sender, CancellationToken ct, [FromQuery] Guid? fundId = null) =>
            {
                var items = await sender.Send(new ListFundContributionExecutionsQuery(fundId), ct);
                return items is null ? Results.NotFound() : Results.Ok(items.Select(ToResponse).ToList());
            })
            .WithName("listFundContributionExecutions");

        group.MapPost("/{fundId:guid}/contributions/execute", (Guid fundId, [FromBody] FundContributionRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => ToKey(request) is not { } key || request.ExecutedAmount is not { } amount
                    ? Validation("Обязательные поля: scheduleId, revision, originalDate, executedAmount.")
                    : Results.Ok(ToResponse(await sender.Send(new ExecuteFundContributionCommand(fundId, key, amount), ct)))))
            .WithName("executeFundContribution");

        group.MapPost("/{fundId:guid}/contributions/reconcile", (Guid fundId, [FromBody] FundContributionRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => ToKey(request) is not { } key || request.ExecutedAmount is not { } amount
                    ? Validation("Обязательные поля: scheduleId, revision, originalDate, executedAmount.")
                    : Results.Ok(ToResponse(await sender.Send(new ReconcileFundContributionCommand(fundId, key, amount), ct)))))
            .WithName("reconcileFundContribution");

        group.MapPost("/{fundId:guid}/contributions/cancel-remainder", (Guid fundId, [FromBody] FundContributionRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => ToKey(request) is not { } key
                    ? Validation("Обязательные поля: scheduleId, revision, originalDate.")
                    : Results.Ok(ToResponse(await sender.Send(new CancelFundContributionRemainderCommand(fundId, key), ct)))))
            .WithName("cancelFundContributionRemainder");

        group.MapPost("/{fundId:guid}/contributions/restore-remainder", (Guid fundId, [FromBody] FundContributionRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () => ToKey(request) is not { } key
                    ? Validation("Обязательные поля: scheduleId, revision, originalDate.")
                    : Results.Ok(ToResponse(await sender.Send(new RestoreFundContributionRemainderCommand(fundId, key), ct)))))
            .WithName("restoreFundContributionRemainder");
    }

    private static FundContributionKeyInput? ToKey(FundContributionRequest request) =>
        request is { ScheduleId: { } scheduleId, Revision: { } revision, OriginalDate: { } date }
            ? new FundContributionKeyInput(scheduleId, revision, date)
            : null;

    /// <summary>R3 fields of a fund request; null — an unknown strategy name (400). Missing fields — defaults (Manual, 0).</summary>
    private static FundPlanningValues? ToPlanning(
        DateOnly? targetDate, int? priority, string? strategy, FundContributionSettingsRequest? contribution)
    {
        FundStrategy parsed = FundStrategy.Manual;
        if (!string.IsNullOrWhiteSpace(strategy)
            && !(char.IsLetter(strategy.Trim()[0]) && Enum.TryParse(strategy.Trim(), ignoreCase: true, out parsed) && Enum.IsDefined(parsed)))
        {
            return null;
        }

        return new FundPlanningValues(
            targetDate,
            priority ?? 0,
            parsed,
            contribution?.WalletId is { } walletId ? new WalletId(walletId) : null,
            contribution?.CurrencyId is { } currencyId ? new CurrencyId(currencyId) : null,
            contribution?.Day,
            contribution?.Amount,
            contribution?.StartDate);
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

    private static IResult StrategyInvalid(string? value) =>
        Validation($"Недопустимое значение strategy: '{value}' (ожидается Manual, Fixed, Deadline или Surplus).");

    private static FundContributionExecutionResponse ToResponse(FundContributionExecutionDto dto) => new(
        dto.Id,
        dto.FundId,
        dto.ScheduleId,
        dto.ScheduleKind.ToString(),
        dto.Revision,
        dto.OriginalDate,
        dto.AccountId,
        dto.PlannedAmount is { } planned ? Money(planned, dto.CurrencyId) : null,
        Money(dto.ExecutedAmount, dto.CurrencyId),
        Money(dto.OutstandingAmount, dto.CurrencyId),
        dto.Status.ToString(),
        dto.IsReconciliation,
        Money(dto.ReconciledAmount, dto.CurrencyId),
        dto.CreatedAt,
        dto.UpdatedAt);

    /// <summary>Reserve plans of a fund (ADR-0017 §14; openapi.yaml, /funds/{fundId}/reserve-plans).</summary>
    private static void MapReservePlans(RouteGroupBuilder group)
    {
        group.MapGet("/{fundId:guid}/reserve-plans", async (Guid fundId, ISender sender, CancellationToken ct) =>
            {
                var plans = await sender.Send(new ListFundReservePlansQuery(fundId), ct);
                return plans is null ? Results.NotFound() : Results.Ok(plans.Select(ToResponse).ToList());
            })
            .WithName("listFundReservePlans");

        group.MapPost("/{fundId:guid}/reserve-plans", (Guid fundId, [FromBody] FundReservePlanRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    if (ToInput(request) is not { } input)
                    {
                        return ReservePlanFieldsInvalid(request);
                    }

                    var response = ToResponse(await sender.Send(new CreateFundReservePlanCommand(fundId, input), ct));
                    return Results.Created($"/api/v1/funds/{fundId}/reserve-plans/{response.Id}", response);
                }))
            .WithName("createFundReservePlan");

        group.MapGet("/{fundId:guid}/reserve-plans/{reservePlanId:guid}", async (Guid fundId, Guid reservePlanId, ISender sender, CancellationToken ct) =>
            {
                var dto = await sender.Send(new GetFundReservePlanQuery(fundId, reservePlanId), ct);
                return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
            })
            .WithName("getFundReservePlan");

        group.MapPatch(
                "/{fundId:guid}/reserve-plans/{reservePlanId:guid}",
                (Guid fundId, Guid reservePlanId, [FromBody] FundReservePlanRequest request, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    if (ToInput(request) is not { } input)
                    {
                        return ReservePlanFieldsInvalid(request);
                    }

                    return Results.Ok(ToResponse(await sender.Send(new UpdateFundReservePlanCommand(fundId, reservePlanId, input), ct)));
                }))
            .WithName("updateFundReservePlan");

        group.MapDelete("/{fundId:guid}/reserve-plans/{reservePlanId:guid}", (Guid fundId, Guid reservePlanId, ISender sender, CancellationToken ct) =>
                ExecuteAsync(async () =>
                {
                    await sender.Send(new DeleteFundReservePlanCommand(fundId, reservePlanId), ct);
                    return Results.NoContent();
                }))
            .WithName("deleteFundReservePlan");
    }

    private static FundReservePlanInput? ToInput(FundReservePlanRequest request) =>
        request is { AccountId: { } accountId, Amount: { } amount, StartDate: { } startDate }
            && TryParseFrequency(request.Frequency) is { } frequency
            ? new FundReservePlanInput(accountId, amount, frequency, startDate, request.EndDate)
            : null;

    private static IResult ReservePlanFieldsInvalid(FundReservePlanRequest request) =>
        request is { AccountId: not null, Amount: not null, StartDate: not null } && !string.IsNullOrWhiteSpace(request.Frequency)
            ? Validation($"Недопустимое значение frequency: '{request.Frequency}' (ожидается Once или Monthly).")
            : Validation("Обязательные поля: accountId, amount, frequency, startDate.");

    /// <summary>Only member names, case-insensitive (as Planning parses its frequency): numbers such as "1" are rejected.</summary>
    private static FundReservePlanFrequency? TryParseFrequency(string? value) =>
        !string.IsNullOrWhiteSpace(value) && char.IsLetter(value.Trim()[0])
            && Enum.TryParse<FundReservePlanFrequency>(value.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;

    private static FundReservePlanResponse ToResponse(FundReservePlanDto dto) => new(
        dto.Id,
        dto.FundId,
        dto.AccountId,
        dto.WalletId,
        Money(dto.Amount, dto.CurrencyId),
        dto.Frequency.ToString(),
        dto.StartDate,
        dto.EndDate,
        dto.CreatedAt,
        dto.UpdatedAt)
    {
        Revision = dto.Revision,
        EffectiveFrom = dto.EffectiveFrom,
        TrackingStart = dto.TrackingStart,
    };

    /// <summary>Single mapping of Funds domain errors to ProblemDetails.</summary>
    private static async Task<IResult> ExecuteAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (ex is FundNotFoundException or FundReservePlanNotFoundException or FundContributionNotFoundException)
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
                a.WalletId,
                a.AccountId,
                Money(a.Amount, a.CurrencyId),
                a.ConvertedAmount is { } converted ? Money(converted, dto.CurrencyId) : null,
                Money(a.DeficitAmount, a.CurrencyId)))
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
        Strategy = dto.Strategy.ToString(),
        Contribution = dto.Contribution is { } c
            ? new FundContributionSettingsResponse(
                c.WalletId, c.CurrencyId, c.AccountId, c.Day, c.Amount is { } amount ? Money(amount, c.CurrencyId) : null, c.StartDate,
                c.Revision, c.EffectiveFrom)
            : null,
        NextContribution = dto.NextContribution is { } n
            ? new FundNextContributionResponse(
                n.ScheduleId, n.ScheduleKind.ToString(), n.Revision, n.OriginalDate, n.Date,
                n.Amount is { } next ? Money(next, n.CurrencyId) : null, n.Status.ToString())
            : null,
        ScheduleDeficit = dto.ScheduleDeficit is { } deficit && dto.Contribution is { } settings ? Money(deficit, settings.CurrencyId) : null,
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
        dto.ExcludedAccountIds);
}

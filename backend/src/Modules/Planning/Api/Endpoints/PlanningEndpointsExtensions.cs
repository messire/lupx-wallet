using System.Globalization;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.Planning.Api;

/// <summary>
/// HTTP endpoints of the Planning module (docs/api/openapi.yaml, tag Planning; ADR-0010 §6).
/// Errors: PlanningNotFoundException → 404, PlanningConflictException → 409, other PlanningDomainException → 400.
/// </summary>
public static class PlanningEndpointsExtensions
{
    public static IEndpointRouteBuilder MapPlanningEndpoints(this IEndpointRouteBuilder app)
    {
        MapPlannedTransactions(app);
        MapOccurrences(app);
        MapSpendingPlans(app);
        MapFinancialPlans(app);
        return app;
    }

    private static void MapPlannedTransactions(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/planned-transactions").WithTags("Planning");

        group.MapGet("/", (
            ISender sender, CancellationToken ct,
            [FromQuery] string? status = null, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) => Handle(async () =>
        {
            PlannedTransactionStatus? statusFilter = status is null ? null : ParseName<PlannedTransactionStatus>(status, "status");
            var page = await sender.Send(new ListPlannedTransactionsQuery(statusFilter, cursor, limit), ct);
            return Results.Ok(new PlannedTransactionPageResponse(
                page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore)));
        })).WithName("listPlannedTransactions");

        group.MapPost("/", ([FromBody] PlannedTransactionWriteRequest request, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var dto = await sender.Send(new CreatePlannedTransactionCommand(
                request.OperationTypeId, RequireAmount(request.Amount), request.CurrencyId, request.WalletId,
                request.Description, request.StartDate, ToInput(request.Recurrence)), ct);
            var response = ToResponse(dto);
            return Results.Created($"/api/v1/planned-transactions/{response.Id}", response);
        })).WithName("createPlannedTransaction");

        group.MapGet("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var dto = await sender.Send(new GetPlannedTransactionQuery(id), ct);
            return dto is null ? Results.NotFound() : Results.Ok(ToResponse(dto));
        })).WithName("getPlannedTransaction");

        group.MapPatch("/{id:guid}", (Guid id, [FromBody] PlannedTransactionWriteRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () =>
            {
                var dto = await sender.Send(new UpdatePlannedTransactionCommand(
                    id, request.OperationTypeId, RequireAmount(request.Amount), request.CurrencyId, request.WalletId,
                    request.Description, request.StartDate, ToInput(request.Recurrence)), ct);
                return Results.Ok(ToResponse(dto));
            })).WithName("updatePlannedTransaction");

        // R1b (ADR-0020 §2): explicit links of a planned expense to a loan (with its state) and to a fund goal.
        group.MapPut("/{id:guid}/loan-link", (Guid id, [FromBody] PlannedLoanLinkRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () =>
            {
                var loanId = request.LoanId ?? throw new PlanningRequestInvalidException("Укажите кредит.");
                var state = ParseName<LoanLinkState>(request.State, "state");
                return Results.Ok(ToResponse(await sender.Send(new SetPlannedLoanLinkCommand(id, loanId, state), ct)));
            })).WithName("setPlannedLoanLink");

        group.MapDelete("/{id:guid}/loan-link", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new RemovePlannedLoanLinkCommand(id), ct)))))
            .WithName("removePlannedLoanLink");

        group.MapPut("/{id:guid}/fund-link", (Guid id, [FromBody] PlannedFundLinkRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () =>
            {
                var fundId = request.FundId ?? throw new PlanningRequestInvalidException("Укажите фонд.");
                return Results.Ok(ToResponse(await sender.Send(new SetPlannedFundLinkCommand(id, fundId), ct)));
            })).WithName("setPlannedFundLink");

        group.MapDelete("/{id:guid}/fund-link", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new RemovePlannedFundLinkCommand(id), ct)))))
            .WithName("removePlannedFundLink");

        group.MapPost("/{id:guid}/finish", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new FinishPlannedTransactionCommand(id), ct)))))
            .WithName("finishPlannedTransaction");

        group.MapDelete("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var result = await sender.Send(new DeletePlannedTransactionCommand(id), ct);
            return result.FinishedPlan is { } finished ? Results.Ok(ToResponse(finished)) : Results.NoContent();
        })).WithName("deletePlannedTransaction");
    }

    private static void MapOccurrences(IEndpointRouteBuilder app)
    {
        app.MapGet("/planned-occurrences", (
            ISender sender, CancellationToken ct,
            [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, [FromQuery] Guid? plannedTransactionId = null) =>
            Handle(async () =>
            {
                if (from is not { } fromDate || to is not { } toDate)
                {
                    throw new PlannedOccurrenceRangeInvalidException("Укажите период: from и to.");
                }

                var list = await sender.Send(new ListPlannedOccurrencesQuery(fromDate, toDate, plannedTransactionId), ct);
                return Results.Ok(new PlannedOccurrenceListResponse(list.From, list.To, list.Data.Select(ToResponse).ToList()));
            })).WithTags("Planning").WithName("listPlannedOccurrences");

        var group = app.MapGroup("/planned-transactions/{id:guid}/occurrences/{date}").WithTags("Planning");

        group.MapPost("/skip", (Guid id, DateOnly date, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new SkipPlannedOccurrenceCommand(id, date), ct)))))
            .WithName("skipPlannedOccurrence");

        group.MapPost("/unskip", (Guid id, DateOnly date, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new UnskipPlannedOccurrenceCommand(id, date), ct)))))
            .WithName("unskipPlannedOccurrence");

        group.MapPost("/move", (Guid id, DateOnly date, [FromBody] PlannedOccurrenceMoveRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () =>
            {
                var newDate = request.Date ?? throw new PlanningRequestInvalidException("Укажите новую дату наступления.");
                return Results.Ok(ToResponse(await sender.Send(new MovePlannedOccurrenceCommand(id, date, newDate), ct)));
            })).WithName("movePlannedOccurrence");

        group.MapPut("/amount", (Guid id, DateOnly date, [FromBody] PlannedOccurrenceAmountRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () =>
                Results.Ok(ToResponse(await sender.Send(new ChangePlannedOccurrenceAmountCommand(id, date, request.Amount, request.ApplyToFollowing ?? false), ct)))))
            .WithName("changePlannedOccurrenceAmount");

        group.MapPost("/execute", (
            Guid id, DateOnly date,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PlannedOccurrenceExecuteRequest? request,
            ISender sender, CancellationToken ct) => Handle(async () =>
        {
            if (request?.Parts is { } parts && parts.Any(p => p is not { AccountId: not null, Amount: not null, CoveredAmount: not null }))
            {
                throw new PlanningRequestInvalidException("Обязательные поля части: accountId, amount, coveredAmount.");
            }

            var result = await sender.Send(
                new ExecutePlannedOccurrenceCommand(id, date, request?.WalletId, request?.Amount, request?.OperationDate)
                {
                    Parts = request?.Parts?
                        .Select(p => new OperationPartInput(new AccountId(p.AccountId!.Value), p.Amount!.Value, p.CoveredAmount!.Value))
                        .ToList(),
                    ManualRate = request?.ManualRate,
                },
                ct);
            return Results.Created(
                $"/api/v1/operations/{result.OperationId}",
                new PlannedOccurrenceExecutionResultResponse(ToResponse(result.Occurrence), result.OperationId));
        })).WithName("executePlannedOccurrence");
    }

    /// <summary>ADR-0019: CRUD of spending plans; the read model (pacing) is in Reporting.</summary>
    private static void MapSpendingPlans(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/spending-plans").WithTags("Planning");

        group.MapGet("/", (ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok((await sender.Send(new ListSpendingPlansQuery(), ct)).Select(ToResponse).ToList())))
            .WithName("listSpendingPlans");

        group.MapPost("/", ([FromBody] SpendingPlanCreateRequest request, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var currencyId = request.CurrencyId ?? throw new PlanningRequestInvalidException("Укажите валюту плана.");
            var dto = await sender.Send(new CreateSpendingPlanCommand(
                request.Name, currencyId, RequireAmount(request.Amount), request.StartDate, request.EndDate,
                request.WalletIds ?? [], request.OperationTypeIds ?? []), ct);
            var response = ToResponse(dto);
            return Results.Created($"/api/v1/spending-plans/{response.Id}", response);
        })).WithName("createSpendingPlan");

        group.MapGet("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var dto = await sender.Send(new GetSpendingPlanQuery(id), ct) ?? throw new SpendingPlanNotFoundException();
            return Results.Ok(ToResponse(dto));
        })).WithName("getSpendingPlan");

        group.MapPatch("/{id:guid}", (Guid id, [FromBody] SpendingPlanUpdateRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () => Results.Ok(ToResponse(await sender.Send(new UpdateSpendingPlanCommand(
                id, request.Name, request.CurrencyId, request.Amount, request.StartDate, request.EndDate,
                request.WalletIds, request.OperationTypeIds, request.ConfirmRecalculation ?? false), ct)))))
            .WithName("updateSpendingPlan");

        group.MapDelete("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            await sender.Send(new DeleteSpendingPlanCommand(id), ct);
            return Results.NoContent();
        })).WithName("deleteSpendingPlan");

        group.MapPost("/{id:guid}/finish", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new FinishSpendingPlanCommand(id), ct)))))
            .WithName("finishSpendingPlan");
    }

    // ---- Saved financial plans (ADR-0020 §5, R4) ----

    private static void MapFinancialPlans(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/financial-plans").WithTags("Planning");

        group.MapGet("/", (ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok((await sender.Send(new ListSavedFinancialPlansQuery(), ct)).Select(ToResponse).ToList())))
            .WithName("listSavedFinancialPlans");

        group.MapPost("/", ([FromBody] SavedFinancialPlanCreateRequest request, ISender sender, CancellationToken ct) => Handle(async () =>
        {
            var dto = await sender.Send(new CreateFinancialPlanCommand(
                request.Name,
                request.From ?? throw new PlanningRequestInvalidException("Укажите начало плана (from)."),
                request.To ?? throw new PlanningRequestInvalidException("Укажите конец плана (to)."),
                request.CurrencyId ?? throw new PlanningRequestInvalidException("Укажите валюту плана."),
                request.Scope is null ? FinancialPlanScope.SpendableIncluded : ParseName<FinancialPlanScope>(request.Scope, "scope")), ct);
            var response = ToResponse(dto);
            return Results.Created($"/api/v1/financial-plans/{response.Id}", response);
        })).WithName("createSavedFinancialPlan");

        group.MapGet("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new GetSavedFinancialPlanQuery(id), ct) ?? throw new FinancialPlanNotFoundException()))))
            .WithName("getSavedFinancialPlan");

        group.MapPatch("/{id:guid}", (Guid id, [FromBody] SavedFinancialPlanUpdateRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () => Results.Ok(ToResponse(await sender.Send(new UpdateFinancialPlanCommand(
                id, RequireVersion(request.Version), request.Name, request.From, request.To, request.CurrencyId,
                request.Scope is null ? null : ParseName<FinancialPlanScope>(request.Scope, "scope")), ct)))))
            .WithName("updateSavedFinancialPlan");

        group.MapDelete("/{id:guid}", (Guid id, ISender sender, CancellationToken ct, [FromQuery] int? version) => Handle(async () =>
        {
            await sender.Send(new DeleteFinancialPlanCommand(id, RequireVersion(version)), ct);
            return Results.NoContent();
        })).WithName("deleteSavedFinancialPlan");

        group.MapPut("/{id:guid}/template", (Guid id, [FromBody] SavedFinancialPlanEntriesRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () => Results.Ok(ToResponse(await sender.Send(new SetFinancialPlanTemplateCommand(
                id, RequireVersion(request.Version), ToEntries(request.Entries)), ct)))))
            .WithName("setSavedFinancialPlanTemplate");

        group.MapPut("/{id:guid}/months/{month}", (Guid id, string month, [FromBody] SavedFinancialPlanEntriesRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () => Results.Ok(ToResponse(await sender.Send(new SetFinancialPlanMonthCommand(
                id, RequireVersion(request.Version), ParseMonth(month), ToEntries(request.Entries)), ct)))))
            .WithName("setSavedFinancialPlanMonth");

        // #114 (ADR-0024 §2): activation and approval were removed; for one release the old paths answer 410 and change nothing.
        group.MapPost("/{id:guid}/activate", (Guid id) => Results.Problem(PlanningProblemDetails.TryCreate(new FinancialPlanWorkflowRemovedException())!))
            .WithName("activateSavedFinancialPlan");

        group.MapPost("/{id:guid}/archive", (Guid id, [FromBody] SavedFinancialPlanCommandRequest request, ISender sender, CancellationToken ct) =>
            Handle(async () => Results.Ok(ToResponse(await sender.Send(new ArchiveFinancialPlanCommand(id, RequireVersion(request.Version)), ct)))))
            .WithName("archiveSavedFinancialPlan");

        group.MapPost("/{id:guid}/approve", (Guid id) => Results.Problem(PlanningProblemDetails.TryCreate(new FinancialPlanWorkflowRemovedException())!))
            .WithName("approveSavedFinancialPlan");

        group.MapGet("/{id:guid}/revisions/{number:int}", (Guid id, int number, ISender sender, CancellationToken ct) => Handle(async () =>
            Results.Ok(ToResponse(await sender.Send(new GetFinancialPlanRevisionQuery(id, number), ct)
                ?? throw new FinancialPlanRevisionNotFoundException()))))
            .WithName("getSavedFinancialPlanRevision");
    }

    private static int RequireVersion(int? version) =>
        version ?? throw new PlanningRequestInvalidException("Укажите версию плана (version), на которой основано изменение.");

    private static DateOnly ParseMonth(string month) =>
        DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new PlanningRequestInvalidException($"Месяц задаётся как ГГГГ-ММ: '{month}'.");

    private static IReadOnlyList<FinancialPlanEntry> ToEntries(IReadOnlyList<SavedFinancialPlanEntryContract>? entries) =>
        (entries ?? throw new PlanningRequestInvalidException("Укажите список назначений (entries)."))
        .Select(e =>
        {
            var kind = ParseName<FinancialPlanItemKind>(e.Kind, "kind");
            var sourceId = e.SourceId ?? (kind is FinancialPlanItemKind.Everyday or FinancialPlanItemKind.DebtRepayment
                ? Guid.NewGuid()
                : throw new PlanningRequestInvalidException("Укажите источник назначения (sourceId)."));
            return new FinancialPlanEntry(kind, sourceId, e.Name, e.Amount, e.OperationTypeIds, e.Excluded ?? false, e.CurrencyId);
        })
        .ToList();

    private static SavedFinancialPlanEntryResponse ToResponse(FinancialPlanEntry e) => new(
        e.Kind.ToString(), e.SourceId, e.Name, e.Amount?.ToString(CultureInfo.InvariantCulture), e.Types, e.Excluded, e.CurrencyId);

    private static SavedFinancialPlanMonthResponse ToResponse(SavedFinancialPlanMonthDto m) => new(
        $"{m.Month:yyyy-MM}", m.Closed, m.HasOverride, m.Entries.Select(ToResponse).ToList());

    private static SavedFinancialPlanResponse ToResponse(SavedFinancialPlanDto dto) => new(
        dto.Id, dto.Name, dto.From, dto.To, dto.CurrencyId, dto.Scope.ToString(), dto.Status.ToString(), dto.Version, dto.LatestRevision,
        dto.ArchivedAt, dto.CreatedAt, dto.UpdatedAt, $"{dto.EditFrom:yyyy-MM}", dto.IsEmpty, dto.ParametersEditable,
        dto.Template.Select(ToResponse).ToList(),
        dto.Overrides.Select(ToResponse).ToList(),
        dto.Months.Select(ToResponse).ToList(),
        dto.History.Select(r => new SavedFinancialPlanHistoryHeaderResponse(
            r.Number, r.Kind.ToString(), r.Action?.ToString(), r.RecordedAt, r.AsOf, r.PlanVersion)).ToList(),
        dto.Overlaps.Select(o => new SavedFinancialPlanOverlapResponse(
            o.PlanId, o.Name, o.From, o.To, o.Months.Select(m => $"{m:yyyy-MM}").ToList())).ToList());

    private static string? Amount(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    /// <summary>The expansion of a plan (also used by Reporting for the rolling forecast — same contract).</summary>
    public static FinancialPlanExpansionResponse ToResponse(FinancialPlanExpansionView view) => new(
        view.AsOf, view.CurrencyId.Value, view.RatesAsOfDate, view.RateSource,
        new FinancialPlanExpansionCoverageResponse(view.CoverageStatus, view.CoverageReasons),
        view.Months.Select(m => new FinancialPlanExpandedMonthResponse(
            $"{m.Month:yyyy-MM}", m.Closed, Amount(m.Income), Amount(m.Assigned), Amount(m.Unallocated),
            m.Items.Select(i => new FinancialPlanExpandedItemResponse(
                i.Kind.ToString(), i.SourceId, i.Name, i.Direction, Amount(i.Amount), i.Status, i.Reason,
                i.IncludedIn is { } inside ? new FinancialPlanExpandedItemRefResponse(inside.Kind.ToString(), inside.SourceId) : null)).ToList())).ToList());

    private static SavedFinancialPlanRevisionResponse ToResponse(SavedFinancialPlanRevisionDto dto) => new(
        dto.FinancialPlanId, dto.Number, dto.Kind.ToString(), dto.Action?.ToString(), dto.PlanVersion, dto.RecordedAt, dto.ApprovedAt, dto.AsOf,
        new SavedFinancialPlanRevisionParametersResponse(
            dto.Parameters.Name, dto.Parameters.From, dto.Parameters.To, dto.Parameters.CurrencyId.Value, dto.Parameters.Scope.ToString(),
            dto.Parameters.Status, dto.Parameters.Version,
            dto.Parameters.Months.Select(m => new SavedFinancialPlanRevisionMonthResponse(
                $"{m.Month:yyyy-MM}", m.Month.AddMonths(1).AddDays(-1) < dto.AsOf, false,
                m.Entries.Select(e => new SavedFinancialPlanRevisionEntryResponse(
                    e.Kind.ToString(), e.SourceId, e.Name, Amount(e.Amount), e.OperationTypeIds, false,
                    e.UnavailableReason, e.Direction, e.CurrencyId)).ToList())).ToList()),
        dto.Changes,
        dto.Expansion is null ? null : ToResponse(dto.Expansion));

    private static SpendingPlanResponse ToResponse(SpendingPlanDto dto) => new(
        dto.Id, dto.Name, dto.CurrencyId, dto.Amount.ToString(CultureInfo.InvariantCulture), dto.StartDate, dto.EndDate,
        dto.FinishedOn, dto.WalletIds, dto.OperationTypeIds, dto.Status.ToString(), dto.CreatedAt, dto.UpdatedAt);

    private static async Task<IResult> Handle(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (PlanningNotFoundException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: ex.Message);
        }
        catch (PlanningDomainException ex) when (PlanningProblemDetails.TryCreate(ex) is { } problem)
        {
            return Results.Problem(problem);
        }
    }

    private static decimal RequireAmount(decimal? amount) => amount ?? throw new PlanningRequestInvalidException("Укажите сумму.");

    private static RecurrenceInput? ToInput(RecurrenceContract? contract) => contract is null
        ? null
        : new RecurrenceInput(ParseName<RecurrenceFrequency>(contract.Frequency, "frequency"), contract.Interval, contract.Until, contract.Count, contract.DayOfMonth);

    /// <summary>Only member names, case-insensitive: numbers such as "1" are rejected.</summary>
    private static T ParseName<T>(string? value, string field) where T : struct, Enum =>
        !string.IsNullOrWhiteSpace(value) && !char.IsDigit(value.Trim()[0]) && !value.Trim().StartsWith('-')
            && Enum.TryParse<T>(value.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new PlanningRequestInvalidException($"Недопустимое значение {field}: '{value}'.");

    private static MoneyResponse Money(decimal amount, Guid currencyId) => new(amount.ToString(CultureInfo.InvariantCulture), currencyId);

    private static PlannedTransactionResponse ToResponse(PlannedTransactionDto dto) => new(
        dto.Id, dto.OperationTypeId, dto.Direction.ToString(), Money(dto.Amount, dto.CurrencyId), dto.WalletId,
        dto.Description, dto.StartDate,
        dto.Recurrence is { } r ? new RecurrenceContract(r.Frequency.ToString(), r.Interval, r.Until, r.Count, r.DayOfMonth) : null,
        dto.Status.ToString(), dto.HasExecutions, dto.CreatedAt, dto.UpdatedAt, dto.FinishedAt,
        dto.AmountChanges.Select(c => new PlannedAmountChangeResponse(c.EffectiveFrom, Money(c.Amount, dto.CurrencyId))).ToList(),
        dto.LoanId, dto.LoanLinkState?.ToString(), dto.FundId);

    private static PlannedOccurrenceResponse ToResponse(PlannedOccurrenceDto dto) => new(
        dto.PlannedTransactionId, dto.OccurrenceDate, dto.EffectiveDate, dto.OperationTypeId, dto.Direction.ToString(),
        dto.WalletId, dto.Description,
        Money(dto.PlannedAmount, dto.CurrencyId), Money(dto.ExecutedAmount, dto.CurrencyId), Money(dto.ExpectedAmount, dto.CurrencyId),
        dto.Status.ToString(), dto.IsOverdue, dto.IsMoved, dto.IsAmountChanged,
        dto.Executions.Select(e => new PlannedOccurrenceExecutionResponse(
            e.OperationId, Money(e.Amount, dto.CurrencyId), e.IsOperationDeleted, e.ExecutedAt)).ToList(),
        dto.LoanLinkState?.ToString(), dto.FundId);
}

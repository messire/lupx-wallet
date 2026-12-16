using System.Globalization;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.Debts.Api;

/// <summary>HTTP endpoints of the Debts module (docs/api/openapi.yaml, tags Creditors, Loans).</summary>
public static class DebtsEndpointsExtensions
{
    public static IEndpointRouteBuilder MapDebtsEndpoints(this IEndpointRouteBuilder app)
    {
        MapCreditors(app);
        MapLoans(app);
        return app;
    }

    private static void MapCreditors(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/creditors").WithTags("Creditors");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] bool includeInactive = false, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            var page = await sender.Send(new ListCreditorsQuery(includeInactive, cursor, limit), ct);
            return Results.Ok(new CreditorPageResponse(page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore)));
        }).WithName("listCreditors");

        group.MapPost("/", ([FromBody] CreditorCreateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            var dto = await sender.Send(new CreateCreditorCommand(request.Name), ct);
            return Results.Created($"/api/v1/creditors/{dto.Id}", ToResponse(dto));
        })).WithName("createCreditor");

        group.MapPatch("/{id:guid}", (Guid id, [FromBody] CreditorUpdateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
            Results.Ok(ToResponse(await sender.Send(new RenameCreditorCommand(id, request.Name), ct)))))
            .WithName("renameCreditor");

        group.MapPost("/{id:guid}/deactivate", (Guid id, ISender sender, CancellationToken ct) => Execute(async () =>
            Results.Ok(ToResponse(await sender.Send(new DeactivateCreditorCommand(id), ct)))))
            .WithName("deactivateCreditor");

        group.MapDelete("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            await sender.Send(new DeleteCreditorCommand(id), ct);
            return Results.NoContent();
        }, $"/api/v1/creditors/{id}")).WithName("deleteCreditor");
    }

    private static void MapLoans(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/loans").WithTags("Loans");

        group.MapGet("/", async (
            ISender sender, CancellationToken ct,
            [FromQuery] Guid? creditorId = null, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        {
            var page = await sender.Send(new ListLoansQuery(creditorId, cursor, limit), ct);
            return Results.Ok(new LoanPageResponse(page.Data.Select(ToResponse).ToList(), new CursorPageMeta(page.NextCursor, page.HasMore)));
        }).WithName("listLoans");

        group.MapPost("/", ([FromBody] LoanCreateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request.AmountToRepay is not null)
            {
                throw new LoanAmountToRepayNotEditableException();
            }

            if (request is not { CreditorId: { } creditorId, CurrencyId: { } currencyId }
                || Terms(request.MonthlyPaymentAmount, request.FirstPaymentDate, request.NumberOfPayments, request.LastPaymentDate) is not { } terms)
            {
                return MissingFields("creditorId, name, currencyId, monthlyPaymentAmount, firstPaymentDate");
            }

            var dto = await sender.Send(
                new CreateLoanCommand(creditorId, request.Name ?? string.Empty, currencyId, terms)
                {
                    DefaultWalletId = request.DefaultWalletId,
                    ExpenseOperationTypeId = request.ExpenseOperationTypeId,
                },
                ct);
            return Results.Created($"/api/v1/loans/{dto.Id}", ToResponse(dto));
        })).WithName("createLoan");

        group.MapPost("/schedule-preview", ([FromBody] LoanScheduleTermsRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (Terms(request.MonthlyPaymentAmount, request.FirstPaymentDate, request.NumberOfPayments, request.LastPaymentDate) is not { } terms)
            {
                return MissingFields("monthlyPaymentAmount, firstPaymentDate");
            }

            var preview = await sender.Send(new PreviewLoanScheduleTermsQuery(terms), ct);
            return Results.Ok(new LoanSchedulePreviewResponse(
                preview.Items.Select(x => new LoanSchedulePreviewItemResponse(x.Position, x.DueDate, Text(x.Amount), x.IsExecuted)).ToList(),
                preview.NumberOfPayments, preview.FirstPaymentDate, preview.LastPaymentDate, Text(preview.TotalAmount),
                preview.ExecutedCount, Text(preview.ExecutedAmount), Text(preview.RemainingAmount)));
        })).WithName("previewLoanScheduleTerms");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
            await sender.Send(new GetLoanQuery(id), ct) is { } dto ? Results.Ok(ToResponse(dto)) : Results.NotFound())
            .WithName("getLoan");

        group.MapPatch("/{id:guid}", (Guid id, [FromBody] LoanUpdateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request.AmountToRepay is not null)
            {
                throw new LoanAmountToRepayNotEditableException();
            }

            if (request is not { CreditorId: { } creditorId })
            {
                return MissingFields("creditorId, name");
            }

            var dto = await sender.Send(
                new UpdateLoanCommand(id, creditorId, request.Name ?? string.Empty, request.StartDate)
                {
                    DefaultWalletId = request.DefaultWalletId,
                    ExpenseOperationTypeId = request.ExpenseOperationTypeId,
                },
                ct);
            return Results.Ok(ToResponse(dto));
        }, $"/api/v1/loans/{id}")).WithName("updateLoan");

        group.MapPatch("/{id:guid}/schedule/{position:int}/amount", (Guid id, int position, [FromBody] LoanScheduleAmountChangeRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request is not { Amount: { } amount, ExpectedRevision: { Length: > 0 } revision } || ParseScope(request.Scope) is not { } scope)
            {
                return MissingFields("amount, scope (Single | ThisAndFollowing), expectedRevision");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new ChangeLoanScheduleAmountCommand(id, position, amount, scope, revision, request.AcceptLegacyReconciliation), ct)));
        }, $"/api/v1/loans/{id}")).WithName("changeLoanScheduleAmount");

        group.MapPost("/{id:guid}/schedule/{position:int}/amount/preview", (Guid id, int position, [FromBody] LoanScheduleAmountChangeRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request is not { Amount: { } amount } || ParseScope(request.Scope) is not { } scope)
            {
                return MissingFields("amount, scope (Single | ThisAndFollowing)");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new PreviewLoanScheduleChangeQuery(id, LoanScheduleChangeKind.Amount) { Position = position, Amount = amount, Scope = scope }, ct)));
        }, $"/api/v1/loans/{id}")).WithName("previewLoanScheduleAmountChange");

        group.MapPut("/{id:guid}/schedule", (Guid id, [FromBody] LoanScheduleReplaceRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (Items(request.Items) is not { } items || request.ExpectedRevision is not { Length: > 0 } revision)
            {
                return MissingFields("items[].dueDate, items[].amount, expectedRevision");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new ReplaceLoanScheduleCommand(id, items, revision, request.AcceptLegacyReconciliation), ct)));
        }, $"/api/v1/loans/{id}")).WithName("replaceLoanSchedule");

        group.MapPost("/{id:guid}/schedule/preview", (Guid id, [FromBody] LoanScheduleReplaceRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (Items(request.Items) is not { } items)
            {
                return MissingFields("items[].dueDate, items[].amount");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new PreviewLoanScheduleChangeQuery(id, LoanScheduleChangeKind.Structure) { Items = items }, ct)));
        }, $"/api/v1/loans/{id}")).WithName("previewLoanScheduleReplace");

        group.MapPost("/{id:guid}/schedule/generate", (Guid id, [FromBody] LoanScheduleGenerateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request.MonthlyPaymentAmount is null)
            {
                throw new LoanScheduleGenerateFromTotalRemovedException();
            }

            if (Terms(request.MonthlyPaymentAmount, request.FirstPaymentDate, request.NumberOfPayments, request.LastPaymentDate) is not { } terms
                || request.ExpectedRevision is not { Length: > 0 } revision)
            {
                return MissingFields("monthlyPaymentAmount, firstPaymentDate, expectedRevision");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new GenerateLoanScheduleCommand(id, terms, revision, request.AcceptLegacyReconciliation), ct)));
        }, $"/api/v1/loans/{id}")).WithName("generateLoanSchedule");

        group.MapPost("/{id:guid}/schedule/generate/preview", (Guid id, [FromBody] LoanScheduleTermsRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (Terms(request.MonthlyPaymentAmount, request.FirstPaymentDate, request.NumberOfPayments, request.LastPaymentDate) is not { } terms)
            {
                return MissingFields("monthlyPaymentAmount, firstPaymentDate");
            }

            return Results.Ok(ToResponse(await sender.Send(
                new PreviewLoanScheduleChangeQuery(id, LoanScheduleChangeKind.Fill) { Terms = terms }, ct)));
        }, $"/api/v1/loans/{id}")).WithName("previewLoanScheduleFill");

        group.MapPost("/{id:guid}/cancel", (Guid id, ISender sender, CancellationToken ct) => Execute(async () =>
            Results.Ok(ToResponse(await sender.Send(new CancelLoanCommand(id), ct))), $"/api/v1/loans/{id}"))
            .WithName("cancelLoan");

        group.MapDelete("/{id:guid}", (Guid id, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            await sender.Send(new DeleteLoanCommand(id), ct);
            return Results.NoContent();
        }, $"/api/v1/loans/{id}")).WithName("deleteLoan");

        group.MapPost("/{id:guid}/payments", (Guid id, [FromBody] PaymentCreateRequest request, ISender sender, CancellationToken ct) => Execute(async () =>
        {
            if (request is not { WalletId: { } walletId, OperationTypeId: { } typeId, Amount: { } amount, PaymentDate: { } date })
            {
                return MissingFields("walletId, operationTypeId, amount, paymentDate");
            }

            if (request.Parts is { } parts && parts.Any(p => p is not { AccountId: not null, Amount: not null, CoveredAmount: not null }))
            {
                return MissingFields("parts[].accountId, parts[].amount, parts[].coveredAmount");
            }

            var dto = await sender.Send(
                new RecordLoanPaymentCommand(id, walletId, typeId, amount, date)
                {
                    Parts = request.Parts?.Select(p => new OperationPartInput(new AccountId(p.AccountId!.Value), p.Amount!.Value, p.CoveredAmount!.Value)).ToList(),
                },
                ct);
            return Results.Created($"/api/v1/loans/{id}", ToResponse(dto));
        }, $"/api/v1/loans/{id}")).WithName("recordLoanPayment");
    }

    /// <summary>Common error mapping: 404 unknown id, 400 invalid input/reference, 409 state conflict.</summary>
    private static async Task<IResult> Execute(Func<Task<IResult>> action, string? instance = null)
    {
        try
        {
            return await action();
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (DebtsDomainException ex) when (DebtsProblemDetails.TryCreate(ex, instance) is { } problem)
        {
            return Results.Problem(problem);
        }

        // Errors of other modules raised inside a Debts command (the payment operation, the linked reserve)
        // fall through to the Host mapping (docs/api/api-design.md, «Ошибки вложенных команд»).
    }

    /// <summary>Null when a required field is missing; «both / neither» of the term variants is the domain's error (400).</summary>
    private static LoanScheduleTerms? Terms(decimal? amount, DateOnly? firstDate, int? count, DateOnly? lastDate) =>
        amount is { } p && firstDate is { } first ? new LoanScheduleTerms(p, first, count, lastDate) : null;

    private static IReadOnlyList<LoanScheduleItemInput>? Items(IReadOnlyList<LoanScheduleItemRequest>? items) =>
        items is null || items.Any(x => x.DueDate is null || x.Amount is null)
            ? null
            : items.Select(x => new LoanScheduleItemInput(x.Position, x.DueDate!.Value, x.Amount!.Value)).ToList();

    private static LoanScheduleAmountScope? ParseScope(string? scope) => scope switch
    {
        nameof(LoanScheduleAmountScope.Single) => LoanScheduleAmountScope.Single,
        nameof(LoanScheduleAmountScope.ThisAndFollowing) => LoanScheduleAmountScope.ThisAndFollowing,
        _ => null,
    };

    private static string Text(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);

    private static IResult MissingFields(string fields) =>
        Results.Problem(DebtsProblemDetails.Validation($"Заполните обязательные поля: {fields}."));

    private static MoneyResponse Money(decimal amount, Guid currencyId) => new(amount.ToString(CultureInfo.InvariantCulture), currencyId);

    private static CreditorResponse ToResponse(CreditorDto dto) => new(dto.Id, dto.Name, dto.IsActive);

    private static PaymentResponse ToResponse(PaymentDto dto, Guid currencyId) => new(
        dto.OperationId, dto.WalletId, Money(dto.Amount, currencyId), dto.PaymentDate,
        dto.IsCounted, dto.IsOperationDeleted, dto.CreatedAt);

    private static LoanScheduleItemResponse ToResponse(LoanScheduleItemDto dto, Guid currencyId) => new(
        dto.Position, dto.DueDate, Money(dto.Amount, currencyId), Money(dto.PaidAmount, currencyId), Money(dto.OutstandingAmount, currencyId),
        dto.Status, dto.CanChangeAmount, dto.ChangeAmountUnavailableReason, dto.IsExecuted);

    private static LoanScheduleTotalsResponse ToResponse(LoanScheduleTotalsDto dto, Guid currencyId) => new(
        Money(dto.AmountToRepay, currencyId), Money(dto.ScheduledAmount, currencyId), Money(dto.PaidAmount, currencyId),
        Money(dto.RemainingAmount, currencyId), Money(dto.ExecutedAmount, currencyId));

    private static LoanScheduleChangePreviewResponse ToResponse(LoanScheduleChangePreviewDto dto) => new(
        dto.LoanId, dto.Kind, dto.ScheduleRevision, dto.IsLegacy, dto.LegacyKind, dto.RequiresLegacyReconciliation,
        dto.AffectedCount, dto.ExcludedPaidCount, ToResponse(dto.Before, dto.CurrencyId), ToResponse(dto.After, dto.CurrencyId),
        dto.Rows.Select(r => new LoanScheduleChangeRowResponse(
            r.Position, r.OldDueDate, r.OldAmount is { } o ? Money(o, dto.CurrencyId) : null, r.NewDueDate,
            r.NewAmount is { } n ? Money(n, dto.CurrencyId) : null, Money(r.PaidAmount, dto.CurrencyId), r.Status, r.Affected, r.IsExecuted)).ToList());

    private static LoanResponse ToResponse(LoanDto dto) => new(
        dto.Id, dto.CreditorId, dto.Name, dto.CurrencyId,
        Money(dto.AmountToRepay, dto.CurrencyId), Money(dto.PaidAmount, dto.CurrencyId),
        Money(dto.RemainingAmount, dto.CurrencyId), Money(dto.ScheduledAmount, dto.CurrencyId),
        dto.StartDate, dto.Status, dto.NextPayment is { } next ? ToResponse(next, dto.CurrencyId) : null,
        dto.Schedule.Select(x => ToResponse(x, dto.CurrencyId)).ToList(),
        dto.Payments.Select(x => ToResponse(x, dto.CurrencyId)).ToList(),
        dto.CancelledAt, dto.CreatedAt, dto.UpdatedAt, dto.DefaultWalletId, dto.ExpenseOperationTypeId,
        dto.ScheduleRevision, dto.IsLegacy, dto.LegacyKind, Money(dto.ExecutedAmount, dto.CurrencyId));
}

using System.Globalization;
using LupexWallet.Reporting.Application;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace LupexWallet.Reporting.Api;

/// <summary>
/// HTTP endpoints of the Reporting module (docs/api/openapi.yaml, Reporting tag) — called from
/// Host/Program.cs inside the /api/v1 group, already protected by RequireAuthorization().
/// UC-19/UC-21 — GET /total-amount (date optional); ADR-0010 §7 — free funds, upcoming payments,
/// debts summary, cash-flow forecast. Every report answers 404 while there is no primary wallet.
/// </summary>
public static class ReportingEndpointsExtensions
{
    private const string ValidationType = "https://lupexwallet/errors/reporting-validation-error";

    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/reporting").WithTags("Reporting");

        group.MapGet("/total-amount", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] DateOnly? date = null) =>
            {
                var dto = await sender.Send(new GetTotalAmountQuery(date), cancellationToken);

                // Null — в системе еще нет ни одного кошелька, значит нет и основного
                // кошелька, задающего валюту отображения (см. GetTotalAmountQuery).
                return dto is null ? NoPrimaryWallet() : Results.Ok(ToResponse(dto));
            })
            .WithName("getTotalAmount");

        group.MapGet("/free-funds", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var dto = await sender.Send(new GetFreeFundsQuery(), cancellationToken);
                return dto is null ? NoPrimaryWallet() : Results.Ok(ToResponse(dto));
            })
            .WithName("getFreeFunds");

        group.MapGet("/upcoming-payments", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] int? days = null) =>
            {
                var value = days ?? GetUpcomingPaymentsQuery.DefaultDays;
                if (value < 1 || value > GetUpcomingPaymentsQuery.MaxDays)
                {
                    return Validation($"Параметр days — целое число от 1 до {GetUpcomingPaymentsQuery.MaxDays}.");
                }

                var dto = await sender.Send(new GetUpcomingPaymentsQuery(value), cancellationToken);
                return dto is null ? NoPrimaryWallet() : Results.Ok(ToResponse(dto));
            })
            .WithName("getUpcomingPayments");

        group.MapGet("/debts-summary", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var dto = await sender.Send(new GetDebtsSummaryQuery(), cancellationToken);
                return dto is null ? NoPrimaryWallet() : Results.Ok(ToResponse(dto));
            })
            .WithName("getReportingDebtsSummary");

        group.MapGet("/cash-flow-forecast", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] int? months = null) =>
            {
                var value = months ?? GetCashFlowForecastQuery.DefaultMonths;
                if (!GetCashFlowForecastQuery.AllowedMonths.Contains(value))
                {
                    return Validation("Параметр months — один из горизонтов 1, 3, 6 или 12 месяцев.");
                }

                var dto = await sender.Send(new GetCashFlowForecastQuery(value), cancellationToken);
                return dto is null ? NoPrimaryWallet() : Results.Ok(ToResponse(dto));
            })
            .WithName("getCashFlowForecast");

        // ADR-0017: параметры принимаются строками и разбираются здесь, чтобы любая ошибка формата
        // отвечала тем же 400 problem details, что и правила периода/области (их проверяет обработчик —
        // ему нужен asOf из TimeProvider и данные кошельков).
        group.MapGet("/financial-plan", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] string? from = null,
                [FromQuery] string? to = null,
                [FromQuery] string? currencyId = null,
                [FromQuery] string? scope = null,
                [FromQuery] string[]? walletIds = null) =>
            {
                if (!TryParseDate(from, out var fromDate) || !TryParseDate(to, out var toDate))
                {
                    return Validation("Параметры from и to — даты в формате yyyy-MM-dd.");
                }

                Guid? currency = null;
                if (currencyId is not null)
                {
                    if (!Guid.TryParse(currencyId, out var parsed))
                    {
                        return Validation("Параметр currencyId — идентификатор валюты (uuid).");
                    }

                    currency = parsed;
                }

                var scopeKind = PlanScopeKind.IncludedInTotal;
                if (scope is not null && !(Enum.TryParse(scope, ignoreCase: false, out scopeKind) && Enum.IsDefined(scopeKind)
                                           && !int.TryParse(scope, out _)))
                {
                    return Validation("Параметр scope — IncludedInTotal, SpendableIncluded, AllWallets или Wallets.");
                }

                var wallets = new List<Guid>();
                foreach (var value in walletIds ?? [])
                {
                    if (!Guid.TryParse(value, out var walletId))
                    {
                        return Validation("Параметр walletIds — идентификаторы кошельков (uuid).");
                    }

                    wallets.Add(walletId);
                }

                var result = await sender.Send(
                    new GetFinancialPlanQuery(fromDate, toDate, currency, scopeKind, wallets), cancellationToken);
                if (result.ValidationError is { } detail)
                {
                    return Validation(detail);
                }

                return result.View is { } view ? Results.Ok(FinancialPlanResponseMapper.ToResponse(view)) : NoPrimaryWallet();
            })
            .WithName("getFinancialPlan");

        // ADR-0020 §3 (R2): the main page — balances, spending, «Свободно/Доступно до конца месяца» and the daily limit over the
        // shared projection (SpendableIncluded, display currency of the primary wallet, business date). No parameters.
        // #138: currencyId — the card «Финансовое положение» in another currency; without it the report currency, as before.
        group.MapGet("/daily-finance", async (ISender sender, CancellationToken cancellationToken, [FromQuery] Guid? currencyId = null) =>
            {
                var result = await sender.Send(new GetDailyFinanceQuery(currencyId), cancellationToken);
                if (result.ValidationError is { } error)
                {
                    return Validation(error);
                }

                return result.Result is { } model ? Results.Ok(DailyFinanceResponseMapper.ToResponse(model)) : NoPrimaryWallet();
            })
            .WithName("getDailyFinance");

        // ADR-0020 §5 (R4): the rolling forecast of a saved plan — its entries expanded by month on the current data.
        group.MapGet("/financial-plans/{id:guid}/rolling-forecast", async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            {
                var view = await sender.Send(new GetFinancialPlanRollingForecastQuery(id), cancellationToken);
                return view is null
                    ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "Финансовый план не найден.")
                    : Results.Ok(FinancialPlanRollingResponseMapper.ToResponse(view));
            })
            .WithName("getFinancialPlanRollingForecast");

        // #115 (ADR-0025 §1): the plan/fact matrix of a saved plan against its current version — every month with planned
        // (intent), actual, remaining, deviation, forecast and forecast deviation, «Вне плана», carried balances, cash gap, the
        // editor rows and the global applicability. `revision` (#114) is accepted for one release and ignored: no baseline.
        group.MapGet("/financial-plans/{id:guid}/matrix", async (
                Guid id, ISender sender, CancellationToken cancellationToken, [FromQuery] string? revision = null) =>
            {
                _ = revision;
                var result = await sender.Send(new GetFinancialPlanMatrixQuery(id), cancellationToken);
                if (result.PlanNotFound)
                {
                    return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "Финансовый план не найден.");
                }

                if (result.PrimaryWalletMissing)
                {
                    return NoPrimaryWallet();
                }

                return result.Matrix is { } matrix
                    ? Results.Ok(FinancialPlanMatrixResponseMapper.ToResponse(matrix))
                    : Validation(result.Error ?? "Матрица недоступна.");
            })
            .WithName("getFinancialPlanMatrix");

        // ADR-0020 §4 (R3): the open fund contributions with the needed and the really covered amount (one calculator).
        group.MapGet("/fund-contributions", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] Guid? fundId = null,
                [FromQuery] DateOnly? to = null) =>
            {
                var result = await sender.Send(new GetFundContributionsQuery(fundId, to), cancellationToken);
                if (result.PrimaryWalletMissing)
                {
                    return NoPrimaryWallet();
                }

                return result.Result is { } model ? Results.Ok(ToResponse(model)) : Validation(result.ValidationError!);
            })
            .WithName("getFundContributions");

        // ADR-0019 §6–§7, §10: read model of the spending plans (the plans themselves — Planning, /spending-plans).
        group.MapGet("/spending-plans", async (ISender sender, CancellationToken cancellationToken) =>
                Results.Ok(SpendingPlanResponseMapper.ToResponse(await sender.Send(new GetSpendingPlansSummaryQuery(), cancellationToken))))
            .WithName("getSpendingPlansSummary");

        group.MapGet("/spending-plans/available-amount", async (
                ISender sender,
                CancellationToken cancellationToken,
                [FromQuery] string? currencyId = null,
                [FromQuery] string[]? walletIds = null) =>
            {
                if (currencyId is null || !Guid.TryParse(currencyId, out var currency))
                {
                    return Validation("Параметр currencyId обязателен — идентификатор валюты (uuid).");
                }

                var wallets = new List<Guid>();
                foreach (var value in walletIds ?? [])
                {
                    if (!Guid.TryParse(value, out var walletId))
                    {
                        return Validation("Параметр walletIds — идентификаторы кошельков (uuid).");
                    }

                    wallets.Add(walletId);
                }

                var result = await sender.Send(new GetSpendingPlanAvailableAmountQuery(currency, wallets), cancellationToken);
                return result.Value is { } available
                    ? Results.Ok(SpendingPlanResponseMapper.ToResponse(available))
                    : Validation(result.ValidationError!);
            })
            .WithName("getSpendingPlanAvailableAmount");

        group.MapGet("/spending-plans/{id:guid}", async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            {
                var view = await sender.Send(new GetSpendingPlanPacingQuery(id), cancellationToken);
                return view is null
                    ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "План расходов не найден.")
                    : Results.Ok(SpendingPlanResponseMapper.ToResponse(view));
            })
            .WithName("getSpendingPlanPacing");

        return app;
    }

    private static bool TryParseDate(string? value, out DateOnly? date)
    {
        date = null;
        if (value is null)
        {
            return true;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        return false;
    }

    // 404 «нет основного кошелька» — с телом application/problem+json, как объявлено в openapi (ответ NotFound),
    // а не пустым ответом (ревью #58, N1).
    private static FundContributionsResponse ToResponse(FundContributionsResult model)
    {
        static MoneyResponse M(decimal amount, Guid currencyId) => new(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), currencyId);
        static MoneyResponse? N(decimal? amount, Guid currencyId) => amount is { } a ? M(a, currencyId) : null;
        return new FundContributionsResponse(
            model.AsOf,
            model.To,
            model.Items.Select(i => new FundContributionResponse(
                i.FundId.Value,
                i.FundName,
                i.ScheduleId,
                i.IsStrategy ? "Strategy" : "ReservePlan",
                i.Revision,
                i.OriginalDate,
                i.Date,
                i.Strategy,
                i.Priority,
                i.AccountId?.Value,
                i.WalletId?.Value,
                N(i.Required, i.CurrencyId.Value),
                M(i.Executed, i.CurrencyId.Value),
                N(i.Covered, i.CurrencyId.Value),
                N(i.Shortfall, i.CurrencyId.Value),
                i.Coverage.ToString(),
                i.OccurrenceStatus,
                i.NeedsReconciliation)).ToList(),
            new FinancialPlanMetricCoverageResponse(
                model.Coverage.Metric.ToString(), model.Coverage.Status.ToString(), model.Coverage.Reasons),
            model.PlanBudgetMonths.Select(m => new FundPlanBudgetMonthResponse(
                m.FundId.Value, m.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), m.PlanId, m.PlanName,
                m.Kind.ToString())).ToList());
    }

    private static IResult NoPrimaryWallet() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound, title: "Primary wallet not found", detail: "Основной кошелёк не найден.");

    private static IResult Validation(string detail) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest, title: "Reporting validation failed", detail: detail, type: ValidationType);

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static MoneyResponse Money(decimal amount, Guid currencyId) => new(Format(amount), currencyId);

    private static MoneyResponse? Money(decimal? amount, Guid currencyId) => amount is { } a ? Money(a, currencyId) : null;

    private static IReadOnlyList<AppliedRateResponse> Rates(IReadOnlyList<AppliedRateDto> rates) =>
        rates.Select(r => new AppliedRateResponse(r.FromCurrencyId, r.ToCurrencyId, Format(r.Rate), r.RateDate, r.Source)).ToList();

    private static IReadOnlyList<MissingRateResponse> Missing(IReadOnlyList<MissingRateDto> missing) =>
        missing.Select(m => new MissingRateResponse(m.CurrencyId, m.Reason, m.ItemCount)).ToList();

    private static IReadOnlyList<ExcludedWalletResponse> Excluded(IReadOnlyList<ExcludedWalletDto> wallets) =>
        wallets.Select(w => new ExcludedWalletResponse(w.WalletId, w.Reason)).ToList();

    private static IReadOnlyList<ExcludedAccountResponse> Excluded(IReadOnlyList<ExcludedAccountDto> accounts) =>
        accounts.Select(a => new ExcludedAccountResponse(a.WalletId, a.AccountId, a.CurrencyId, a.Reason)).ToList();

    private static TotalAmountResponse ToResponse(TotalAmountDto dto) => new(
        dto.Date,
        Money(dto.Amount, dto.CurrencyId),
        dto.RatesAsOfDate,
        Excluded(dto.ExcludedWallets),
        Excluded(dto.ExcludedAccounts),
        Money(dto.ActualAmount, dto.CurrencyId),
        Money(dto.ReservedAmount, dto.CurrencyId),
        Money(dto.FreeAmount, dto.CurrencyId));

    private static FreeFundsResponse ToResponse(FreeFundsDto dto) => new(
        Money(dto.ActualAmount, dto.CurrencyId),
        Money(dto.ReservedAmount, dto.CurrencyId),
        Money(dto.FreeAmount, dto.CurrencyId),
        Money(dto.DeficitAmount, dto.CurrencyId),
        dto.RatesAsOfDate,
        dto.RateSource,
        Rates(dto.Rates),
        Excluded(dto.ExcludedWallets),
        Excluded(dto.ExcludedAccounts),
        dto.Wallets.Select(w => new WalletFreeFundsResponse(
            w.WalletId, w.DisplayCurrencyId, w.IncludeInTotal, w.IsPrimary,
            Money(w.Balance, w.DisplayCurrencyId), Money(w.Reserved, w.DisplayCurrencyId),
            Money(w.Free, w.DisplayCurrencyId), Money(w.Deficit, w.DisplayCurrencyId),
            w.Accounts.Select(a => new AccountFreeFundsResponse(
                a.AccountId, a.CurrencyId, a.IsArchived,
                Money(a.Balance, a.CurrencyId), Money(a.Reserved, a.CurrencyId), Money(a.Free, a.CurrencyId), Money(a.Deficit, a.CurrencyId)))
                .ToList(),
            w.ExcludedAccountIds))
            .ToList());

    private static UpcomingPaymentsResponse ToResponse(UpcomingPaymentsDto dto) => new(
        dto.From,
        dto.To,
        Money(dto.TotalAmount, dto.CurrencyId),
        Money(dto.OverdueAmount, dto.CurrencyId),
        dto.RatesAsOfDate,
        dto.RateSource,
        Rates(dto.Rates),
        Missing(dto.MissingRates),
        dto.Items.Select(i => new UpcomingPaymentResponse(
            i.Kind, i.Date, i.IsOverdue, Money(i.Amount, i.CurrencyId), Money(i.ConvertedAmount, dto.CurrencyId),
            i.PlannedTransactionId, i.OccurrenceDate, i.OperationTypeId, i.WalletId, i.LoanId, i.LoanName,
            i.CreditorId, i.CreditorName, i.ScheduleItemStatus))
            .ToList(),
        Coverage(dto.Coverage));

    private static ReportCoverageResponse Coverage(ReportCoverageDto coverage) => new(coverage.Status.ToString(), coverage.Reasons);

    private static DebtsSummaryReportResponse ToResponse(DebtsSummaryReportDto dto)
    {
        ObligationRemainingResponse Obligation(ObligationRemainingDto o) => new(
            o.Id, o.Name, o.CreditorId, o.CreditorName, Money(o.RemainingAmount, o.CurrencyId), Money(o.ConvertedAmount, dto.CurrencyId));

        return new DebtsSummaryReportResponse(
            Money(dto.TotalLoanRemainingAmount, dto.CurrencyId),
            dto.LoanCount,
            dto.Loans.Select(Obligation).ToList(),
            dto.RatesAsOfDate,
            dto.RateSource,
            Rates(dto.Rates),
            Missing(dto.MissingRates));
    }

    private static CashFlowForecastResponse ToResponse(CashFlowForecastDto dto) => new(
        dto.From,
        dto.To,
        dto.HorizonMonths,
        Money(dto.StartBalance, dto.CurrencyId),
        Money(dto.EndBalance, dto.CurrencyId),
        Money(dto.MinBalance, dto.CurrencyId),
        dto.MinBalanceDate,
        dto.FirstNegativeDate,
        dto.NegativePeriods.Select(p => new NegativePeriodResponse(p.From, p.To)).ToList(),
        dto.Days.Select(d => new ForecastDayResponse(
            d.Date,
            Money(d.NetChange, dto.CurrencyId),
            Money(d.ExpectedBalance, dto.CurrencyId),
            d.IsNegative,
            d.Movements.Select(m => new ForecastMovementResponse(
                m.Kind, m.Date, m.OriginalDate, m.IsOverdue, Money(m.Amount, m.CurrencyId), Money(m.ConvertedAmount, dto.CurrencyId),
                m.PlannedTransactionId, m.WalletId, m.LoanId, m.LoanName)).ToList()))
            .ToList(),
        dto.RatesAsOfDate,
        dto.RateSource,
        Rates(dto.Rates),
        dto.Assumptions,
        Excluded(dto.ExcludedWallets),
        Missing(dto.MissingRates),
        Coverage(dto.Coverage));
}

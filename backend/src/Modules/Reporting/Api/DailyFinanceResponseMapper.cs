using System.Globalization;
using LupexWallet.Reporting.Application;

namespace LupexWallet.Reporting.Api;

// DTO по контракту docs/api/openapi.yaml (схема DailyFinance, ADR-0020 §3, R2). Суммы — строки без округления (ADR-0005),
// все в валюте основного кошелька (currencyId).

public sealed record DailyFinanceCoverageResponse(string Status, IReadOnlyList<string> Reasons);

public sealed record DailyFinanceBalancesResponse(
    MoneyResponse Total,
    DailyFinanceCoverageResponse TotalCoverage,
    MoneyResponse Cash,
    MoneyResponse Reserved,
    MoneyResponse Free,
    MoneyResponse Deficit,
    DailyFinanceCoverageResponse FreeCoverage);

public sealed record DailyFinanceSpendingResponse(
    DateOnly WeekStart,
    DateOnly MonthStart,
    MoneyResponse Today,
    MoneyResponse Week,
    MoneyResponse Month,
    DailyFinanceCoverageResponse Coverage);

public sealed record DailyLimitResponse(
    MoneyResponse? Amount,
    DailyFinanceCoverageResponse Coverage,
    string? LimitingFactor,
    DateOnly? LimitingDate,
    MoneyResponse Deficit);

public sealed record DailyFinanceResponse(
    DateOnly AsOf,
    DateOnly MonthEnd,
    int DaysLeft,
    Guid CurrencyId,
    string Scope,
    DailyFinanceBalancesResponse Balances,
    DailyFinanceSpendingResponse Spending,
    MoneyResponse FreeEnd,
    DailyFinanceCoverageResponse FreeEndCoverage,
    MoneyResponse? AvailableToMonthEnd,
    DailyFinanceCoverageResponse AvailableCoverage,
    DailyLimitResponse DailyLimit,
    DateOnly RatesAsOfDate,
    string RateSource,
    DailyAssignedBudgetResponse AssignedBudget,
    DailyFinanceConversionResponse Conversion);

/// <summary>#138: the report currency and whether the requested calculation currency could be valued.</summary>
public sealed record DailyFinanceConversionResponse(Guid ReportCurrencyId, string Status, IReadOnlyList<string> Reasons);

/// <summary>R4: B of the active plan — status, plan, amount (null — not applied or unknown) and reasons.</summary>
public sealed record DailyAssignedBudgetResponse(string Status, Guid? PlanId, string? PlanName, MoneyResponse? Amount, IReadOnlyList<string> Reasons);

/// <summary>Отображение <see cref="DailyFinanceResult"/> в контракт DailyFinance: перечисления — именами, суммы — строками.</summary>
internal static class DailyFinanceResponseMapper
{
    public static DailyFinanceResponse ToResponse(DailyFinanceResult result)
    {
        var currency = result.CurrencyId.Value;

        MoneyResponse M(decimal amount) => new(amount.ToString(CultureInfo.InvariantCulture), currency);

        static DailyFinanceCoverageResponse C(DailyFinanceCoverage coverage) => new(coverage.Status.ToString(), coverage.Reasons);

        var balances = result.Balances;
        var spending = result.Spending;
        var limit = result.DailyLimit;
        return new DailyFinanceResponse(
            result.AsOf,
            result.MonthEnd,
            result.DaysLeft,
            currency,
            result.Scope.ToString(),
            new DailyFinanceBalancesResponse(
                M(balances.Total), C(balances.TotalCoverage), M(balances.Cash), M(balances.Reserved), M(balances.Free), M(balances.Deficit), C(balances.FreeCoverage)),
            new DailyFinanceSpendingResponse(
                spending.WeekStart, spending.MonthStart, M(spending.Today), M(spending.Week), M(spending.Month), C(spending.Coverage)),
            M(result.FreeEnd),
            C(result.FreeEndCoverage),
            result.AvailableToMonthEnd is { } available ? M(available) : null,
            C(result.AvailableCoverage),
            new DailyLimitResponse(
                limit.Amount is { } amount ? M(amount) : null,
                C(limit.Coverage),
                limit.LimitingFactor?.ToString(),
                limit.LimitingDate,
                M(limit.Deficit)),
            result.RatesAsOfDate,
            result.RateSource,
            new DailyAssignedBudgetResponse(
                result.AssignedBudget.Status.ToString(),
                result.AssignedBudget.PlanId,
                result.AssignedBudget.PlanName,
                result.AssignedBudget.Amount is { } b ? M(b) : null,
                result.AssignedBudget.Reasons),
            result.Conversion is { } conversion
                ? new DailyFinanceConversionResponse(conversion.ReportCurrencyId.Value, conversion.Status.ToString(), conversion.Reasons)
                : new DailyFinanceConversionResponse(currency, nameof(DailyFinanceConversionStatus.Native), []));
    }
}

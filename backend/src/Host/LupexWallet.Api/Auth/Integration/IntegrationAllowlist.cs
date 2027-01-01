namespace LupexWallet.Api.Auth.Integration;

/// <summary>A date range the integration must keep bounded (query parameter names of the route).</summary>
public sealed record IntegrationDateRange(string FromParameter, string ToParameter, bool Required, int MaxDays);

/// <summary>One allowlisted operation: operationId (endpoint name) → HTTP method + route template → scope (+ request guards).</summary>
public sealed record IntegrationOperation(string OperationId, string Method, string Route, string Scope, IntegrationDateRange? DateRange = null);

/// <summary>
/// Central deny-by-default allowlist of operations available to integration principals (ADR-0034 §2–§3). An endpoint is
/// reachable by an integration only if its name (the OpenAPI operationId, <c>WithName</c>) is listed here, the request
/// method equals the listed one and the principal has the listed scope. Every other endpoint — including any endpoint
/// added later — is owner-only. The list is mirrored in docs/api/openapi.yaml (<c>x-integration-scope</c>) and ADR-0034;
/// the adapter of #169 maps its tools onto it. Only GET operations with the read scope: no mutation, auth, maintenance/prod-copy, e2e clock or settings.
/// </summary>
public static class IntegrationAllowlist
{
    /// <summary>Max span of a date range requested by an integration (inclusive days) — one year + leap day.</summary>
    public const int MaxRangeDays = 366;

    private static readonly IntegrationOperation[] Items =
    [
        // Wallets: the wallet carries its accounts (accounts[]).
        Read("listWallets", "/api/v1/wallets"),
        Read("getWallet", "/api/v1/wallets/{walletId}"),

        // BalanceHistory
        Read("getWalletBalance", "/api/v1/wallets/{walletId}/balance"),
        Read("listWalletBalanceHistory", "/api/v1/wallets/{walletId}/balance-history", new("from", "to", Required: true, MaxRangeDays)),
        Read("listWalletDisplayBalanceHistory", "/api/v1/wallets/{walletId}/display-balance-history", new("from", "to", Required: true, MaxRangeDays)),

        // Operations / transfers
        Read("listOperations", "/api/v1/operations", new("dateFrom", "dateTo", Required: true, MaxRangeDays)),
        Read("getOperation", "/api/v1/operations/{operationId}"),
        Read("listTransfers", "/api/v1/transfers"),
        Read("getTransfer", "/api/v1/transfers/{transferId}"),

        // ReferenceData
        Read("listCurrencies", "/api/v1/currencies"),
        Read("listOperationTypes", "/api/v1/operation-types"),
        Read("getOperationTypeTree", "/api/v1/operation-types/tree"),

        // Reporting
        Read("getTotalAmount", "/api/v1/reporting/total-amount"),
        Read("getFreeFunds", "/api/v1/reporting/free-funds"),
        Read("getDailyFinance", "/api/v1/reporting/daily-finance"),
        Read("getReportingDebtsSummary", "/api/v1/reporting/debts-summary"),
        Read("getFinancialPlan", "/api/v1/reporting/financial-plan"),
        Read("getCashFlowForecast", "/api/v1/reporting/cash-flow-forecast"),
        Read("getSpendingPlansSummary", "/api/v1/reporting/spending-plans"),
        Read("getSpendingPlanPacing", "/api/v1/reporting/spending-plans/{id}"),

        // Saved financial plans and their matrix / rolling forecast
        Read("listSavedFinancialPlans", "/api/v1/financial-plans"),
        Read("getSavedFinancialPlan", "/api/v1/financial-plans/{id}"),
        Read("getFinancialPlanMatrix", "/api/v1/reporting/financial-plans/{id}/matrix"),
        Read("getFinancialPlanRollingForecast", "/api/v1/reporting/financial-plans/{id}/rolling-forecast"),

        // Funds and wallet reservations
        Read("listFunds", "/api/v1/funds"),
        Read("getFund", "/api/v1/funds/{fundId}"),
        Read("listWalletReservations", "/api/v1/funds/wallet-reservations"),
        Read("getWalletReservation", "/api/v1/funds/wallet-reservations/{walletId}"),

        // Debts: a loan carries its schedule and payments.
        Read("listLoans", "/api/v1/loans"),
        Read("getLoan", "/api/v1/loans/{id}"),

        // Budgeting: budgets, their execution and the categories the limits refer to.
        Read("listBudgets", "/api/v1/budgets"),
        Read("getBudget", "/api/v1/budgets/{id}"),
        Read("getBudgetExecution", "/api/v1/budgets/{id}/execution"),
        Read("listExpenseCategories", "/api/v1/expense-categories"),
        Read("getExpenseCategory", "/api/v1/expense-categories/{id}"),
    ];

    private static readonly IReadOnlyDictionary<string, IntegrationOperation> ByOperationId =
        Items.ToDictionary(i => i.OperationId, StringComparer.Ordinal);

    public static IReadOnlyCollection<IntegrationOperation> Operations => Items;

    public static IntegrationOperation? Find(string? operationId) =>
        operationId is not null && ByOperationId.TryGetValue(operationId, out var item) ? item : null;

    private static IntegrationOperation Read(string operationId, string route, IntegrationDateRange? range = null) =>
        new(operationId, HttpMethods.Get, route, IntegrationScopes.Read, range);
}

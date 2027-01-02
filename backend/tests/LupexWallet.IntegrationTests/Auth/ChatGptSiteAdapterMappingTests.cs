using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>
/// #169 verification kit (ADR-0034): the reference tool mapping (docs/integrations/chatgpt-site/tool-mapping.json) executed
/// by <see cref="ReferenceSiteAdapter"/> with a synthetic read-only lwi_ client against synthetic data. The tool outputs are
/// the owner's API values copied as is (expenses = totals.actual.expenseHistorical of the plan, not a sum of operations;
/// Partial/RateMissing/null passed through); errors map to stable tool error codes (400/401/403/404/429/timeout); every call
/// leaves an access-log line with the client, the operationId and the correlation id the tool returns; nothing is written.
/// </summary>
public sealed class ChatGptSiteAdapterMappingTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly TestIntegrationClient Site = TestIntegrationClient.Create("chatgpt-site-test", "WalletChatGPT");

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Amount(JsonNode? money) =>
        decimal.Parse((string)money!["amount"]!, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static async Task<JsonNode> OwnerReadAsync(HttpClient owner, string url)
    {
        var response = await owner.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, $"{url}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static void ShouldBeCopiedFrom(JsonObject data, string field, JsonNode? source, string because) =>
        JsonNode.DeepEquals(data[field], source).Should().BeTrue(
            $"{field} is copied from the API as is ({because}): tool {data[field]?.ToJsonString() ?? "null"}, api {source?.ToJsonString() ?? "null"}");

    private static JsonObject Data(JsonObject result)
    {
        result["error"].Should().BeNull(result.ToJsonString());
        result["httpStatus"]!.GetValue<int>().Should().Be(200);
        ((string?)result["correlationId"]).Should().NotBeNullOrEmpty();
        result["sample"]!.GetValue<bool>().Should().BeFalse();
        ReferenceSiteAdapter.IsHttpSuccessEvidence(result).Should().BeTrue();
        return result["data"]!.AsObject();
    }

    // ---- the four reads + connection test: values copied, no recalculation ----

    [Fact]
    public async Task The_tools_return_the_api_values_as_is_and_expenses_are_the_plan_total_not_a_sum_of_operations()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var today = MultiCurrencyWorld.Today;
        var main = await world.CreateWalletAsync("Основной", (world.Eur, 1000m), (world.Usd, 100m));
        await world.ExpenseAsync(main.Id, world.Eur, 12.34m, date: today);
        await world.ExpenseAsync(main.Id, world.Eur, 7.66m, date: today.AddDays(-2));
        await world.ExpenseAsync(main.Id, world.Eur, 30m, date: today.AddDays(-8)); // outside the period
        await world.SetHistoricalRateAsync(world.Usd, world.Eur, today.AddDays(-1), 0.9m);
        await world.ExpenseAsync(main.Id, world.Usd, 10m, date: today.AddDays(-1)); // 9 EUR at the operation-date rate
        var from = Date(today.AddDays(-5));
        var to = Date(today);

        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site]);
        using var owner = host.ClientWithToken(Fixture.Token);
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());
        var before = await Fixture.DatabaseFingerprintAsync();

        // Currency list: a real request (not sample) — the reference replacement of the mock connection test.
        var currencies = Data(await adapter.CallAsync("wallet_currencies", new Dictionary<string, string> { ["limit"] = "100" }));
        currencies["currencies"]!.AsArray().Should().NotBeEmpty();
        currencies.ContainsKey("pagination").Should().BeTrue();

        // Balance and daily limit: the fields of the owner's daily-finance, untouched.
        var daily = await OwnerReadAsync(owner, "/api/v1/reporting/daily-finance");
        var balance = Data(await adapter.CallAsync("wallet_get_balance"));
        foreach (var (field, source) in new (string, JsonNode?)[]
                 {
                     ("asOf", daily["asOf"]), ("currencyId", daily["currencyId"]), ("total", daily["balances"]!["total"]),
                     ("totalCoverage", daily["balances"]!["totalCoverage"]), ("cash", daily["balances"]!["cash"]),
                     ("reserved", daily["balances"]!["reserved"]), ("free", daily["balances"]!["free"]),
                     ("deficit", daily["balances"]!["deficit"]), ("freeCoverage", daily["balances"]!["freeCoverage"]),
                     ("ratesAsOfDate", daily["ratesAsOfDate"]), ("conversion", daily["conversion"]),
                 })
        {
            ShouldBeCopiedFrom(balance, field, source, "getDailyFinance");
        }

        ((string)balance["currencyId"]!).Should().Be(world.Eur.ToString());
        Amount(balance["cash"]).Should().Be(1000m - 12.34m - 7.66m - 30m + (100m - 10m) * 0.8m);

        var limit = Data(await adapter.CallAsync("wallet_get_daily_limit"));
        ShouldBeCopiedFrom(limit, "dailyLimit", daily["dailyLimit"]!["amount"], "getDailyFinance");
        ShouldBeCopiedFrom(limit, "dailyLimitCoverage", daily["dailyLimit"]!["coverage"], "getDailyFinance");
        ShouldBeCopiedFrom(limit, "limitingFactor", daily["dailyLimit"]!["limitingFactor"], "getDailyFinance");
        ShouldBeCopiedFrom(limit, "daysLeft", daily["daysLeft"], "getDailyFinance");
        ShouldBeCopiedFrom(limit, "availableToMonthEnd", daily["availableToMonthEnd"], "getDailyFinance");
        limit["dailyLimit"].Should().NotBeNull("complete data gives a limit");

        // Expenses for a period: the plan total at the operation-date rate, the same value the owner gets.
        var expenses = Data(await adapter.CallAsync("wallet_get_expenses", new Dictionary<string, string> { ["from"] = from, ["to"] = to }));
        var plan = await OwnerReadAsync(owner, $"/api/v1/reporting/financial-plan?from={from}&to={to}&scope=SpendableIncluded");
        ShouldBeCopiedFrom(expenses, "expense", plan["totals"]!["actual"]!["expenseHistorical"], "getFinancialPlan");
        ShouldBeCopiedFrom(expenses, "expenseAtLatestRates", plan["totals"]!["actual"]!["expense"], "getFinancialPlan");
        ShouldBeCopiedFrom(expenses, "coverage", plan["totals"]!["coverage"], "getFinancialPlan");
        ShouldBeCopiedFrom(expenses, "exclusions", plan["exclusions"], "getFinancialPlan");
        ((string)expenses["from"]!).Should().Be(from);
        ((string)expenses["to"]!).Should().Be(to);
        Amount(expenses["expense"]).Should().Be(12.34m + 7.66m + 9m, "10 USD at the rate of the operation date (0.9), the 30 EUR before the period excluded");
        Amount(expenses["expenseAtLatestRates"]).Should().Be(12.34m + 7.66m + 8m, "the same 10 USD at the latest rate (0.8)");

        // A sum of the operation list would be a different (wrong) number: amounts in different currencies.
        var operations = await OwnerReadAsync(owner, $"/api/v1/operations?dateFrom={from}&dateTo={to}&limit=100");
        var naiveSum = operations["data"]!.AsArray().Sum(o => Math.Abs(Amount(o!["amount"])));
        naiveSum.Should().NotBe(Amount(expenses["expense"]), "the adapter must not sum listOperations");

        // Plan of the current month: totals of the owner's plan with the dashboard scope; freeEnd agrees with daily-finance.
        var monthPlan = await OwnerReadAsync(owner, "/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        var planTool = Data(await adapter.CallAsync("wallet_get_plan"));
        foreach (var field in new[] { "schedule", "forecast", "balances", "coverage" })
        {
            ShouldBeCopiedFrom(planTool, field, monthPlan["totals"]![field], "getFinancialPlan");
        }

        ShouldBeCopiedFrom(planTool, "assumptions", monthPlan["assumptions"], "getFinancialPlan");
        ShouldBeCopiedFrom(planTool, "from", monthPlan["from"], "getFinancialPlan");
        Amount(planTool["balances"]!["freeEnd"]).Should().Be(Amount(daily["freeEnd"]), "openapi: daily-finance freeEnd = plan freeEnd (SpendableIncluded)");

        (await Fixture.DatabaseFingerprintAsync()).Should().Be(before, "the tools only read");
    }

    [Fact]
    public async Task Partial_rate_missing_and_a_null_daily_limit_are_passed_through_not_replaced()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        // USD→EUR only: GBP has no rate at all — total/free in EUR are Partial, the report in GBP is RateMissing.
        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.8m);
        await world.CreateWalletAsync("Основной", (world.Eur, 1000m), (world.Usd, 200m));
        await world.CreateWalletAsync("Фунты", (world.Gbp, 50m));

        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site]);
        using var owner = host.ClientWithToken(Fixture.Token);
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());

        var daily = await OwnerReadAsync(owner, "/api/v1/reporting/daily-finance");
        var balance = Data(await adapter.CallAsync("wallet_get_balance"));
        ShouldBeCopiedFrom(balance, "total", daily["balances"]!["total"], "Partial total");
        ShouldBeCopiedFrom(balance, "totalCoverage", daily["balances"]!["totalCoverage"], "Partial total");
        ((string)balance["totalCoverage"]!["status"]!).Should().Be("Partial");
        balance["totalCoverage"]!["reasons"]!.AsArray().Should().NotBeEmpty("the reasons are passed as is");

        var gbp = new Dictionary<string, string> { ["currencyId"] = world.Gbp.ToString() };
        var dailyGbp = await OwnerReadAsync(owner, $"/api/v1/reporting/daily-finance?currencyId={world.Gbp}");
        var balanceGbp = Data(await adapter.CallAsync("wallet_get_balance", gbp));
        ShouldBeCopiedFrom(balanceGbp, "conversion", dailyGbp["conversion"], "RateMissing");
        ((string)balanceGbp["conversion"]!["status"]!).Should().Be("RateMissing");

        var limitGbp = Data(await adapter.CallAsync("wallet_get_daily_limit", gbp));
        ShouldBeCopiedFrom(limitGbp, "dailyLimit", dailyGbp["dailyLimit"]!["amount"], "null limit");
        ShouldBeCopiedFrom(limitGbp, "dailyLimitCoverage", dailyGbp["dailyLimit"]!["coverage"], "Partial limit");
        limitGbp.ContainsKey("dailyLimit").Should().BeTrue("a null limit is returned as an explicit null, not dropped");
        limitGbp["dailyLimit"].Should().BeNull("without a rate to the report currency the limit is unknown — not 0");
        ((string)limitGbp["dailyLimitCoverage"]!["status"]!).Should().Be("Partial");

        var planGbp = Data(await adapter.CallAsync("wallet_get_plan", gbp));
        var ownerPlanGbp = await OwnerReadAsync(owner, $"/api/v1/reporting/financial-plan?scope=SpendableIncluded&currencyId={world.Gbp}");
        ShouldBeCopiedFrom(planGbp, "coverage", ownerPlanGbp["totals"]!["coverage"], "plan coverage with missing rates");
        ShouldBeCopiedFrom(planGbp, "balances", ownerPlanGbp["totals"]!["balances"], "nullable plan balances");
    }

    // ---- observed Site interface (GPT_FIX 0201): mock is not evidence, four reads = two real tools ----

    [Fact]
    public async Task The_mock_connection_test_calls_no_wallet_operation_and_is_not_http_success_evidence()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        await world.CreateWalletAsync("Основной", (world.Eur, 100m));
        var sink = new CollectingLoggerProvider();
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site], configure: b =>
            b.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(sink)));
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());

        var mock = await adapter.CallObservedAsync("wallet_connection_test");

        mock["operationId"].Should().BeNull();
        mock["sample"]!.GetValue<bool>().Should().BeTrue();
        ReferenceSiteAdapter.IsHttpSuccessEvidence(mock).Should().BeFalse("a sample answer proves no Site → Wallet call");
        sink.Messages.Should().NotContain(m => m.StartsWith("Integration access", StringComparison.Ordinal), "the mock leaves no access-log line");

        // A real read of the observed interface does leave the line — that is the evidence the reconciliation looks for.
        var real = await adapter.CallObservedAsync("wallet_daily_finance");
        ReferenceSiteAdapter.IsHttpSuccessEvidence(real).Should().BeTrue();
        sink.Messages.Should().Contain(m => m.StartsWith("Integration access", StringComparison.Ordinal)
                                            && m.Contains("operation getDailyFinance,") && m.Contains($"correlation {(string)real["correlationId"]!}"));
    }

    [Fact]
    public async Task The_four_reads_are_answered_by_the_two_real_site_tools_with_the_same_values()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var today = MultiCurrencyWorld.Today;
        var main = await world.CreateWalletAsync("Основной", (world.Eur, 1000m), (world.Usd, 100m));
        await world.ExpenseAsync(main.Id, world.Eur, 12.34m, date: today);
        await world.ExpenseAsync(main.Id, world.Usd, 10m, date: today.AddDays(-1));
        var from = Date(today.AddDays(-5));
        var to = Date(today);

        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site]);
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());

        // wallet_daily_finance → balance + daily limit.
        var daily = Data(await adapter.CallObservedAsync("wallet_daily_finance"));
        foreach (var reference in new[] { "wallet_get_balance", "wallet_get_daily_limit" })
        {
            foreach (var (field, value) in Data(await adapter.CallAsync(reference)))
            {
                JsonNode.DeepEquals(adapter.ReferenceOutput(reference, field, daily), value).Should().BeTrue($"{reference}.{field}");
            }
        }

        // wallet_financial_plan with SpendableIncluded and the same from/to → expenses; without dates → plan of the month.
        var period = Data(await adapter.CallObservedAsync("wallet_financial_plan",
            [new("from", from), new("to", to), new("scope", "SpendableIncluded")]));
        foreach (var (field, value) in Data(await adapter.CallAsync("wallet_get_expenses", new Dictionary<string, string> { ["from"] = from, ["to"] = to })))
        {
            JsonNode.DeepEquals(adapter.ReferenceOutput("wallet_get_expenses", field, period), value).Should().BeTrue($"wallet_get_expenses.{field}");
        }

        var month = Data(await adapter.CallObservedAsync("wallet_financial_plan", [new("scope", "SpendableIncluded")]));
        foreach (var (field, value) in Data(await adapter.CallAsync("wallet_get_plan")))
        {
            JsonNode.DeepEquals(adapter.ReferenceOutput("wallet_get_plan", field, month), value).Should().BeTrue($"wallet_get_plan.{field}");
        }

        // walletIds of the observed tool is a real parameter of getFinancialPlan: allowed only with scope=Wallets.
        var wallets = await adapter.CallObservedAsync("wallet_financial_plan",
            [new("from", from), new("to", to), new("scope", "Wallets"), new("walletIds", main.Id.ToString())]);
        wallets["httpStatus"]!.GetValue<int>().Should().Be(200);
        var mixed = await adapter.CallObservedAsync("wallet_financial_plan",
            [new("scope", "SpendableIncluded"), new("walletIds", main.Id.ToString())]);
        mixed["httpStatus"]!.GetValue<int>().Should().Be(400, "walletIds with SpendableIncluded is rejected — leave it out for the reconciliation");
    }

    // ---- errors ----

    [Fact]
    public async Task A_bad_revoked_or_missing_credential_is_unauthorized_without_leaking_the_token()
    {
        var revoked = TestIntegrationClient.Create("chatgpt-site-revoked", enabled: false);
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site, revoked]);
        var mapping = ReferenceSiteAdapter.LoadMapping();

        foreach (var token in new[] { "lwi_chatgpt-site-test_" + new string('B', 43), revoked.Token })
        {
            var result = await new ReferenceSiteAdapter(host.ClientWithToken(token), mapping).CallAsync("wallet_get_balance");
            result["httpStatus"]!.GetValue<int>().Should().Be(401);
            ((string)result["error"]!["code"]!).Should().Be("unauthorized");
            result["data"].Should().BeNull("no values are invented on an error");
            result.ToJsonString().Should().NotContain("lwi_").And.NotContain(Site.SecretSha256);
        }

        var anonymous = await new ReferenceSiteAdapter(host.CreateClient(), mapping).CallAsync("wallet_currencies");
        ((string)anonymous["error"]!["code"]!).Should().Be("unauthorized");
    }

    [Fact]
    public async Task A_tool_mapped_outside_the_allowlist_gets_operation_not_allowed()
    {
        var mapping = ReferenceSiteAdapter.LoadMapping();
        var tool = mapping["tools"]![0]!.AsObject();
        tool["name"] = "rogue_settings";
        tool["operationId"] = "getUserSettings";
        tool["route"] = "/api/v1/settings";

        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site]);
        var result = await new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), mapping).CallAsync("rogue_settings");

        result["httpStatus"]!.GetValue<int>().Should().Be(403);
        ((string)result["error"]!["code"]!).Should().Be("operation_not_allowed");
        ((string)result["error"]!["traceId"]!).Should().Be((string)result["correlationId"]!);
        result["data"].Should().BeNull();
    }

    [Fact]
    public async Task The_rate_limit_is_rate_limited_with_retry_after()
    {
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site], permitLimit: 2);
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());

        Data(await adapter.CallAsync("wallet_currencies"));
        Data(await adapter.CallAsync("wallet_currencies"));
        var limited = await adapter.CallAsync("wallet_currencies");

        limited["httpStatus"]!.GetValue<int>().Should().Be(429);
        ((string)limited["error"]!["code"]!).Should().Be("rate_limited");
        limited["error"]!["retryAfterSeconds"]!.GetValue<int>().Should().BePositive();
    }

    [Fact]
    public async Task A_period_longer_than_366_days_a_missing_primary_wallet_and_bad_input_are_reported_not_filled_in()
    {
        await AuthenticateAsync();
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site]);
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());
        var today = MultiCurrencyWorld.Today;

        // No wallet yet: the reports answer 404, the tool does not return zeros.
        var noWallet = await adapter.CallAsync("wallet_get_daily_limit");
        noWallet["httpStatus"]!.GetValue<int>().Should().Be(404);
        ((string)noWallet["error"]!["code"]!).Should().Be("not_found");
        noWallet["data"].Should().BeNull();

        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        await world.CreateWalletAsync("Основной", (world.Eur, 100m));

        var tooLong = await adapter.CallAsync("wallet_get_expenses",
            new Dictionary<string, string> { ["from"] = Date(today.AddDays(-400)), ["to"] = Date(today) });
        tooLong["httpStatus"]!.GetValue<int>().Should().Be(400);
        ((string)tooLong["error"]!["code"]!).Should().Be("invalid_request");
        ((string?)tooLong["error"]!["type"]).Should().NotBeNullOrEmpty("the problem type is passed through");
        ((string?)tooLong["correlationId"]).Should().NotBeNullOrEmpty("the X-Correlation-Id header links the error to the log line");
        tooLong["data"].Should().BeNull();

        // Strict input: checked before any request.
        foreach (var input in new[]
                 {
                     new Dictionary<string, string> { ["from"] = Date(today) },
                     new Dictionary<string, string> { ["from"] = "2026-1-1", ["to"] = Date(today) },
                     new Dictionary<string, string> { ["from"] = Date(today), ["to"] = Date(today), ["walletIds"] = Guid.NewGuid().ToString() },
                 })
        {
            var invalid = await adapter.CallAsync("wallet_get_expenses", input);
            ((string)invalid["error"]!["code"]!).Should().Be("invalid_input");
            invalid["httpStatus"].Should().BeNull("no request is sent");
        }
    }

    [Fact]
    public async Task A_timeout_is_reported_as_timeout_without_data()
    {
        using var http = new HttpClient(new NeverAnswers()) { BaseAddress = new Uri("https://wallet.invalid"), Timeout = TimeSpan.FromMilliseconds(100) };
        var result = await new ReferenceSiteAdapter(http, ReferenceSiteAdapter.LoadMapping()).CallAsync("wallet_get_balance");

        ((string)result["error"]!["code"]!).Should().Be("timeout");
        result["data"].Should().BeNull();
    }

    // ---- stand check evidence: the access log line matches the tool's correlation id ----

    [Fact]
    public async Task Each_tool_call_leaves_an_access_log_line_with_the_client_the_operation_and_the_correlation_id()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        await world.CreateWalletAsync("Основной", (world.Eur, 100m));
        var sink = new CollectingLoggerProvider();
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Site], configure: b =>
            b.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(sink)));
        var adapter = new ReferenceSiteAdapter(host.ClientWithToken(Site.Token), ReferenceSiteAdapter.LoadMapping());
        var today = MultiCurrencyWorld.Today;

        var calls = new (string Tool, Dictionary<string, string>? Input)[]
        {
            ("wallet_currencies", null),
            ("wallet_get_balance", null),
            ("wallet_get_daily_limit", null),
            ("wallet_get_expenses", new() { ["from"] = Date(today.AddDays(-7)), ["to"] = Date(today) }),
            ("wallet_get_plan", null),
        };
        foreach (var (tool, input) in calls)
        {
            var result = await adapter.CallAsync(tool, input);
            var correlation = (string)result["correlationId"]!;
            var operationId = (string)result["operationId"]!;
            sink.Messages.Should().Contain(
                m => m.StartsWith("Integration access", StringComparison.Ordinal) && m.Contains($"integration {Site.Id} ({Site.Name})")
                     && m.Contains($"operation {operationId},") && m.Contains("→ 200") && m.Contains($"correlation {correlation}"),
                $"{tool}: the Railway log line identifies the stand call");
        }

        sink.Messages.Should().NotContain(m => m.Contains("lwi_") || m.Contains(Site.SecretSha256));
    }

    private sealed class NeverAnswers : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    private sealed class CollectingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => _messages.ToList();

        public ILogger CreateLogger(string categoryName) => new Logger(_messages);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}

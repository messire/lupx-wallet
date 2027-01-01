using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using LupexWallet.Api.E2E;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>
/// Issue #167, ADR-0034: integration credentials over the full HTTP pipeline (real Host, real PostgreSQL). The owner
/// keeps every route; a read credential reaches only allowlisted GET operations and gets the same JSON as the owner; a
/// write credential gets nothing of the owner; every other endpoint — including prod-copy, the e2e clock and
/// destructive routes — is 403 before its handler; invalid/revoked/expired/foreign credentials are 401; the limit is 429.
/// </summary>
public sealed class IntegrationAccessApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly TestIntegrationClient Reader =
        TestIntegrationClient.Create("chatgpt-read", [IntegrationScopes.Read]);

    private static readonly TestIntegrationClient Writer =
        TestIntegrationClient.Create("chatgpt-write", [IntegrationScopes.Write]);

    private WebApplicationFactory<Program> StandardHost() =>
        IntegrationAccessTestSupport.HostWith(Fixture, [Reader, Writer]);

    // ---- owner ----

    [Fact]
    public async Task Owner_keeps_access_to_every_route_including_non_allowlisted_reads_and_writes()
    {
        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);

        (await owner.GetAsync("/api/v1/settings")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await owner.PostAsJsonAsync("/api/v1/wallet-types", new { Name = "Наличные" });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Without_a_token_the_api_is_401_and_health_stays_anonymous()
    {
        await using var host = StandardHost();
        using var anonymous = host.CreateClient();

        (await anonymous.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var integration = host.ClientWithToken(Reader.Token);
        (await integration.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- read credential: same JSON as the owner ----

    [Fact]
    public async Task Read_credential_gets_the_same_json_as_the_owner_on_allowlisted_routes_including_partial_and_rate_missing()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        // USD→EUR only: GBP has no rate at all — total/free in EUR are Partial, a report in GBP is RateMissing.
        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.8m);
        var main = await world.CreateWalletAsync("Основной", (world.Eur, 1000m), (world.Usd, 200m));
        var pounds = await world.CreateWalletAsync("Фунты", (world.Gbp, 50m));
        var expense = await world.ExpenseAsync(main.Id, world.Eur, 12.34m);
        await world.IncomeAsync(main.Id, world.Usd, 5m);
        var transfer = await world.PostTransferAsync(main.Account(world.Eur).Id, 10m, targetAccountId: main.Account(world.Usd).Id, targetAmount: 12.5m);
        transfer.StatusCode.Should().Be(HttpStatusCode.Created, await transfer.Content.ReadAsStringAsync());
        var transferId = (await transfer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var fund = await Client.CreateFundAsync(world.Eur, 300m, name: "Отпуск");
        var loan = await Client.CreateLoanAsync("Банк", world.Eur, 100m, numberOfPayments: 3);
        var today = MultiCurrencyWorld.Today;
        var from = today.AddDays(-30).ToString("yyyy-MM-dd");
        var to = today.ToString("yyyy-MM-dd");

        string[] routes =
        [
            "/api/v1/wallets",
            $"/api/v1/wallets/{main.Id}",
            $"/api/v1/wallets/{pounds.Id}",
            $"/api/v1/wallets/{main.Id}/balance",
            $"/api/v1/wallets/{main.Id}/balance-history?from={from}&to={to}",
            $"/api/v1/wallets/{main.Id}/display-balance-history?from={from}&to={to}",
            $"/api/v1/operations?dateFrom={from}&dateTo={to}",
            $"/api/v1/operations?dateFrom={from}&dateTo={to}&walletId={main.Id}&limit=1",
            $"/api/v1/operations/{expense.Id}",
            "/api/v1/transfers",
            $"/api/v1/transfers/{transferId}",
            "/api/v1/currencies",
            "/api/v1/operation-types",
            "/api/v1/operation-types/tree",
            "/api/v1/reporting/total-amount",
            "/api/v1/reporting/free-funds",
            "/api/v1/reporting/daily-finance",
            $"/api/v1/reporting/daily-finance?currencyId={world.Gbp}",
            "/api/v1/reporting/debts-summary",
            $"/api/v1/reporting/financial-plan?from={today:yyyy-MM}-01&to={today.AddMonths(1):yyyy-MM}-01",
            "/api/v1/reporting/cash-flow-forecast?months=3",
            "/api/v1/reporting/spending-plans",
            "/api/v1/financial-plans",
            "/api/v1/funds",
            $"/api/v1/funds/{fund.Id}",
            "/api/v1/funds/wallet-reservations",
            $"/api/v1/funds/wallet-reservations/{main.Id}",
            "/api/v1/loans",
            $"/api/v1/loans/{loan.Id}",
            "/api/v1/budgets",
            "/api/v1/expense-categories",
        ];

        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);
        using var integration = host.ClientWithToken(Reader.Token);
        var sawPartial = false;
        var sawRateMissing = false;
        foreach (var route in routes)
        {
            var ownerResponse = await owner.GetAsync(route);
            var integrationResponse = await integration.GetAsync(route);
            var ownerBody = await ownerResponse.Content.ReadAsStringAsync();
            var integrationBody = await integrationResponse.Content.ReadAsStringAsync();

            ownerResponse.StatusCode.Should().Be(HttpStatusCode.OK, $"{route}: {ownerBody}");
            integrationResponse.StatusCode.Should().Be(HttpStatusCode.OK, $"{route}: {integrationBody}");
            integrationBody.Should().Be(ownerBody, route);
            integrationResponse.Headers.Contains(IntegrationProblems.CorrelationHeader).Should().BeTrue(route);
            sawPartial |= ownerBody.Contains("\"Partial\"", StringComparison.Ordinal);
            sawRateMissing |= ownerBody.Contains("\"RateMissing\"", StringComparison.Ordinal);
        }

        sawPartial.Should().BeTrue("a GBP wallet without a rate makes the totals partial");
        sawRateMissing.Should().BeTrue("a report in GBP without any rate is RateMissing");
    }

    [Fact]
    public async Task Integration_reads_do_not_change_any_data_or_write_audit()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Основной", (world.Eur, 100m));
        await world.ExpenseAsync(wallet.Id, world.Eur, 1m);
        var before = await Fixture.DatabaseFingerprintAsync();

        await using var host = StandardHost();
        using var integration = host.ClientWithToken(Reader.Token);
        var to = MultiCurrencyWorld.Today;
        foreach (var route in new[]
                 {
                     "/api/v1/wallets", $"/api/v1/wallets/{wallet.Id}/balance", "/api/v1/reporting/daily-finance",
                     "/api/v1/reporting/total-amount", "/api/v1/reporting/free-funds", "/api/v1/reporting/cash-flow-forecast",
                     $"/api/v1/operations?dateFrom={to.AddDays(-5):yyyy-MM-dd}&dateTo={to:yyyy-MM-dd}", "/api/v1/funds", "/api/v1/loans",
                     "/api/v1/budgets", "/api/v1/financial-plans", "/api/v1/reporting/spending-plans",
                 })
        {
            (await integration.GetAsync(route)).StatusCode.Should().Be(HttpStatusCode.OK, route);
        }

        (await Fixture.DatabaseFingerprintAsync()).Should().Be(before);
    }

    // ---- deny-by-default over every endpoint of the application ----

    [Fact]
    public async Task Every_endpoint_outside_the_allowlist_is_403_for_read_and_write_credentials_without_running_the_handler()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        await world.CreateWalletAsync("Основной", (world.Eur, 100m));
        // The stand with every optional surface: e2e clock and prod-copy (with a source that would fail if ever used).
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Reader, Writer], configure: b =>
        {
            b.UseSetting(E2EClock.FlagKey, "true");
            b.UseSetting("ProdCopy:Enabled", "true");
            b.UseSetting("ProdCopy:SourceConnectionString", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none");
            b.UseSetting("RAILWAY_ENVIRONMENT_NAME", "staging");
        });
        using var reader = host.ClientWithToken(Reader.Token);
        using var writer = host.ClientWithToken(Writer.Token);
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (Endpoint: e, Method: m)))
            .Where(x => x.Endpoint.RoutePattern.RawText != "/health")
            .ToList();
        var before = await Fixture.DatabaseFingerprintAsync();

        endpoints.Should().Contain(x => x.Endpoint.RoutePattern.RawText!.Contains("maintenance/prod-copy"));
        endpoints.Should().Contain(x => x.Endpoint.RoutePattern.RawText!.Contains("e2e/clock"));
        endpoints.Should().Contain(x => x.Endpoint.RoutePattern.RawText!.Contains("auth/login"));
        var checkedDenied = 0;
        var checkedAllowed = 0;
        foreach (var (endpoint, method) in endpoints)
        {
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
            var url = Concrete(endpoint.RoutePattern.RawText!);
            var allowlisted = IntegrationAllowlist.Find(name) is { } op && HttpMethods.Equals(op.Method, method);

            var writerResponse = await SendAsync(writer, method, url);
            writerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"write credential: {method} {url} ({name})");
            await AssertSafeProblemAsync(writerResponse);

            var readerResponse = await SendAsync(reader, method, url);
            if (allowlisted)
            {
                readerResponse.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, $"{method} {url} ({name}) is allowlisted");
                readerResponse.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
                checkedAllowed++;
            }
            else
            {
                readerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"read credential: {method} {url} ({name})");
                await AssertSafeProblemAsync(readerResponse);
                checkedDenied++;
            }
        }

        checkedAllowed.Should().Be(IntegrationAllowlist.Operations.Count, "every allowlisted operationId exists in the application");
        checkedDenied.Should().BeGreaterThan(100);
        host.Services.GetRequiredService<ControllableTimeProvider>().GetUtcNow().Should()
            .BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), "the e2e clock PUT never ran");
        (await Fixture.DatabaseFingerprintAsync()).Should().Be(before, "no denied handler ran");
    }

    [Theory]
    [InlineData("POST", "/api/v1/auth/login")]
    [InlineData("POST", "/api/v1/maintenance/prod-copy")]
    [InlineData("PUT", "/api/v1/e2e/clock")]
    [InlineData("POST", "/api/v1/operations")]
    [InlineData("PATCH", "/api/v1/settings")]
    [InlineData("GET", "/api/v1/settings")]
    [InlineData("GET", "/api/v1/audit-entries?entityType=Wallet&entityId=00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/exchange-rates/refresh")]
    [InlineData("GET", "/api/v1/exchange-rates/latest")]
    [InlineData("DELETE", "/api/v1/wallets/00000000-0000-0000-0000-000000000001")]
    public async Task Attacks_on_owner_auth_maintenance_clock_and_destructive_routes_are_403(string method, string url)
    {
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Reader, Writer], configure: b =>
        {
            b.UseSetting(E2EClock.FlagKey, "true");
            b.UseSetting("ProdCopy:Enabled", "true");
            b.UseSetting("ProdCopy:SourceConnectionString", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none");
            b.UseSetting("RAILWAY_ENVIRONMENT_NAME", "staging");
        });

        foreach (var token in new[] { Reader.Token, Writer.Token })
        {
            using var client = host.ClientWithToken(token);
            var response = await SendAsync(client, method, url, """{"password":"ChangeMe123!","utcNow":"2030-01-01T00:00:00Z"}""");
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await response.Content.ReadAsStringAsync()).Should().NotContain("token");
        }
    }

    // ---- credential failures ----

    [Fact]
    public async Task Revoked_disabled_expired_unknown_malformed_and_wrong_secret_credentials_are_401_with_a_safe_body()
    {
        var revoked = TestIntegrationClient.Create("revoked", [IntegrationScopes.Read], enabled: false);
        var expired = TestIntegrationClient.Create("expired", [IntegrationScopes.Read], expiresAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        var noScopes = TestIntegrationClient.Create("no-scopes", ["admin"]);
        var unknown = TestIntegrationClient.Create("unknown", [IntegrationScopes.Read]);
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Reader, revoked, expired, noScopes]);
        var wrongSecret = "lwi_chatgpt-read_" + new string('A', 43);

        foreach (var token in new[]
                 {
                     revoked.Token, expired.Token, noScopes.Token, unknown.Token, wrongSecret, "lwi_", "lwi_chatgpt-read", "lwi_chatgpt-read_short",
                     "lwi__" + new string('A', 43), "lwi_bad id_" + new string('A', 43), "lwi_chatgpt-read_" + new string('!', 43),
                 })
        {
            using var client = host.ClientWithToken(token);
            var response = await client.GetAsync("/api/v1/wallets");
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, token);
            var body = await response.Content.ReadAsStringAsync();
            body.Should().NotContain(token).And.NotContain("lwi_").And.NotContain(Reader.SecretSha256)
                .And.NotContainAny("Expired", "ClientDisabled", "UnknownClient", "InvalidSecret");
        }
    }

    [Fact]
    public async Task A_credential_expired_by_the_application_clock_is_401()
    {
        var soon = TestIntegrationClient.Create("soon", [IntegrationScopes.Read], expiresAt: DateTimeOffset.UtcNow.AddDays(1));
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [soon]);
        using var client = host.ClientWithToken(soon.Token);
        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);

        Fixture.Factory.Clock.SetUtcNow(DateTimeOffset.UtcNow.AddDays(2));

        (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Integrations_disabled_globally_reject_every_token_and_are_disabled_by_default()
    {
        await using (var disabled = IntegrationAccessTestSupport.HostWith(Fixture, [Reader], enabled: false))
        {
            using var client = disabled.ClientWithToken(Reader.Token);
            (await client.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // The collection host has no Integrations settings at all — the default.
        using var plain = Fixture.Factory.CreateClient();
        plain.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Reader.Token);
        (await plain.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Staging_and_production_credentials_are_isolated()
    {
        var staging = TestIntegrationClient.Create("chatgpt", [IntegrationScopes.Read]);
        var production = TestIntegrationClient.Create("chatgpt", [IntegrationScopes.Read]);
        await using var stagingHost = IntegrationAccessTestSupport.HostWith(Fixture, [staging]);
        await using var productionHost = IntegrationAccessTestSupport.HostWith(Fixture, [production]);

        (await stagingHost.ClientWithToken(staging.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await productionHost.ClientWithToken(production.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await stagingHost.ClientWithToken(production.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await productionHost.ClientWithToken(staging.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Rotation_accepts_only_the_new_secret()
    {
        var old = TestIntegrationClient.Create("chatgpt", [IntegrationScopes.Read]);
        var rotated = TestIntegrationClient.Create("chatgpt", [IntegrationScopes.Read]);
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [rotated]);

        (await host.ClientWithToken(old.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await host.ClientWithToken(rotated.Token).GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_integration_token_is_not_accepted_as_an_owner_jwt_and_an_owner_jwt_is_not_an_integration()
    {
        await using var host = StandardHost();
        using var integration = host.ClientWithToken(Reader.Token);
        (await integration.GetAsync("/api/v1/settings")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A forged "lwi_" prefix in front of the owner JWT goes to the integration scheme and fails there.
        using var forged = host.ClientWithToken("lwi_" + Fixture.Token);
        (await forged.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- request limits ----

    [Fact]
    public async Task Integration_requests_are_bounded_but_the_owner_is_not_affected()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Основной", (world.Eur, 100m));
        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);
        using var integration = host.ClientWithToken(Reader.Token);

        string[] bounded =
        [
            "/api/v1/operations",
            "/api/v1/operations?dateFrom=2020-01-01&dateTo=2026-12-31",
            $"/api/v1/wallets/{wallet.Id}/balance-history?from=2020-01-01&to=2026-12-31",
            "/api/v1/wallets?limit=1000",
            "/api/v1/wallets?limit=0",
            "/api/v1/transfers?cursor=" + new string('a', 600),
            "/api/v1/operations?dateFrom=2026-01-01&dateTo=2026-01-31&search=" + new string('x', 101),
            "/api/v1/reporting/financial-plan?" + string.Join('&', Enumerable.Range(0, 21).Select(_ => $"walletIds={Guid.NewGuid()}")),
        ];
        foreach (var route in bounded)
        {
            var response = await integration.GetAsync(route);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, route);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("type").GetString().Should().Be("https://lupexwallet/errors/integration-request-limit");
            problem.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
        }

        (await owner.GetAsync("/api/v1/operations")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.GetAsync("/api/v1/wallets?limit=1000")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await integration.GetAsync("/api/v1/operations?dateFrom=2025-01-01&dateTo=2025-12-31")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Rate_limit_is_per_integration_and_answers_429_with_retry_after()
    {
        var other = TestIntegrationClient.Create("other", [IntegrationScopes.Read]);
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Reader, other], permitLimit: 3);
        using var integration = host.ClientWithToken(Reader.Token);
        using var second = host.ClientWithToken(other.Token);
        using var owner = host.ClientWithToken(Fixture.Token);

        for (var i = 0; i < 3; i++)
        {
            (await integration.GetAsync("/api/v1/currencies")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var limited = await integration.GetAsync("/api/v1/currencies");
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();
        var body = await limited.Content.ReadAsStringAsync();
        body.Should().Contain("integration-rate-limit").And.NotContain(Reader.Token);

        (await second.GetAsync("/api/v1/currencies")).StatusCode.Should().Be(HttpStatusCode.OK, "the limit is per integration id");
        for (var i = 0; i < 5; i++)
        {
            (await owner.GetAsync("/api/v1/currencies")).StatusCode.Should().Be(HttpStatusCode.OK, "the owner is not limited");
        }
    }

    [Fact]
    public async Task Access_is_logged_with_the_integration_and_operation_but_without_the_token_or_query()
    {
        var sink = new CollectingLoggerProvider();
        await using var host = IntegrationAccessTestSupport.HostWith(Fixture, [Reader], configure: b =>
            b.ConfigureServices(services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(sink)));
        using var integration = host.ClientWithToken(Reader.Token);
        using var invalid = host.ClientWithToken("lwi_chatgpt-read_" + new string('B', 43));

        (await integration.GetAsync("/api/v1/currencies?limit=5")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await integration.GetAsync("/api/v1/settings")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await invalid.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var access = sink.Messages.Where(m => m.StartsWith("Integration access", StringComparison.Ordinal)).ToList();
        access.Should().Contain(m => m.Contains("chatgpt-read") && m.Contains("listCurrencies") && m.Contains("→ 200"));
        access.Should().Contain(m => m.Contains("getUserSettings") && m.Contains("→ 403"));
        access.Should().Contain(m => m.Contains("(unauthenticated)") && m.Contains("→ 401") && m.Contains("InvalidSecret"));
        sink.Messages.Should().NotContain(m => m.Contains("lwi_") || m.Contains(Reader.SecretSha256) || m.Contains("limit=5"));
    }

    private sealed class CollectingLoggerProvider : Microsoft.Extensions.Logging.ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => _messages.ToList();

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Logger(_messages);

        public void Dispose()
        {
        }

        private sealed class Logger(System.Collections.Concurrent.ConcurrentQueue<string> messages) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
        }
    }

    // ---- audit actor ----

    [Fact]
    public async Task A_command_under_the_integration_actor_is_audited_as_the_integration_with_cascades_and_old_kinds_unchanged()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Основной", (world.Eur, 100m));

        await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IAuditActorAccessor>().SetIntegrationActor("chatgpt-write", "WalletChatGPT", "draft-42");
            var recorder = scope.ServiceProvider.GetRequiredService<LupexWallet.Operations.Application.IOperationRecorder>();
            await recorder.RecordAsync(new LupexWallet.Operations.Application.OperationRecordRequest(
                new LupexWallet.SharedKernel.WalletId(wallet.Id), new LupexWallet.SharedKernel.OperationTypeId(world.ExpenseTypeId),
                new LupexWallet.SharedKernel.CurrencyId(world.Eur), 7m, MultiCurrencyWorld.Today, Parts: null), CancellationToken.None);
        }

        var operations = await Client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/operations?walletId={wallet.Id}&kind=Expense");
        var operationId = operations.GetProperty("data")[0].GetProperty("id").GetGuid();
        var operationAudit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=Operation&entityId={operationId}");
        var created = operationAudit.GetProperty("data")[0];
        created.GetProperty("actorKind").GetString().Should().Be("Integration");
        created.GetProperty("actorIntegrationId").GetString().Should().Be("chatgpt-write");
        created.GetProperty("actorIntegrationName").GetString().Should().Be("WalletChatGPT");
        created.GetProperty("correlationId").GetString().Should().Be("draft-42");

        // The cascade of the same scope (balance history of the wallet) inherits the integration.
        var walletAudit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=BalanceSnapshot&entityId={wallet.Id}&limit=100");
        var cascade = walletAudit.GetProperty("data").EnumerateArray().Where(e => e.GetProperty("actorKind").GetString() == "Integration").ToList();
        cascade.Should().NotBeEmpty();
        cascade.Should().OnlyContain(e => e.GetProperty("actorIntegrationId").GetString() == "chatgpt-write");

        // Owner entries stay User with the new fields null.
        var walletCreated = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=Wallet&entityId={wallet.Id}");
        var userEntry = walletCreated.GetProperty("data").EnumerateArray().Last();
        userEntry.GetProperty("actorKind").GetString().Should().Be("User");
        userEntry.GetProperty("actorIntegrationId").ValueKind.Should().Be(JsonValueKind.Null);
        userEntry.GetProperty("correlationId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_database_keeps_integration_rows_consistent_and_append_only()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO audit.audit_entries (id, entity_type, entity_id, action, occurred_at, actor_kind) " +
            "VALUES (gen_random_uuid(), 'Wallet', gen_random_uuid(), 'Created', now(), 'Integration')";
        var act = async () => await command.ExecuteNonQueryAsync();
        await act.Should().ThrowAsync<Npgsql.PostgresException>().Where(e => e.ConstraintName == "ck_audit_entries_actor_integration");
    }

    // ---- helpers ----

    private static readonly Regex RouteParameter = new(@"\{(?<name>[^}:]+)(:(?<constraint>[^}]+))?\}", RegexOptions.Compiled);

    private static string Concrete(string template) =>
        RouteParameter.Replace(template, m => m.Groups["constraint"].Value switch
        {
            "guid" => "00000000-0000-0000-0000-00000000abcd",
            "int" => "1",
            _ => m.Groups["name"].Value switch
            {
                "month" => "2026-01",
                "date" => "2026-01-15",
                _ => "x",
            },
        }) + (template.EndsWith("balance-history", StringComparison.Ordinal) ? "?from=2026-01-01&to=2026-01-31" : string.Empty)
           + (template == "/api/v1/operations/" || template == "/api/v1/operations" ? "?dateFrom=2026-01-01&dateTo=2026-01-31" : string.Empty);

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string url, string body = "{}")
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return client.SendAsync(request);
    }

    private static async Task AssertSafeProblemAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain("lwi_").And.NotContain(Reader.SecretSha256).And.NotContain(Writer.SecretSha256);
    }
}

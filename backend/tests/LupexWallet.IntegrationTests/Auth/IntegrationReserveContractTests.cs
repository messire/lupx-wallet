using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>
/// #167/#169 reconciliation with the reserve contracts of #156–#161 (ADR-0032, ADR-0034): a synthetic read-only lwi_
/// credential configured in the test host reads synthetic data through the allowlisted GET operations and gets the
/// reserve/coverage/primary-account fields as documented in docs/api/openapi.yaml — whole-wallet positions with a null
/// accountId, partial coverage (parts + deficit), a pair without a rate with its amount, exact decimal strings (0.1 + 0.2,
/// 8 decimals, JPY without decimals), stable cursor pagination of the list reads; writes of the same credential stay 403.
/// </summary>
public sealed class IntegrationReserveContractTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly TestIntegrationClient Reader = TestIntegrationClient.Create("chatgpt-recon");

    private static readonly Regex DecimalString = new(@"^-?\d+(\.\d+)?$", RegexOptions.Compiled);

    private WebApplicationFactory<Program> StandardHost() => IntegrationAccessTestSupport.HostWith(Fixture, [Reader]);

    private async Task ReserveAsync(Guid fundId, Guid walletId, Guid? accountId, Guid currencyId, decimal amount)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ReserveFundCommand(fundId, accountId, amount, walletId, currencyId));
    }

    private async Task DeleteLatestRateAsync(Guid from, Guid to)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var delete = new NpgsqlCommand(
            "DELETE FROM exchange_rates.latest_exchange_rates WHERE (from_currency_id = @f AND to_currency_id = @t) OR (from_currency_id = @t AND to_currency_id = @f)",
            connection);
        delete.Parameters.AddWithValue("f", from);
        delete.Parameters.AddWithValue("t", to);
        await delete.ExecuteNonQueryAsync();
    }

    /// <summary>GET by the owner and by the integration: both 200 and byte-identical bodies; returns the parsed body.</summary>
    private static async Task<JsonElement> ReadSameAsOwnerAsync(HttpClient owner, HttpClient integration, string route)
    {
        var ownerResponse = await owner.GetAsync(route);
        var integrationResponse = await integration.GetAsync(route);
        var ownerBody = await ownerResponse.Content.ReadAsStringAsync();
        var integrationBody = await integrationResponse.Content.ReadAsStringAsync();
        ownerResponse.StatusCode.Should().Be(HttpStatusCode.OK, $"{route}: {ownerBody}");
        integrationResponse.StatusCode.Should().Be(HttpStatusCode.OK, $"{route}: {integrationBody}");
        integrationBody.Should().Be(ownerBody, route);
        return JsonDocument.Parse(integrationBody).RootElement.Clone();
    }

    private static decimal Amount(JsonElement money)
    {
        var text = money.GetProperty("amount").GetString()!;
        DecimalString.IsMatch(text).Should().BeTrue($"money is a plain decimal string, got '{text}'");
        return decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    private static string AmountText(JsonElement money) => money.GetProperty("amount").GetString()!;

    private static JsonElement Allocation(JsonElement fund, Func<JsonElement, bool> predicate) =>
        fund.GetProperty("allocations").EnumerateArray().Single(predicate);

    private static bool IsNullAccount(JsonElement allocation) =>
        allocation.GetProperty("accountId").ValueKind == JsonValueKind.Null;

    // ---- Partial coverage, RateMissing pair + amount, whole-wallet positions, primary account ----

    [Fact]
    public async Task Reserve_reads_serialize_partial_coverage_rate_missing_pairs_and_whole_wallet_positions()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        await world.SetLatestRateAsync(world.Gbp, world.Usd, 1.25m);

        // Wallet A (USD primary account): a general EUR position of 700 covered by EUR 500 + USD 220; raising EUR→USD to
        // 1.60 leaves 12.5 EUR uncovered (partial coverage: parts + deficit).
        var walletA = await world.CreateWalletAsync("Основной", (world.Usd, 300m), (world.Eur, 500m));
        var vacation = await Client.CreateFundAsync(world.Eur, 5000m, name: "Отпуск");
        await ReserveAsync(vacation.Id, walletA.Id, null, world.Eur, 700m);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.60m);

        // Wallet B (USD only): a general GBP position of 40, then the GBP↔USD rate disappears — RateMissing with the amount.
        var walletB = await world.CreateWalletAsync("Резервный", (world.Usd, 1000m));
        var pounds = await Client.CreateFundAsync(world.Gbp, 1000m, name: "Фунты");
        await ReserveAsync(pounds.Id, walletB.Id, null, world.Gbp, 40m);
        await DeleteLatestRateAsync(world.Gbp, world.Usd);

        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);
        using var integration = host.ClientWithToken(Reader.Token);

        // Fund card: a whole-wallet position with a null accountId, partial coverage in both currencies and a deficit.
        var vacationCard = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/{vacation.Id}");
        var general = Allocation(vacationCard, IsNullAccount);
        general.GetProperty("walletId").GetGuid().Should().Be(walletA.Id);
        general.GetProperty("amount").GetProperty("currencyId").GetGuid().Should().Be(world.Eur);
        AmountText(general.GetProperty("amount")).Should().Be("700");
        Amount(general.GetProperty("deficit")).Should().Be(12.5m, "200 EUR at 1.60 need 320 USD, the USD account has 300");
        general.GetProperty("deficit").GetProperty("currencyId").GetGuid().Should().Be(world.Eur);
        general.GetProperty("missingRates").GetArrayLength().Should().Be(0);
        var parts = general.GetProperty("coverage").EnumerateArray()
            .Select(p => (Account: p.GetProperty("accountId").GetGuid(), Amount: Amount(p.GetProperty("amount")),
                Currency: p.GetProperty("amount").GetProperty("currencyId").GetGuid(), Position: Amount(p.GetProperty("positionAmount"))))
            .ToList();
        parts.Should().BeEquivalentTo(new[]
        {
            (Account: walletA.Account(world.Eur).Id, Amount: 500m, Currency: world.Eur, Position: 500m),
            (Account: walletA.Account(world.Usd).Id, Amount: 300m, Currency: world.Usd, Position: 187.5m),
        });

        // Wallet reservation: the full value once, the general deficit in the wallet currency, no missing pairs.
        var reservationA = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/wallet-reservations/{walletA.Id}");
        reservationA.GetProperty("currencyId").GetGuid().Should().Be(world.Usd);
        Amount(reservationA.GetProperty("reserved")).Should().Be(1120m, "700 EUR × 1.60");
        Amount(reservationA.GetProperty("generalDeficit")).Should().Be(20m);
        Amount(reservationA.GetProperty("deficit")).Should().Be(20m);
        reservationA.GetProperty("missingRates").GetArrayLength().Should().Be(0);

        // RateMissing: the pair and the unvalued amount on the position, the wallet and in free-funds; the reserve is not zero.
        var poundsCard = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/{pounds.Id}");
        var unvalued = Allocation(poundsCard, IsNullAccount);
        AmountText(unvalued.GetProperty("amount")).Should().Be("40");
        var positionPair = unvalued.GetProperty("missingRates").EnumerateArray().Single();
        positionPair.GetProperty("fromCurrencyId").GetGuid().Should().Be(world.Gbp);
        positionPair.GetProperty("toCurrencyId").GetGuid().Should().Be(world.Usd);
        AmountText(positionPair.GetProperty("amount")).Should().Be("40");
        positionPair.GetProperty("amount").GetProperty("currencyId").GetGuid().Should().Be(world.Gbp);

        var reservationB = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/wallet-reservations/{walletB.Id}");
        var walletPair = reservationB.GetProperty("missingRates").EnumerateArray().Single();
        (walletPair.GetProperty("fromCurrencyId").GetGuid(), walletPair.GetProperty("toCurrencyId").GetGuid()).Should().Be((world.Gbp, world.Usd));
        Amount(walletPair.GetProperty("amount")).Should().Be(40m);

        var freeFunds = await ReadSameAsOwnerAsync(owner, integration, "/api/v1/reporting/free-funds");
        var reportPair = freeFunds.GetProperty("reserveMissingRates").EnumerateArray().Single();
        reportPair.GetProperty("walletId").GetGuid().Should().Be(walletB.Id);
        (reportPair.GetProperty("fromCurrencyId").GetGuid(), reportPair.GetProperty("toCurrencyId").GetGuid()).Should().Be((world.Gbp, world.Usd));
        Amount(reportPair.GetProperty("amount")).Should().Be(40m);
        var walletBFree = freeFunds.GetProperty("wallets").EnumerateArray().Single(w => w.GetProperty("walletId").GetGuid() == walletB.Id);
        walletBFree.GetProperty("reserveMissingRates").GetArrayLength().Should().Be(1);

        // Primary account (ADR-0032 §1) and the reserve views in the list reads.
        var walletRead = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/wallets/{walletA.Id}");
        walletRead.GetProperty("primaryAccountId").GetGuid().Should().Be(walletA.Account(world.Usd).Id);
        var reservations = await ReadSameAsOwnerAsync(owner, integration, "/api/v1/funds/wallet-reservations");
        reservations.EnumerateArray().Select(r => r.GetProperty("walletId").GetGuid()).Should().Contain(new[] { walletA.Id, walletB.Id });
        var funds = await ReadSameAsOwnerAsync(owner, integration, "/api/v1/funds");
        funds.GetProperty("data").EnumerateArray().SelectMany(f => f.GetProperty("allocations").EnumerateArray())
            .Count(IsNullAccount).Should().Be(2);

        // The daily limit: reserved = the full value once (1120 = 700 EUR × 1.60), the reserve pair without a rate makes free and
        // the limit Partial with the pair and the amount named (#160), the limit itself is null — not computed as if the reserve were 0.
        var daily = await ReadSameAsOwnerAsync(owner, integration, "/api/v1/reporting/daily-finance");
        var balances = daily.GetProperty("balances");
        AmountText(balances.GetProperty("reserved")).Should().Be("1120.00");
        Amount(balances.GetProperty("deficit")).Should().Be(20m);
        balances.GetProperty("freeCoverage").GetProperty("status").GetString().Should().Be("Partial");
        balances.GetProperty("freeCoverage").GetProperty("reasons")[0].GetString().Should().Contain("GBP→USD").And.Contain("40 GBP");
        daily.GetProperty("dailyLimit").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null);
        daily.GetProperty("dailyLimit").GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");

        // The openapi schemas describe exactly what the integration receives.
        OpenApiSchemas.AssertMatches("FundAllocation", general);
        OpenApiSchemas.AssertMatches("FundAllocation", unvalued);
        OpenApiSchemas.AssertMatches("ReserveMissingRate", positionPair);
        OpenApiSchemas.AssertMatches("Money", positionPair.GetProperty("amount"));
        OpenApiSchemas.AssertMatches("WalletReservation", reservationA);
        OpenApiSchemas.AssertMatches("WalletReservation", reservationB);
        foreach (var account in reservationA.GetProperty("accounts").EnumerateArray())
        {
            OpenApiSchemas.AssertMatches("AccountReservation", account);
        }

        OpenApiSchemas.AssertMatches("FreeFunds", freeFunds);
        OpenApiSchemas.AssertMatches("WalletFreeFunds", walletBFree);
        OpenApiSchemas.AssertMatches("ReportingReserveMissingRate", reportPair);
        OpenApiSchemas.AssertMatches("ReportingReserveMissingRate", walletBFree.GetProperty("reserveMissingRates")[0]);
        OpenApiSchemas.AssertMatches("Wallet", walletRead);
        OpenApiSchemas.AssertMatches("Fund", vacationCard);
    }

    // ---- precision ----

    [Fact]
    public async Task Decimal_amounts_keep_their_exact_value_0_1_plus_0_2_eight_decimals_and_jpy_without_decimals()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        var primary = await world.CreateWalletAsync("Основной", (world.Eur, 10m));

        // 0.1 + 0.2 on one whole-wallet position (binary floating point would give 0.30000000000000004).
        var tenths = await Client.CreateFundAsync(world.Eur, 1m, name: "Десятые");
        await ReserveAsync(tenths.Id, primary.Id, null, world.Eur, 0.1m);
        await ReserveAsync(tenths.Id, primary.Id, null, world.Eur, 0.2m);

        // 8 decimals (a crypto-like currency) and JPY (no minor unit).
        var btc = await Client.CreateCurrencyAsync("BTC", "Биткоин");
        var jpy = await Client.CreateCurrencyAsync("JPY", "Иена");
        var crypto = await Client.CreateWalletAsync(1.23456789m, MultiCurrencyWorld.Today.AddDays(-10), "Крипто", currencyCode: "BTC");
        var yen = await Client.CreateWalletAsync(150000m, MultiCurrencyWorld.Today.AddDays(-10), "Иены", currencyCode: "JPY");
        var satoshi = await world.PostOperationAsync(crypto.Id, world.ExpenseTypeId, btc.Id, 0.00000001m);
        satoshi.StatusCode.Should().Be(HttpStatusCode.Created, await satoshi.Content.ReadAsStringAsync());
        var sushi = await world.PostOperationAsync(yen.Id, world.ExpenseTypeId, jpy.Id, 1500m);
        sushi.StatusCode.Should().Be(HttpStatusCode.Created, await sushi.Content.ReadAsStringAsync());
        var cold = await Client.CreateFundAsync(btc.Id, 1m, name: "Холодный");
        await ReserveAsync(cold.Id, crypto.Id, crypto.Id, btc.Id, 0.12345678m);
        var trip = await Client.CreateFundAsync(jpy.Id, 500000m, name: "Токио");
        await ReserveAsync(trip.Id, yen.Id, yen.Id, jpy.Id, 12345m);

        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);
        using var integration = host.ClientWithToken(Reader.Token);

        var tenthsCard = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/{tenths.Id}");
        AmountText(Allocation(tenthsCard, IsNullAccount).GetProperty("amount")).Should().Be("0.3");
        Amount(tenthsCard.GetProperty("reserved")).Should().Be(0.3m);

        var cryptoWallet = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/wallets/{crypto.Id}");
        Amount(cryptoWallet.GetProperty("accounts")[0].GetProperty("currentBalance")).Should().Be(1.23456788m);
        var coldCard = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/{cold.Id}");
        var coldPosition = coldCard.GetProperty("allocations").EnumerateArray().Single();
        AmountText(coldPosition.GetProperty("amount")).Should().Be("0.12345678");
        coldPosition.GetProperty("accountId").GetGuid().Should().Be(crypto.Id);
        var cryptoReservation = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/wallet-reservations/{crypto.Id}");
        Amount(cryptoReservation.GetProperty("free")).Should().Be(1.1111111m, "1.23456788 − 0.12345678, exactly");

        var yenWallet = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/wallets/{yen.Id}");
        AmountText(yenWallet.GetProperty("accounts")[0].GetProperty("currentBalance")).Should().Be("148500");
        var tripCard = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/{trip.Id}");
        AmountText(tripCard.GetProperty("allocations")[0].GetProperty("amount")).Should().Be("12345");
        var yenReservation = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/funds/wallet-reservations/{yen.Id}");
        Amount(yenReservation.GetProperty("free")).Should().Be(136155m);

        var today = MultiCurrencyWorld.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var operations = await ReadSameAsOwnerAsync(
            owner, integration, $"/api/v1/operations?dateFrom={MultiCurrencyWorld.Today.AddDays(-30):yyyy-MM-dd}&dateTo={today}");
        var amounts = operations.GetProperty("data").EnumerateArray().Select(o => AmountText(o.GetProperty("amount"))).ToList();
        amounts.Should().Contain("0.00000001").And.Contain("1500");

        // Every money amount of these reads is a plain decimal string (no exponent, no float artefacts).
        foreach (var body in new[] { tenthsCard, cryptoWallet, coldCard, cryptoReservation, yenWallet, tripCard, yenReservation, operations })
        {
            foreach (var text in MoneyAmounts(body))
            {
                DecimalString.IsMatch(text).Should().BeTrue($"'{text}' is a plain decimal string");
                text.Should().NotContain("0000000000", "no binary floating point artefacts");
            }
        }
    }

    private static IEnumerable<string> MoneyAmounts(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (element.TryGetProperty("amount", out var amount) && amount.ValueKind == JsonValueKind.String
                    && element.TryGetProperty("currencyId", out _))
                {
                    yield return amount.GetString()!;
                }

                foreach (var property in element.EnumerateObject())
                {
                    foreach (var nested in MoneyAmounts(property.Value))
                    {
                        yield return nested;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var nested in MoneyAmounts(item))
                    {
                        yield return nested;
                    }
                }

                break;
        }
    }

    // ---- pagination ----

    [Fact]
    public async Task List_reads_page_by_cursor_in_a_stable_order_within_the_integration_limits()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        var wallet = await world.CreateWalletAsync("Основной", (world.Eur, 10000m));
        for (var i = 0; i < 7; i++)
        {
            // Several operations on the same date: the order must still be total and stable.
            await world.ExpenseAsync(wallet.Id, world.Eur, 10m + i, date: MultiCurrencyWorld.Today.AddDays(-(i % 3)));
        }

        for (var i = 0; i < 5; i++)
        {
            var fund = await Client.CreateFundAsync(world.Eur, 100m, name: $"Фонд {i}");
            await ReserveAsync(fund.Id, wallet.Id, i % 2 == 0 ? null : wallet.Account(world.Eur).Id, world.Eur, 1m + i);
        }

        await using var host = StandardHost();
        using var owner = host.ClientWithToken(Fixture.Token);
        using var integration = host.ClientWithToken(Reader.Token);
        var period = $"dateFrom={MultiCurrencyWorld.Today.AddDays(-30):yyyy-MM-dd}&dateTo={MultiCurrencyWorld.Today:yyyy-MM-dd}";

        var fullOperations = await ReadSameAsOwnerAsync(owner, integration, $"/api/v1/operations?{period}&limit=100");
        var expectedOperations = fullOperations.GetProperty("data").EnumerateArray().Select(o => o.GetProperty("id").GetGuid()).ToList();
        expectedOperations.Should().HaveCount(7);
        var firstWalk = await WalkAsync(owner, integration, $"/api/v1/operations?{period}&limit=2");
        var secondWalk = await WalkAsync(owner, integration, $"/api/v1/operations?{period}&limit=2");
        firstWalk.Should().Equal(expectedOperations, "pages concatenate to the full list in the same order, without gaps or repeats");
        secondWalk.Should().Equal(firstWalk, "the order is stable between walks");

        var fullFunds = await ReadSameAsOwnerAsync(owner, integration, "/api/v1/funds?limit=100");
        var expectedFunds = fullFunds.GetProperty("data").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToList();
        expectedFunds.Should().HaveCount(5);
        (await WalkAsync(owner, integration, "/api/v1/funds?limit=2")).Should().Equal(expectedFunds);

        foreach (var list in new[] { "/api/v1/wallets", "/api/v1/transfers", "/api/v1/currencies", "/api/v1/operation-types",
                     "/api/v1/loans", "/api/v1/budgets", "/api/v1/expense-categories" })
        {
            var full = await ReadSameAsOwnerAsync(owner, integration, $"{list}?limit=100");
            var ids = full.GetProperty("data").EnumerateArray().Select(Identity).ToList();
            (await WalkAsync(owner, integration, $"{list}?limit=1", Identity)).Should().Equal(ids, list);
        }

        // Page size limits of the integration (ADR-0034 §4): 1..100; the owner keeps the route's own behaviour.
        foreach (var route in new[] { $"/api/v1/operations?{period}&limit=101", $"/api/v1/operations?{period}&limit=0", "/api/v1/funds?limit=101" })
        {
            var response = await integration.GetAsync(route);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, route);
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString()
                .Should().Be("https://lupexwallet/errors/integration-request-limit");
        }

        var list100 = await integration.GetAsync($"/api/v1/operations?{period}&limit=100");
        list100.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static string Identity(JsonElement item) =>
        item.TryGetProperty("id", out var id) ? id.ToString() : item.GetProperty("code").GetString()!;

    private static Task<List<Guid>> WalkAsync(HttpClient owner, HttpClient integration, string route) =>
        WalkAsync(owner, integration, route, item => item.GetProperty("id").GetGuid());

    private static async Task<List<T>> WalkAsync<T>(HttpClient owner, HttpClient integration, string route, Func<JsonElement, T> key)
    {
        var result = new List<T>();
        string? cursor = null;
        for (var page = 0; page < 50; page++)
        {
            var url = cursor is null ? route : $"{route}&cursor={Uri.EscapeDataString(cursor)}";
            var body = await ReadSameAsOwnerAsync(owner, integration, url);
            result.AddRange(body.GetProperty("data").EnumerateArray().Select(key));
            var pagination = body.GetProperty("pagination");
            if (!pagination.GetProperty("hasMore").GetBoolean())
            {
                pagination.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
                return result;
            }

            cursor = pagination.GetProperty("nextCursor").GetString();
            cursor.Should().NotBeNullOrEmpty();
        }

        throw new InvalidOperationException($"{route}: pagination did not end");
    }

    // ---- writes stay refused ----

    [Fact]
    public async Task Reserve_release_primary_account_and_other_writes_are_403_for_the_read_credential_without_changes()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        var wallet = await world.CreateWalletAsync("Основной", (world.Eur, 1000m));
        var secondAccount = await world.AddAccountAsync(wallet.Id, world.Usd, 0m);
        var fund = await Client.CreateFundAsync(world.Eur, 500m, name: "Отпуск");
        await ReserveAsync(fund.Id, wallet.Id, null, world.Eur, 100m);
        var position = (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/funds/{fund.Id}")).GetProperty("allocations")[0]
            .GetProperty("id").GetGuid();

        await using var host = StandardHost();
        using var integration = host.ClientWithToken(Reader.Token);
        var before = await Fixture.DatabaseFingerprintAsync();

        var writes = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Post, $"/api/v1/funds/{fund.Id}/reserve", new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "1" }),
            (HttpMethod.Post, $"/api/v1/funds/{fund.Id}/release", new { AllocationId = position, Amount = "1" }),
            (HttpMethod.Patch, $"/api/v1/wallets/{wallet.Id}", new { Name = "X", WalletTypeId = Guid.NewGuid(), IncludeInTotal = true, DisplayOrder = 0, PrimaryAccountId = secondAccount }),
            (HttpMethod.Post, "/api/v1/operations", new { WalletId = wallet.Id, OperationTypeId = world.ExpenseTypeId, Amount = "1", OperationDate = MultiCurrencyWorld.Today, CurrencyId = world.Eur }),
            (HttpMethod.Post, "/api/v1/funds", new { Name = "Новый", TargetAmount = "1", CurrencyId = world.Eur }),
            (HttpMethod.Delete, $"/api/v1/funds/{fund.Id}", null),
        };
        foreach (var (method, url, body) in writes)
        {
            using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            var response = await integration.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");
        }

        (await Fixture.DatabaseFingerprintAsync()).Should().Be(before, "no integration request changes data");
    }
}

/// <summary>
/// A minimal reader of docs/api/openapi.yaml component schemas (no YAML dependency): the top-level `required` list and the
/// property names of a schema, compared with a JSON object the API returned.
/// </summary>
internal static class OpenApiSchemas
{
    private static readonly Lazy<string[]> Lines = new(() =>
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        return File.ReadAllLines(Path.Combine(directory!.FullName, "docs", "api", "openapi.yaml"));
    });

    public static (IReadOnlyList<string> Required, IReadOnlyList<string> Properties) Read(string schema)
    {
        var lines = Lines.Value;
        var components = Array.FindIndex(lines, l => l == "components:");
        var start = Array.FindIndex(lines, components, l => l == $"    {schema}:");
        start.Should().BeGreaterThan(0, $"schema {schema} exists in openapi.yaml");
        var required = new List<string>();
        var properties = new List<string>();
        var inProperties = false;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length > 0 && !line.StartsWith("     ", StringComparison.Ordinal) && line.Trim().Length > 0)
            {
                break; // the next schema (4 spaces) or section
            }

            if (line.StartsWith("      required:", StringComparison.Ordinal))
            {
                // Inline `required: [a, b]` or a flow list over the following lines.
                var text = line;
                while (!text.Contains(']', StringComparison.Ordinal))
                {
                    text += lines[++i];
                }

                required.AddRange(text[(text.IndexOf('[') + 1)..text.IndexOf(']')].Split(',').Select(s => s.Trim()).Where(s => s.Length > 0));
                continue;
            }

            if (Regex.IsMatch(line, @"^      \S"))
            {
                inProperties = line == "      properties:";
                continue;
            }

            var property = Regex.Match(line, @"^        ([A-Za-z0-9_]+):");
            if (inProperties && property.Success)
            {
                properties.Add(property.Groups[1].Value);
            }
        }

        return (required, properties);
    }

    public static void AssertMatches(string schema, JsonElement json)
    {
        var (required, properties) = Read(schema);
        var keys = json.EnumerateObject().Select(p => p.Name).ToList();
        keys.Should().Contain(required, $"every required field of {schema} is returned");
        keys.Should().BeSubsetOf(properties, $"every returned field of {schema} is documented");
    }
}

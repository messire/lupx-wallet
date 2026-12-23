using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ExchangeRates;

/// <summary>
/// PUT /exchange-rates/manual (#142, ADR-0031) over the real tables: the latest rate and a rate of a date, the stored pair to the
/// primary currency (direct, inverse, through the known leg), validation (400) and conflicts (409), and the rate service replacing
/// a manual rate on the next successful refresh. Entering a rate never calls the rate service.
/// </summary>
public sealed class ManualExchangeRateApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private readonly FrankfurterFake _fake = new(fixture.Factory.GetFrankfurterTestOverride());

    private sealed record World(Guid Eur, Guid Usd, Guid Gbp);

    /// <summary>The first wallet is primary: EUR is the primary currency; USD and GBP are active, no rate is stored.</summary>
    private async Task<World> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        await Client.CreateWalletAsync(currencyCode: "EUR");
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var gbp = (await Client.CreateCurrencyAsync("GBP", "Фунт")).Id;
        _fake.ResetCounters();
        return new World(eur, usd, gbp);
    }

    private Task<HttpResponseMessage> PutAsync(Guid? from, Guid? to, string? rate, DateOnly? date = null) =>
        Client.PutAsJsonAsync("/api/v1/exchange-rates/manual", new { FromCurrencyId = from, ToCurrencyId = to, Rate = rate, Date = date });

    private async Task<JsonElement> SavedAsync(Guid from, Guid to, string rate, DateOnly? date = null)
    {
        var response = await PutAsync(from, to, rate, date);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<decimal?> PairAsync(Guid from, Guid to)
    {
        var response = await Client.GetAsync($"/api/v1/exchange-rates/rate?from={from}&to={to}");
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return decimal.Parse((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rate").GetString()!, CultureInfo.InvariantCulture);
    }

    private async Task<List<(DateOnly Date, decimal Rate, bool Manual)>> HistoryAsync(Guid from, Guid to)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT rate_date, rate, is_manual FROM exchange_rates.historical_exchange_rates WHERE from_currency_id = @f AND to_currency_id = @t ORDER BY rate_date",
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        var rows = new List<(DateOnly, decimal, bool)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetFieldValue<DateOnly>(0), reader.GetDecimal(1), reader.GetBoolean(2)));
        }

        return rows;
    }

    private static decimal Rate(JsonElement quote) => decimal.Parse(quote.GetProperty("rate").GetString()!, CultureInfo.InvariantCulture);

    [Fact]
    public async Task Latest_rate_to_the_primary_currency_is_stored_as_entered_and_read_at_once()
    {
        var w = await ArrangeAsync();
        (await PairAsync(w.Usd, w.Eur)).Should().BeNull("no rate yet");

        var saved = await SavedAsync(w.Usd, w.Eur, "0.9");

        saved.GetProperty("date").ValueKind.Should().Be(JsonValueKind.Null);
        var stored = saved.GetProperty("stored");
        (stored.GetProperty("fromCurrencyId").GetGuid(), stored.GetProperty("toCurrencyId").GetGuid(), Rate(stored), stored.GetProperty("isManual").GetBoolean())
            .Should().Be((w.Usd, w.Eur, 0.9m, true));
        (await PairAsync(w.Usd, w.Eur)).Should().Be(0.9m);
        var latest = await (await Client.GetAsync("/api/v1/exchange-rates/latest")).Content.ReadFromJsonAsync<JsonElement>();
        latest.GetProperty("rates").EnumerateArray().Single().GetProperty("isManual").GetBoolean().Should().BeTrue();
        _fake.TotalCalls.Should().Be(0, "entering a rate is not a refresh: the rate service is not called");

        // Entering it again replaces the value.
        await SavedAsync(w.Usd, w.Eur, "0.95");
        (await PairAsync(w.Usd, w.Eur)).Should().Be(0.95m);
    }

    [Fact]
    public async Task A_pair_from_the_primary_currency_is_stored_as_the_inverse_and_a_cross_pair_through_the_known_leg()
    {
        var w = await ArrangeAsync();

        // EUR → GBP 0.8: stored GBP → EUR 1.25.
        var inverse = (await SavedAsync(w.Eur, w.Gbp, "0.8")).GetProperty("stored");
        (inverse.GetProperty("fromCurrencyId").GetGuid(), inverse.GetProperty("toCurrencyId").GetGuid(), Rate(inverse)).Should().Be((w.Gbp, w.Eur, 1.25m));

        // USD → GBP 0.72 with GBP → EUR 1.25 known: stored USD → EUR = 0.72 × 1.25 = 0.9.
        var cross = (await SavedAsync(w.Usd, w.Gbp, "0.72")).GetProperty("stored");
        (cross.GetProperty("fromCurrencyId").GetGuid(), cross.GetProperty("toCurrencyId").GetGuid(), Rate(cross)).Should().Be((w.Usd, w.Eur, 0.9m));
        (await PairAsync(w.Usd, w.Gbp)).Should().Be(0.72m, "the pair reads back as entered");
    }

    [Fact]
    public async Task A_rate_of_a_date_goes_to_the_history_and_serves_the_following_dates()
    {
        var w = await ArrangeAsync();
        var date = new DateOnly(2026, 11, 30);

        var saved = await SavedAsync(w.Usd, w.Eur, "0.91", date);

        saved.GetProperty("date").GetString().Should().Be("2026-11-30");
        (await HistoryAsync(w.Usd, w.Eur)).Should().Equal((date, 0.91m, true));
        (await PairAsync(w.Usd, w.Eur)).Should().BeNull("the latest rate is a separate value: a rate of a past date is not passed off as today's");

        await SavedAsync(w.Usd, w.Eur, "0.92", date);
        (await HistoryAsync(w.Usd, w.Eur)).Should().Equal((date, 0.92m, true));
    }

    [Fact]
    public async Task A_rate_without_a_date_also_replaces_the_row_of_today_already_in_the_history()
    {
        var w = await ArrangeAsync();
        var today = new DateOnly(2026, 12, 12);
        await SavedAsync(w.Usd, w.Eur, "0.90", today);

        await SavedAsync(w.Usd, w.Eur, "0.95");

        (await PairAsync(w.Usd, w.Eur)).Should().Be(0.95m);
        (await HistoryAsync(w.Usd, w.Eur)).Should().Equal(
            [(today, 0.95m, true)], "the valuations of today read the history first: the row of today must not keep the old rate");
    }

    [Fact]
    public async Task A_rate_without_a_date_adds_no_row_to_the_history()
    {
        var w = await ArrangeAsync();

        await SavedAsync(w.Usd, w.Eur, "0.95");

        (await HistoryAsync(w.Usd, w.Eur)).Should().BeEmpty();
    }

    [Fact]
    public async Task Wrong_requests_are_400_and_an_unstorable_pair_is_409()
    {
        var w = await ArrangeAsync();

        async Task Expect(HttpResponseMessage response, HttpStatusCode status, string type)
        {
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(status, text);
            JsonDocument.Parse(text).RootElement.GetProperty("type").GetString().Should().Be(type);
        }

        const string validation = "https://lupexwallet/errors/exchange-rate-validation-error";
        await Expect(await PutAsync(w.Usd, w.Eur, "0"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(w.Usd, w.Eur, "-1"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(w.Usd, w.Eur, "abc"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(w.Usd, null, "1"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(w.Usd, w.Usd, "1"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(Guid.NewGuid(), w.Eur, "1"), HttpStatusCode.BadRequest, validation);
        await Expect(await PutAsync(w.Usd, w.Eur, "0.9", new DateOnly(2026, 12, 13)), HttpStatusCode.BadRequest, validation);
        // Neither USD nor GBP is the primary currency and neither has a rate to it.
        await Expect(await PutAsync(w.Usd, w.Gbp, "0.72"), HttpStatusCode.Conflict, "https://lupexwallet/errors/exchange-rate-conflict");

        (await PairAsync(w.Usd, w.Eur)).Should().BeNull("nothing was stored");
        (await HistoryAsync(w.Usd, w.Eur)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_rate_service_replaces_a_manual_rate_and_an_unsupported_currency_keeps_it()
    {
        var w = await ArrangeAsync();
        await SavedAsync(w.Usd, w.Eur, "0.5");
        await SavedAsync(w.Gbp, w.Eur, "1.5");

        // The service knows USD (0.9) and has nothing for GBP.
        _fake.SetRate("USD", "EUR", 0.9m);
        _fake.SetRatesFailureFor("GBP", FrankfurterFakeFailure.EmptyArray);
        var refresh = await Client.PostAsync("/api/v1/exchange-rates/refresh", null);
        refresh.StatusCode.Should().Be(HttpStatusCode.OK, await refresh.Content.ReadAsStringAsync());

        var rates = (await refresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rates").EnumerateArray().ToList();
        var usd = rates.Single(r => r.GetProperty("fromCurrencyId").GetGuid() == w.Usd);
        var gbp = rates.Single(r => r.GetProperty("fromCurrencyId").GetGuid() == w.Gbp);
        (Rate(usd), usd.GetProperty("isManual").GetBoolean()).Should().Be((0.9m, false), "the rate of the service replaces the manual one");
        (Rate(gbp), gbp.GetProperty("isManual").GetBoolean()).Should().Be((1.5m, true), "no rate from the service — the manual one stays");
    }
}

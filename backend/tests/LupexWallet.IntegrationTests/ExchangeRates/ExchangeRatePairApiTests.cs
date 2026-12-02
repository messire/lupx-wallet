using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ExchangeRates;

/// <summary>
/// GET /exchange-rates/rate (ADR-0012 §3, §5; ADR-0013 §6): a stored quote, its inverse and a cross rate through
/// the primary currency over the real tables; 404 without a rate, 400 without parameters. Quotes are seeded
/// directly (the endpoint reads the database only, ADR-0004 §8). Pairs go through the CURRENT primary currency only
/// (review W3, R5), so tests with conversions first create the primary wallet in EUR.
/// </summary>
public sealed class ExchangeRatePairApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private Guid Eur { get; set; } = Guid.NewGuid();
    private static readonly Guid Usd = Guid.NewGuid();
    private static readonly Guid Gbp = Guid.NewGuid();

    private async Task SeedQuoteAsync(Guid from, Guid to, decimal rate, DateTimeOffset fetchedAt)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at) VALUES (@f, @t, @r, @at)",
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("r", rate);
        command.Parameters.AddWithValue("at", fetchedAt);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>The first wallet is primary; its display currency (EUR) is the primary currency.</summary>
    private async Task MakeEurPrimaryAsync()
    {
        Eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        await Client.CreateWalletAsync(currencyCode: "EUR");
    }

    private async Task<JsonElement> GetPairAsync(Guid from, Guid to)
    {
        var response = await Client.GetAsync($"/api/v1/exchange-rates/rate?from={from}&to={to}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Rate_DirectInverseAndCross()
    {
        await AuthenticateAsync();
        await MakeEurPrimaryAsync();
        await SeedQuoteAsync(Usd, Eur, 0.9m, new DateTimeOffset(2026, 6, 2, 8, 0, 0, TimeSpan.Zero));
        await SeedQuoteAsync(Gbp, Eur, 1.2m, new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));

        var direct = await GetPairAsync(Usd, Eur);
        direct.GetProperty("rate").GetString().Should().Be("0.9");
        direct.GetProperty("isCross").GetBoolean().Should().BeFalse();
        direct.GetProperty("ratesAsOfDate").GetString().Should().Be("2026-06-02");
        direct.GetProperty("source").GetString().Should().Be("Frankfurter");

        var inverse = await GetPairAsync(Eur, Usd);
        decimal.Parse(inverse.GetProperty("rate").GetString()!, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(1m / 0.9m);
        inverse.GetProperty("isCross").GetBoolean().Should().BeTrue();

        var cross = await GetPairAsync(Usd, Gbp);
        cross.GetProperty("rate").GetString().Should().Be("0.75");
        cross.GetProperty("isCross").GetBoolean().Should().BeTrue();
        cross.GetProperty("ratesAsOfDate").GetString().Should().Be("2026-06-01", "the earlier of the two dates");
    }

    [Fact]
    public async Task Rate_QuoteToAFormerPrimaryCurrency_IsNotUsed()
    {
        await AuthenticateAsync();
        await MakeEurPrimaryAsync();
        await SeedQuoteAsync(Usd, Gbp, 0.5m, new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero)); // left from primary GBP
        await SeedQuoteAsync(Usd, Eur, 0.9m, new DateTimeOffset(2026, 6, 2, 8, 0, 0, TimeSpan.Zero));
        await SeedQuoteAsync(Gbp, Eur, 1.2m, new DateTimeOffset(2026, 6, 2, 8, 0, 0, TimeSpan.Zero));

        var pair = await GetPairAsync(Usd, Gbp);

        pair.GetProperty("rate").GetString().Should().Be("0.75", "through the current primary EUR, not the stale USD→GBP 0.5");
        pair.GetProperty("isCross").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Rate_UnknownPair_Is404_MissingParameter_Is400()
    {
        await AuthenticateAsync();

        (await Client.GetAsync($"/api/v1/exchange-rates/rate?from={Usd}&to={Gbp}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync($"/api/v1/exchange-rates/rate?from={Usd}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Rate_SameCurrency_IsOne()
    {
        await AuthenticateAsync();

        var pair = await GetPairAsync(Usd, Usd);

        pair.GetProperty("rate").GetString().Should().Be("1");
        pair.GetProperty("isCross").GetBoolean().Should().BeFalse();
    }
}

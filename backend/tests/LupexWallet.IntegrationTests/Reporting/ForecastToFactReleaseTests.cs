using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// Forecast → fact of one executed linked payment (ADR-0032 §4–§5, #159 + #160): the financial plan forecasts the release of a
/// whole-wallet EUR reserve by a linked USD payment at the current rate; executing the occurrence at the same rate writes exactly
/// that release once (one journal line, the position nominal reduced), and the plan no longer releases it a second time.
/// </summary>
public sealed class ForecastToFactReleaseTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static DateOnly Today => MultiCurrencyWorld.Today;

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private async Task<JsonElement> GetAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<List<string>> RowsAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount)
                .Select(i => reader.IsDBNull(i) ? "null" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    private static List<JsonElement> Released(JsonElement plan) =>
        plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Where(m => m.GetProperty("reserveRelease").GetProperty("status").GetString() == "Released")
            .ToList();

    [Fact]
    public async Task An_executed_linked_payment_releases_once_and_the_fact_equals_the_forecast_at_the_same_rate()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        await world.SetHistoricalRateAsync(world.Eur, world.Usd, Today, 1.10m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = (await Client.CreateFundAsync(world.Eur, 100000m, name: "Отпуск")).Id;
        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ReserveFundCommand(fund, null, 300m, wallet.Id, world.Eur));
        }

        var create = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = world.ExpenseTypeId,
            Amount = "110",
            CurrencyId = world.Usd,
            WalletId = wallet.Id,
            StartDate = Today,
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var planId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/fund-link", new { FundId = fund })).EnsureSuccessStatusCode();
        var url = $"/api/v1/reporting/financial-plan?scope=SpendableIncluded&from={Today:yyyy-MM-dd}&to={Today.AddDays(5):yyyy-MM-dd}&currencyId={world.Usd}";

        var before = await GetAsync(url);
        var forecast = Released(before).Should().ContainSingle().Subject
            .GetProperty("reserveRelease").GetProperty("releases").EnumerateArray().Should().ContainSingle().Subject;
        var forecastPosition = Amount(forecast.GetProperty("positionAmount"));
        forecastPosition.Should().Be(100m);
        Amount(before.GetProperty("totals").GetProperty("balances").GetProperty("reservedEnd")).Should().Be(200m * 1.10m);

        var execute = await Client.PostAsync(
            $"/api/v1/planned-transactions/{planId}/occurrences/{Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}/execute", null);
        execute.IsSuccessStatusCode.Should().BeTrue(await execute.Content.ReadAsStringAsync());

        var journal = await RowsAsync(
            "SELECT reason, amount::numeric(20,4) FROM funds.fund_reserve_entries WHERE fund_id = @f AND operation_id IS NOT NULL", ("f", fund));
        journal.Should().ContainSingle().Which.Should().Be($"Release:LinkedPayment|-{forecastPosition:0.0000}", "the fact equals the forecast at the same rate");
        (await RowsAsync("SELECT amount::numeric(20,4) FROM funds.fund_allocations WHERE fund_id = @f", ("f", fund))).Should().ContainSingle().Which.Should().Be("200.0000");

        var after = await GetAsync(url);
        Released(after).Should().BeEmpty("the executed payment is not released a second time in the plan");
        Amount(after.GetProperty("position").GetProperty("reserved")).Should().Be(200m * 1.10m);
        Amount(after.GetProperty("totals").GetProperty("balances").GetProperty("reservedEnd")).Should().Be(200m * 1.10m, "the reserve is not released twice");
    }
}

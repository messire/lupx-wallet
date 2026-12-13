using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Reporting.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// R1a (#77, ADR-0020 §2–§3) through the real API, asOf = 2026-12-06 (UTC): the old reports (total amount, free funds,
/// cash-flow forecast, financial plan) keep their legacy scope and give the same cash/reserved/free from the shared
/// primitives; the new scope SpendableIncluded leaves out an archived account, an archived wallet and a piggy bank out of the
/// total, and keeps a piggy bank in the total.
/// <para>
/// Data (all USD, rate 1 EUR = 1.10 USD): «Основной» 1000 USD + archived account 100 EUR (= 110), fund reserve 400 on the USD
/// account; «Архивный» (in total, archived) 300; «Копилка вне суммы» 7000; «Копилка в сумме» 50. Planned expense 100 on
/// 02.12 executed by 30 (remaining 70 is overdue → asOf), a walletless planned expense 200 on 10.12.
/// </para>
/// </summary>
public sealed class ReportingSharedPrimitivesApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AsOf = new(2026, 12, 6);
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private sealed record World(Guid Usd, Guid Main, Guid Archived, Guid PiggyOut, Guid PiggyIn, Guid ArchivedAccount);

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private async Task<JsonElement> GetAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task SeedRateAsync(Guid from, Guid to, decimal rate)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at) VALUES (@f, @t, @r, @latest)
            ON CONFLICT (from_currency_id, to_currency_id) DO UPDATE SET rate = EXCLUDED.rate, fetched_at = EXCLUDED.fetched_at;
            INSERT INTO exchange_rates.historical_exchange_rates (from_currency_id, to_currency_id, rate_date, rate, fetched_at)
            VALUES (@f, @t, @d, @r, @latest) ON CONFLICT DO NOTHING;
            """,
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("r", rate);
        command.Parameters.AddWithValue("latest", new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero));
        command.Parameters.AddWithValue("d", AccountingStart.AddDays(-1));
        await command.ExecuteNonQueryAsync();
    }

    private async Task ExcludeFromTotalAsync(WalletResponse wallet)
    {
        (await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = wallet.Name, wallet.WalletTypeId, PurposeDescription = (string?)null, IncludeInTotal = false,
            DisplayOrder = 5, Color = (string?)null, Icon = (string?)null,
        })).EnsureSuccessStatusCode();
    }

    private async Task<Guid> CreatePlanAsync(Guid operationTypeId, Guid currencyId, DateOnly start, decimal amount, Guid? walletId)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = operationTypeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<World> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = await Client.CreateCurrencyAsync("EUR", "Евро");
        await SeedRateAsync(eur.Id, usd, 1.10m);

        var main = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        var addEur = await Client.PostAsJsonAsync($"/api/v1/wallets/{main.Id}/accounts", new
        {
            CurrencyCode = eur.Code, InitialBalanceAmount = "100", AccountingStartDate = AccountingStart,
        });
        addEur.StatusCode.Should().Be(HttpStatusCode.Created, await addEur.Content.ReadAsStringAsync());
        var eurAccount = (await addEur.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PostAsync($"/api/v1/wallets/{main.Id}/accounts/{eurAccount}/archive", null)).EnsureSuccessStatusCode();

        var archived = await Client.CreateWalletAsync(300m, AccountingStart, "Архивный", currencyId: usd);
        (await Client.PostAsync($"/api/v1/wallets/{archived.Id}/archive", content: null)).EnsureSuccessStatusCode();
        var piggyOut = await Client.CreateWalletAsync(7000m, AccountingStart, "Копилка вне суммы", currencyId: usd);
        await ExcludeFromTotalAsync(piggyOut);
        var piggyIn = await Client.CreateWalletAsync(50m, AccountingStart, "Копилка в сумме", currencyId: usd);

        var fund = await Client.CreateFundAsync(usd, 5000m, "Отпуск");
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = main.Accounts[0].Id, Amount = "400" }))
            .EnsureSuccessStatusCode();

        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Расходы");
        var overdue = await CreatePlanAsync(expenseType, usd, new DateOnly(2026, 12, 2), 100m, main.Id);
        var execute = await Client.PostAsJsonAsync(
            $"/api/v1/planned-transactions/{overdue}/occurrences/2026-12-02/execute", new { Amount = 30m, OperationDate = new DateOnly(2026, 12, 2) });
        execute.StatusCode.Should().Be(HttpStatusCode.Created, await execute.Content.ReadAsStringAsync());
        await CreatePlanAsync(expenseType, usd, new DateOnly(2026, 12, 10), 200m, walletId: null);

        return new World(usd, main.Id, archived.Id, piggyOut.Id, piggyIn.Id, eurAccount);
    }

    [Fact]
    public async Task Old_endpoints_keep_legacy_scope_and_agree_on_cash_reserved_free()
    {
        await ArrangeAsync();
        // Legacy IncludedInTotal: 970 (1000 − 30 executed) + 110 (archived EUR account) + 300 (archived wallet) + 50 = 1430.
        const decimal cash = 1430m, reserved = 400m, free = 1030m;

        var total = await GetAsync("/api/v1/reporting/total-amount");
        (Amount(total.GetProperty("actualAmount")), Amount(total.GetProperty("reservedAmount")), Amount(total.GetProperty("amount")))
            .Should().Be((cash, reserved, free));

        var freeFunds = await GetAsync("/api/v1/reporting/free-funds");
        (Amount(freeFunds.GetProperty("actualAmount")), Amount(freeFunds.GetProperty("reservedAmount")), Amount(freeFunds.GetProperty("freeAmount")))
            .Should().Be((cash, reserved, free));
        Amount(freeFunds.GetProperty("deficitAmount")).Should().Be(0m);

        // Forecast: start = cash; remaining 70 of the overdue occurrence on asOf (once), the walletless 200 on 10.12.
        var forecast = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        Amount(forecast.GetProperty("startBalance")).Should().Be(cash);
        var days = forecast.GetProperty("days").EnumerateArray().ToList();
        days.Select(d => (d.GetProperty("date").GetString(), Amount(d.GetProperty("expectedBalance"))))
            .Should().Equal(("2026-12-06", 1360m), ("2026-12-10", 1160m));
        var carried = days[0].GetProperty("movements").EnumerateArray().Should().ContainSingle().Subject;
        Amount(carried.GetProperty("amount")).Should().Be(-70m);
        carried.GetProperty("originalDate").GetString().Should().Be("2026-12-02");
        carried.GetProperty("isOverdue").GetBoolean().Should().BeTrue();
        Amount(forecast.GetProperty("endBalance")).Should().Be(1160m);

        // Financial plan, default scope (legacy): the same position, the same closing cash at the end of December.
        var plan = await GetAsync("/api/v1/reporting/financial-plan");
        FinancialPlanContract.Create().Validate(plan);
        plan.GetProperty("scope").GetProperty("kind").GetString().Should().Be("IncludedInTotal");
        var position = plan.GetProperty("position");
        (Amount(position.GetProperty("cash")), Amount(position.GetProperty("reserved")), Amount(position.GetProperty("free")))
            .Should().Be((cash, reserved, free));
        var balances = plan.GetProperty("totals").GetProperty("balances");
        Amount(balances.GetProperty("cashEnd")).Should().Be(1160m);
        Amount(balances.GetProperty("freeEnd")).Should().Be(760m);
        Amount(plan.GetProperty("totals").GetProperty("actual").GetProperty("expense")).Should().Be(30m);
        Amount(plan.GetProperty("totals").GetProperty("forecast").GetProperty("carriedOverdueExpense")).Should().Be(70m);
    }

    [Fact]
    public async Task SpendableIncluded_scope_excludes_archived_account_archived_wallet_and_piggy_bank_out_of_total()
    {
        var w = await ArrangeAsync();

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        // The response shape is the legacy one; the new enum value is in openapi.yaml (checked both ways).
        FinancialPlanContract.Create().Validate(plan);

        var scope = plan.GetProperty("scope");
        scope.GetProperty("kind").GetString().Should().Be("SpendableIncluded");
        scope.GetProperty("walletIds").EnumerateArray().Select(e => e.GetGuid()).Should().BeEquivalentTo([w.Main, w.PiggyIn]);
        scope.GetProperty("outsideWalletIds").EnumerateArray().Select(e => e.GetGuid()).Should().BeEquivalentTo([w.Archived, w.PiggyOut]);
        // 970 (USD account of the main wallet; its archived EUR account is out) + 50 (piggy bank in the total).
        var position = plan.GetProperty("position");
        (Amount(position.GetProperty("cash")), Amount(position.GetProperty("reserved")), Amount(position.GetProperty("free")))
            .Should().Be((1020m, 400m, 620m));
        var balances = plan.GetProperty("totals").GetProperty("balances");
        Amount(balances.GetProperty("cashEnd")).Should().Be(1020m - 70m - 200m);
        Amount(balances.GetProperty("freeEnd")).Should().Be(350m);
        Amount(plan.GetProperty("totals").GetProperty("actual").GetProperty("expense")).Should().Be(30m);

        // The shared projection service (R2 entry point): the same scope, same numbers, a daily series to the end of the month.
        using var serviceScope = Fixture.Factory.Services.CreateScope();
        var outcome = await serviceScope.ServiceProvider.GetRequiredService<IFinancialProjectionService>()
            .ProjectAsync(new ProjectionRequest(), CancellationToken.None);
        var projection = outcome.Projection!;
        projection.AsOf.Should().Be(AsOf);
        projection.Now.Free.Should().Be(620m);
        projection.Days.Should().HaveCount(26);
        projection.Days[^1].Free.Should().Be(350m);
        projection.Days.Single(d => d.Date == new DateOnly(2026, 12, 10)).IntradayMinFree.Should().Be(350m);
        projection.FreeCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public async Task Unknown_scope_is_400_and_lists_the_new_value()
    {
        await ArrangeAsync();

        var response = await Client.GetAsync("/api/v1/reporting/financial-plan?scope=Spendable");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("SpendableIncluded");
        (await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded&walletIds=" + Guid.NewGuid()))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

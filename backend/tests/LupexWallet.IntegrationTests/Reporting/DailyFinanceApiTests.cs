using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// R2 (issue #78, ADR-0020 §3): GET /reporting/daily-finance through the real API with a fixed business date (UTC) — contract
/// against openapi.yaml, the 80/75 oracle, freeEnd equal to the financial plan of the same scope/asOf/currency, refresh after
/// creating and deleting an operation, the ISO week across a month boundary and no primary wallet.
/// </summary>
public sealed class DailyFinanceApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private async Task<JsonElement> DailyAsync()
    {
        var response = await Client.GetAsync("/api/v1/reporting/daily-finance");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        FinancialPlanContract.Create().ValidateDailyFinance(body);
        return body;
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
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

    [Fact]
    public async Task Free_1600_gives_80_and_an_expense_of_100_today_gives_75_until_it_is_deleted()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");

        var before = await DailyAsync();
        before.GetProperty("asOf").GetString().Should().Be("2026-12-12");
        before.GetProperty("monthEnd").GetString().Should().Be("2026-12-31");
        before.GetProperty("daysLeft").GetInt32().Should().Be(20);
        before.GetProperty("currencyId").GetGuid().Should().Be(usd);
        before.GetProperty("scope").GetString().Should().Be("SpendableIncluded");
        Amount(before.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(80m);
        before.GetProperty("dailyLimit").GetProperty("limitingFactor").GetString().Should().Be("Trajectory");
        before.GetProperty("dailyLimit").GetProperty("limitingDate").GetString().Should().Be("2026-12-31");
        Amount(before.GetProperty("balances").GetProperty("total")).Should().Be(1600m);
        Amount(before.GetProperty("freeEnd")).Should().Be(1600m);
        Amount(before.GetProperty("availableToMonthEnd")).Should().Be(1600m);

        var operation = await Client.CreateOperationReturningIdAsync(wallet.Id, expenseType, 100m, new DateOnly(2026, 12, 12), currencyId: usd);
        var after = await DailyAsync();
        Amount(after.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(75m);
        var spending = after.GetProperty("spending");
        (Amount(spending.GetProperty("today")), Amount(spending.GetProperty("week")), Amount(spending.GetProperty("month")))
            .Should().Be((100m, 100m, 100m));
        spending.GetProperty("weekStart").GetString().Should().Be("2026-12-07");
        Amount(after.GetProperty("balances").GetProperty("free")).Should().Be(1500m);

        (await Client.DeleteAsync($"/api/v1/operations/{operation}")).EnsureSuccessStatusCode();
        var deleted = await DailyAsync();
        Amount(deleted.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(80m);
        Amount(deleted.GetProperty("spending").GetProperty("today")).Should().Be(0m);
    }

    [Fact]
    public async Task Free_end_equals_the_financial_plan_of_the_same_scope_and_total_is_the_legacy_total()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var main = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        var archived = await Client.CreateWalletAsync(300m, AccountingStart, "Архивный", currencyId: usd);
        (await Client.PostAsync($"/api/v1/wallets/{archived.Id}/archive", content: null)).EnsureSuccessStatusCode();
        var piggy = await Client.CreateWalletAsync(50m, AccountingStart, "Копилка в сумме", currencyId: usd);
        var fund = await Client.CreateFundAsync(usd, 5000m, "Отпуск");
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = main.Accounts[0].Id, Amount = "400" }))
            .EnsureSuccessStatusCode();
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Расходы");
        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        await CreatePlanAsync(expenseType, usd, new DateOnly(2026, 12, 10), 200m, walletId: null);
        await CreatePlanAsync(incomeType, usd, new DateOnly(2026, 12, 20), 150m, main.Id);
        await Client.CreateOperationReturningIdAsync(piggy.Id, expenseType, 20m, new DateOnly(2026, 12, 6), currencyId: usd);

        var daily = await DailyAsync();
        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        var total = await GetAsync("/api/v1/reporting/total-amount");

        Amount(daily.GetProperty("freeEnd")).Should().Be(Amount(plan.GetProperty("totals").GetProperty("balances").GetProperty("freeEnd")));
        Amount(daily.GetProperty("freeEnd")).Should().Be(1030m - 400m - 200m + 150m);
        var position = plan.GetProperty("position");
        var balances = daily.GetProperty("balances");
        (Amount(balances.GetProperty("cash")), Amount(balances.GetProperty("reserved")), Amount(balances.GetProperty("free")))
            .Should().Be((Amount(position.GetProperty("cash")), Amount(position.GetProperty("reserved")), Amount(position.GetProperty("free"))));
        Amount(balances.GetProperty("free")).Should().Be(630m);
        // The total balance is IncludedInTotal: the archived wallet in the total counts, as in total-amount.
        Amount(balances.GetProperty("total")).Should().Be(Amount(total.GetProperty("actualAmount")));
        Amount(balances.GetProperty("total")).Should().Be(1330m);
        Amount(daily.GetProperty("spending").GetProperty("today")).Should().Be(20m);
        // 630 now, 430 from 10.12 (430/5 = 86, 430/15 ≈ 28.67 before the income of 20.12), 580 at the end: 580/26 is the lowest.
        Amount(daily.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(22.30769230m);
        daily.GetProperty("dailyLimit").GetProperty("limitingDate").GetString().Should().Be("2026-12-31");
        Amount(daily.GetProperty("availableToMonthEnd")).Should().Be(580m);
    }

    [Fact]
    public async Task Iso_week_across_the_month_boundary_includes_the_november_days()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        await Client.CreateOperationReturningIdAsync(wallet.Id, expenseType, 7m, new DateOnly(2026, 11, 29), currencyId: usd);
        await Client.CreateOperationReturningIdAsync(wallet.Id, expenseType, 5m, new DateOnly(2026, 11, 30), currencyId: usd);
        await Client.CreateOperationReturningIdAsync(wallet.Id, expenseType, 3m, new DateOnly(2026, 12, 1), currencyId: usd);

        var spending = (await DailyAsync()).GetProperty("spending");

        spending.GetProperty("weekStart").GetString().Should().Be("2026-11-30");
        (Amount(spending.GetProperty("today")), Amount(spending.GetProperty("week")), Amount(spending.GetProperty("month")))
            .Should().Be((0m, 8m, 3m));
    }

    [Fact]
    public async Task Without_a_primary_wallet_it_is_404_not_zeros()
    {
        await AuthenticateAsync();

        var response = await Client.GetAsync("/api/v1/reporting/daily-finance");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Основной кошелёк не найден");
    }
    // ---- #138: the card «Финансовое положение» in USD / EUR / RSD ----

    private static DateOnly RealToday => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<JsonElement> DailyInAsync(Guid currencyId)
    {
        var response = await Client.GetAsync($"/api/v1/reporting/daily-finance?currencyId={currencyId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        FinancialPlanContract.Create().ValidateDailyFinance(body);
        return body;
    }

    private static (decimal Total, decimal Cash, decimal Reserved, decimal Free, decimal Deficit) Balances(JsonElement daily)
    {
        var b = daily.GetProperty("balances");
        return (Amount(b.GetProperty("total")), Amount(b.GetProperty("cash")), Amount(b.GetProperty("reserved")), Amount(b.GetProperty("free")),
            Amount(b.GetProperty("deficit")));
    }

    private static (decimal, decimal, decimal, decimal, decimal) Times((decimal A, decimal B, decimal C, decimal D, decimal E) v, decimal k) =>
        (v.A * k, v.B * k, v.C * k, v.D * k, v.E * k);

    [Fact]
    public async Task Balances_in_EUR_and_RSD_use_the_rates_of_the_report_and_USD_again_is_exactly_the_report()
    {
        // The rate fake serves the real today: the business date is the real today too (rates are not after asOf).
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(RealToday.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var fake = new FrankfurterFake(Fixture.Factory.GetFrankfurterTestOverride());
        fake.SetCatalog(("USD", "Dollar"), ("EUR", "Euro"), ("RSD", "Dinar"));
        fake.SetRate("EUR", "USD", 1.25m);
        fake.SetRate("RSD", "USD", 0.01m);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR")).Id;
        var rsd = (await Client.CreateCurrencyAsync("RSD")).Id;
        var main = await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        await Client.CreateWalletAsync(100m, AccountingStart, "Евро", currencyId: eur);
        await Client.CreateWalletAsync(0m, AccountingStart, "Динары", currencyId: rsd);
        var fund = await Client.CreateFundAsync(usd, 5000m, "Отпуск");
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = main.Accounts[0].Id, Amount = "200" }))
            .EnsureSuccessStatusCode();
        (await Client.PostAsync("/api/v1/exchange-rates/refresh", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var report = await DailyAsync();
        report.GetProperty("currencyId").GetGuid().Should().Be(usd);
        report.GetProperty("conversion").GetProperty("status").GetString().Should().Be("Native");
        report.GetProperty("conversion").GetProperty("reportCurrencyId").GetGuid().Should().Be(usd);
        Balances(report).Should().Be((1125m, 1125m, 200m, 925m, 0m));

        var inEur = await DailyInAsync(eur);
        inEur.GetProperty("currencyId").GetGuid().Should().Be(eur);
        inEur.GetProperty("balances").GetProperty("free").GetProperty("currencyId").GetGuid().Should().Be(eur);
        inEur.GetProperty("conversion").GetProperty("status").GetString().Should().Be("Converted");
        inEur.GetProperty("conversion").GetProperty("reportCurrencyId").GetGuid().Should().Be(usd);
        inEur.GetProperty("conversion").GetProperty("reasons").GetArrayLength().Should().Be(0);
        Balances(inEur).Should().Be((900m, 900m, 160m, 740m, 0m));
        inEur.GetProperty("balances").GetProperty("freeCoverage").GetProperty("status").GetString().Should().Be("Complete");

        var inRsd = await DailyInAsync(rsd);
        Balances(inRsd).Should().Be(Times(Balances(report), 100m));
        Balances(inRsd).Should().Be((112500m, 112500m, 20000m, 92500m, 0m));

        // USD → EUR → RSD → USD: the report currency again is the very same numbers (every request from the exact amounts).
        var back = await DailyInAsync(usd);
        back.GetProperty("conversion").GetProperty("status").GetString().Should().Be("Native");
        Balances(back).Should().Be(Balances(report));
        Amount(back.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(Amount(report.GetProperty("dailyLimit").GetProperty("amount")));

        // The report itself (the daily limit of the page) does not change with the card's currency.
        var again = await DailyAsync();
        again.GetProperty("currencyId").GetGuid().Should().Be(usd);
        Amount(again.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(Amount(report.GetProperty("dailyLimit").GetProperty("amount")));
        Balances(again).Should().Be(Balances(report));

        // After an expense the converted card is read again: a negative balance converts with its sign.
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Ремонт");
        await Client.CreateOperationReturningIdAsync(main.Id, expenseType, 1400m, RealToday, currencyId: usd);
        var reportAfter = await DailyAsync();
        var eurAfter = await DailyInAsync(eur);
        Balances(reportAfter).Cash.Should().Be(-275m);
        Balances(reportAfter).Free.Should().BeNegative();
        Balances(eurAfter).Should().Be(Times(Balances(reportAfter), 0.8m));
    }

    [Fact]
    public async Task Currency_without_a_rate_is_RateMissing_with_the_reason_and_a_currency_without_a_rate_to_the_report_is_only_partial()
    {
        // The rate fake serves the real today: the business date is the real today too (rates are not after asOf).
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(RealToday.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var fake = new FrankfurterFake(Fixture.Factory.GetFrankfurterTestOverride());
        fake.SetCatalog(("USD", "Dollar"), ("EUR", "Euro"), ("GBP", "Pound"), ("XYZ", "Test"));
        fake.SetRate("EUR", "USD", 1.25m);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR")).Id;
        await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        await Client.CreateWalletAsync(100m, AccountingStart, "Евро", currencyId: eur);
        (await Client.PostAsync("/api/v1/exchange-rates/refresh", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        // Created after the refresh: no rate to anything yet.
        var gbp = (await Client.CreateCurrencyAsync("GBP")).Id;
        var xyz = (await Client.CreateCurrencyAsync("XYZ")).Id;
        await Client.CreateWalletAsync(50m, AccountingStart, "Без курса", currencyId: xyz);

        // GBP has no rate at all — the currency is unavailable and the reason names the lost currencies.
        var inGbp = await DailyInAsync(gbp);
        var conversion = inGbp.GetProperty("conversion");
        conversion.GetProperty("status").GetString().Should().Be("RateMissing");
        conversion.GetProperty("reportCurrencyId").GetGuid().Should().Be(usd);
        conversion.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).Should()
            .BeEquivalentTo("Нет курса USD → GBP", "Нет курса EUR → GBP");

        // XYZ has no rate to the report currency: partial in USD and in EUR alike, EUR stays available.
        var report = await DailyAsync();
        report.GetProperty("balances").GetProperty("freeCoverage").GetProperty("status").GetString().Should().Be("Partial");
        var inEur = await DailyInAsync(eur);
        inEur.GetProperty("conversion").GetProperty("status").GetString().Should().Be("Converted");
        inEur.GetProperty("balances").GetProperty("freeCoverage").GetProperty("status").GetString().Should().Be("Partial");
        inEur.GetProperty("balances").GetProperty("totalCoverage").GetProperty("status").GetString().Should().Be("Partial");
        Balances(inEur).Free.Should().Be(900m);
    }

    [Fact]
    public async Task Unknown_currency_is_400()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);

        var response = await Client.GetAsync($"/api/v1/reporting/daily-finance?currencyId={Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("currencyId");
    }
}

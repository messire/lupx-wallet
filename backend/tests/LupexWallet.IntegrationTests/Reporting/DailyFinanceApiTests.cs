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
}

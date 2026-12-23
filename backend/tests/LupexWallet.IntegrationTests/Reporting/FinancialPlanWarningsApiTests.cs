using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// #142 (ADR-0031) through the real API, 12 Dec 2026, primary currency USD: the financial plan and the matrix of a saved plan warn
/// only about real gaps. A current month without exclusions has no reason; a wallet in a currency without a rate is an exclusion
/// with its pair, named by the reasons of every metric it leaves incomplete; a refresh that brings no rate keeps it; a manually
/// entered rate removes exactly the reason it fixes; a debt budget of 500 USD a month without an account or a day is counted once
/// and leaves nothing partial. Every response is checked against openapi.yaml.
/// </summary>
public sealed class FinancialPlanWarningsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private readonly FrankfurterFake _fake = new(fixture.Factory.GetFrankfurterTestOverride());

    private static decimal? Dec(JsonElement value) => value.ValueKind == JsonValueKind.Null
        ? null
        : decimal.Parse(value.ValueKind == JsonValueKind.Object ? value.GetProperty("amount").GetString()! : value.GetString()!, CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> PlanAsync()
    {
        var plan = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan"));
        FinancialPlanContract.Create().Validate(plan);
        return plan;
    }

    private async Task<JsonElement> MatrixAsync(Guid id)
    {
        var matrix = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/matrix"));
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(matrix);
        return matrix;
    }

    private static JsonElement Coverage(JsonElement totals, string metric) =>
        totals.GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("metric").GetString() == metric);

    private static List<JsonElement> Exclusions(JsonElement model) => model.GetProperty("exclusions").EnumerateArray().ToList();

    private static JsonElement MatrixMonth(JsonElement matrix, string month) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month);

    private sealed record World(Guid Usd, Guid WalletId);

    /// <summary>12 Dec 2026; the primary wallet: 10 000 USD since 2025.</summary>
    private async Task<World> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10_000m, new DateOnly(2025, 1, 1), "Основной", currencyId: usd);
        return new World(usd, wallet.Id);
    }

    /// <summary>A wallet «Deel» with 350 in a currency the rate service does not know (no rate at all).</summary>
    private async Task<(Guid CurrencyId, Guid WalletId)> AddWalletWithoutRateAsync()
    {
        var currency = await Client.CreateCurrencyAsync("T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Без курса");
        var wallet = await Client.CreateWalletAsync(350m, new DateOnly(2025, 1, 1), "Deel", currencyId: currency.Id);
        return (currency.Id, wallet.Id);
    }

    private async Task ManualRateAsync(Guid from, Guid to, string rate, DateOnly? date = null) =>
        await ReadAsync(await Client.PutAsJsonAsync("/api/v1/exchange-rates/manual", new { FromCurrencyId = from, ToCurrencyId = to, Rate = rate, Date = date }));

    [Fact]
    public async Task Current_month_without_exclusions_has_no_reason_and_tells_the_unknown_start_reserve_at_the_value()
    {
        await ArrangeAsync();

        var plan = await PlanAsync();

        Exclusions(plan).Should().BeEmpty();
        var totals = plan.GetProperty("totals");
        foreach (var coverage in totals.GetProperty("coverage").EnumerateArray())
        {
            coverage.GetProperty("status").GetString().Should().Be("Complete", coverage.GetProperty("metric").GetString());
            coverage.GetProperty("details").GetArrayLength().Should().Be(0);
        }

        var balances = totals.GetProperty("balances");
        (Dec(balances.GetProperty("freeEnd")), Dec(balances.GetProperty("reservedEnd"))).Should().Be(((decimal?)10_000m, (decimal?)0m));
        balances.GetProperty("reservedStart").ValueKind.Should().Be(JsonValueKind.Null, "unknown, never zero");
        balances.GetProperty("freeStart").ValueKind.Should().Be(JsonValueKind.Null);
        var reason = balances.GetProperty("reservedStartReason");
        (reason.GetProperty("code").GetString(), reason.GetProperty("kind").GetString(), reason.GetProperty("scope").GetString())
            .Should().Be(("ReserveHistoryNotStored", "Limitation", "Start"));
    }

    [Fact]
    public async Task A_missing_rate_stays_after_a_refresh_without_a_result_and_a_manual_rate_removes_only_what_it_fixes()
    {
        var w = await ArrangeAsync();
        var (currency, deel) = await AddWalletWithoutRateAsync();

        // ---- The gap: the wallet's balance today (the latest rate) and on 30.11 (the rate of that date). ----
        var plan = await PlanAsync();
        var exclusions = Exclusions(plan);
        var latest = exclusions.Single(e => e.GetProperty("rate").GetProperty("basis").GetString() == "Latest");
        latest.GetProperty("sourceType").GetString().Should().Be("Account");
        latest.GetProperty("walletId").GetGuid().Should().Be(deel);
        (Dec(latest.GetProperty("amount")), latest.GetProperty("amount").GetProperty("currencyId").GetGuid()).Should().Be(((decimal?)350m, currency));
        var pair = latest.GetProperty("rate");
        (pair.GetProperty("fromCurrencyId").GetGuid(), pair.GetProperty("toCurrencyId").GetGuid(), pair.GetProperty("date").ValueKind)
            .Should().Be((currency, w.Usd, JsonValueKind.Null), "the latest rate has no date");
        latest.GetProperty("reasonCode").GetString().Should().Be("RateMissing");
        latest.GetProperty("metrics").EnumerateArray().Select(m => m.GetString()).Should().Equal("CashBalance", "ReservedBalance", "FreeBalance");
        var historical = exclusions.Single(e => e.GetProperty("rate").GetProperty("basis").GetString() == "Historical");
        historical.GetProperty("rate").GetProperty("date").GetString().Should().Be("2026-11-30");
        historical.GetProperty("metrics").EnumerateArray().Select(m => m.GetString()).Should().NotContain("FreeBalance");

        // One cause — several metrics: each names the same exclusion.
        var latestId = latest.GetProperty("id").GetInt32();
        foreach (var metric in new[] { "CashBalance", "ReservedBalance", "FreeBalance" })
        {
            var coverage = Coverage(plan.GetProperty("totals"), metric);
            coverage.GetProperty("status").GetString().Should().Be("Partial");
            coverage.GetProperty("details").EnumerateArray()
                .Should().Contain(d => d.GetProperty("kind").GetString() == "RateMissing" && d.GetProperty("scope").GetString() == "Metric"
                                       && d.GetProperty("exclusionIds").EnumerateArray().Any(id => id.GetInt32() == latestId));
        }

        Dec(plan.GetProperty("totals").GetProperty("balances").GetProperty("freeEnd")).Should().Be(10_000m, "350 are left out, not counted 1:1");

        // ---- «Обновить курсы» brings nothing for this currency: the exclusion stays. ----
        _fake.RatesFailure = FrankfurterFakeFailure.EmptyArray;
        (await Client.PostAsync("/api/v1/exchange-rates/refresh", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        Exclusions(await PlanAsync()).Should().HaveCount(2);

        // ---- «Указать вручную», the latest rate: the amounts at the end are complete, the start of the month is still not. ----
        await ManualRateAsync(currency, w.Usd, "1.1");
        plan = await PlanAsync();
        Exclusions(plan).Should().ContainSingle().Which.GetProperty("rate").GetProperty("basis").GetString().Should().Be("Historical");
        foreach (var metric in new[] { "ReservedBalance", "FreeBalance" })
        {
            Coverage(plan.GetProperty("totals"), metric).GetProperty("status").GetString().Should().Be("Complete");
        }

        var cash = Coverage(plan.GetProperty("totals"), "CashBalance");
        cash.GetProperty("status").GetString().Should().Be("Partial");
        cash.GetProperty("details").EnumerateArray().Should().ContainSingle().Which.GetProperty("scope").GetString().Should().Be("Start");
        Dec(plan.GetProperty("totals").GetProperty("balances").GetProperty("freeEnd")).Should().Be(10_000m + 350m * 1.1m);

        // ---- The rate of 30.11: nothing is left. ----
        await ManualRateAsync(currency, w.Usd, "1.0", new DateOnly(2026, 11, 30));
        plan = await PlanAsync();
        Exclusions(plan).Should().BeEmpty();
        plan.GetProperty("totals").GetProperty("coverage").EnumerateArray()
            .Should().OnlyContain(c => c.GetProperty("status").GetString() == "Complete");
        Dec(plan.GetProperty("totals").GetProperty("balances").GetProperty("cashStart")).Should().Be(10_000m + 350m);
    }

    [Fact]
    public async Task Debt_budget_of_500_a_month_without_an_account_or_a_day_has_no_warning_in_any_month_of_the_matrix()
    {
        var w = await ArrangeAsync();
        var debt = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Ивану", TargetAmount = "3000", CurrencyId = w.Usd, Kind = "Debt", Priority = 1,
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var goal = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "5000", CurrencyId = w.Usd, Kind = "Goal", Priority = 0,
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var created = await ReadAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "План", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 3, 31), CurrencyId = w.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        var planId = created.GetProperty("id").GetGuid();
        await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{planId}/template", new
        {
            Version = created.GetProperty("version").GetInt32(),
            Entries = new object[]
            {
                new { Kind = "DebtRepayment", SourceId = (Guid?)null, Amount = "500", CurrencyId = w.Usd },
                new { Kind = "GoalSaving", SourceId = (Guid?)goal, Amount = "200", CurrencyId = w.Usd },
            },
        }));

        var matrix = await MatrixAsync(planId);

        matrix.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete");
        matrix.GetProperty("coverage").GetProperty("details").GetArrayLength().Should().Be(0);
        Exclusions(matrix).Should().BeEmpty();
        var months = new[] { "2026-12", "2027-01", "2027-02", "2027-03" };
        for (var i = 0; i < months.Length; i++)
        {
            var month = MatrixMonth(matrix, months[i]);
            month.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete", months[i]);
            month.GetProperty("coverage").GetProperty("reasons").GetArrayLength().Should().Be(0, months[i]);
            var free = month.GetProperty("closingFreeCoverage");
            free.GetProperty("status").GetString().Should().Be("Complete", months[i]);
            free.GetProperty("details").GetArrayLength().Should().Be(0, months[i]);
            // 500 to the debt and 200 to the goal, each exactly once a month.
            Dec(month.GetProperty("closing").GetProperty("reserved")).Should().Be(700m * (i + 1), months[i]);
            Dec(month.GetProperty("closing").GetProperty("free")).Should().Be(10_000m - 700m * (i + 1), months[i]);
            var item = month.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("kind").GetString() == "DebtRepayment");
            Dec(item.GetProperty("amounts").GetProperty("planned")).Should().Be(500m, months[i]);
            Dec(item.GetProperty("fundBudget").GetProperty("allocations").EnumerateArray()
                .Single(a => a.GetProperty("fundId").GetGuid() == debt).GetProperty("amount")).Should().Be(500m, months[i]);
        }

        // The main page of the same scope: the free at the end of December is complete too.
        var plan = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"));
        FinancialPlanContract.Create().Validate(plan);
        Coverage(plan.GetProperty("totals"), "FreeBalance").GetProperty("status").GetString().Should().Be("Complete");
        Coverage(plan.GetProperty("totals"), "ReservedBalance").GetProperty("status").GetString().Should().Be("Complete");

        // ---- A real gap: a wallet without a rate. The free of every month names it; a manual rate removes it. ----
        var (currency, _) = await AddWalletWithoutRateAsync();
        matrix = await MatrixAsync(planId);
        matrix.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        var exclusion = Exclusions(matrix).Single(e => e.GetProperty("rate").GetProperty("basis").GetString() == "Latest");
        exclusion.GetProperty("rate").GetProperty("fromCurrencyId").GetGuid().Should().Be(currency);
        foreach (var name in months)
        {
            var free = MatrixMonth(matrix, name).GetProperty("closingFreeCoverage");
            free.GetProperty("status").GetString().Should().Be("Partial", name);
            free.GetProperty("details").EnumerateArray().Should().Contain(d =>
                d.GetProperty("kind").GetString() == "RateMissing"
                && d.GetProperty("exclusionIds").EnumerateArray().Any(id => id.GetInt32() == exclusion.GetProperty("id").GetInt32()), name);
        }

        await ManualRateAsync(currency, w.Usd, "1.1");
        await ManualRateAsync(currency, w.Usd, "1.1", new DateOnly(2026, 11, 30));
        matrix = await MatrixAsync(planId);
        matrix.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete");
        Exclusions(matrix).Should().BeEmpty();
        Dec(MatrixMonth(matrix, "2026-12").GetProperty("closing").GetProperty("free")).Should().Be(10_000m + 385m - 700m);
    }
}

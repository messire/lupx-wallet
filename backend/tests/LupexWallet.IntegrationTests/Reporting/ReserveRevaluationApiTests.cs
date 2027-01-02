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
/// #160 (ADR-0032 §3–§5, contract #159/#160 R1–R4) on PostgreSQL through the API: every reporting view — the free-funds overview,
/// daily-finance (dashboard), the financial plan (planning overview) and wallet-reservations — sees the whole-wallet positions with
/// one coverage and agrees for one report currency; a rate change revalues without journal lines; a change of the primary account
/// and of the report currency leaves the historical facts as they are; the forecast releases a linked payment once by the fact's
/// rule (PaymentReleasePlanner); a missing rate is an incomplete estimate with the pair and the amount, never a false zero.
/// General positions are written through ReserveFundCommand (the HTTP form of the new write ships with #161).
/// </summary>
public sealed class ReserveRevaluationApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static DateOnly Today => MultiCurrencyWorld.Today;

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        return world;
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Guid> NewFundAsync(Guid currencyId, string name) => (await Client.CreateFundAsync(currencyId, 100000m, name: name)).Id;

    private async Task ReserveAsync(Guid fundId, Guid walletId, Guid? accountId, Guid currencyId, decimal amount)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ReserveFundCommand(fundId, accountId, amount, walletId, currencyId));
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private Task<long> JournalRowsAsync() => CountAsync("SELECT count(*) FROM funds.fund_reserve_entries");

    private async Task DeleteLatestRatesAsync(Guid currencyId)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "DELETE FROM exchange_rates.latest_exchange_rates WHERE from_currency_id = @c OR to_currency_id = @c; " +
            "DELETE FROM exchange_rates.historical_exchange_rates WHERE from_currency_id = @c OR to_currency_id = @c", connection);
        command.Parameters.AddWithValue("c", currencyId);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Free now of the four views in one report currency (null — the currency of the primary wallet).</summary>
    private async Task<(decimal FreeFunds, decimal Daily, decimal Plan, decimal PlanReserved)> FreeEverywhereAsync(Guid? currencyId = null)
    {
        var query = currencyId is { } c ? $"&currencyId={c}" : string.Empty;
        var plan = await GetAsync($"/api/v1/reporting/financial-plan?scope=SpendableIncluded{query}");
        var daily = await GetAsync($"/api/v1/reporting/daily-finance{(currencyId is { } d ? $"?currencyId={d}" : string.Empty)}");
        var freeFunds = await GetAsync("/api/v1/reporting/free-funds");
        var position = plan.GetProperty("position");
        return (
            Amount(freeFunds.GetProperty("freeAmount")),
            Amount(daily.GetProperty("balances").GetProperty("free")),
            Amount(position.GetProperty("free")),
            Amount(position.GetProperty("reserved")));
    }

    private async Task<Guid> PlanAsync(Guid walletId, Guid currencyId, decimal amount, DateOnly date, Guid fundId, Guid expenseTypeId)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = expenseTypeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = date,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var planId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/fund-link", new { FundId = fundId })).EnsureSuccessStatusCode();
        return planId;
    }

    // ---- R1: §5 example 1 — a rate change, every view, no journal line ----

    [Fact]
    public async Task R1_WholeWalletReserve300Eur_Free670Then655_InEveryView_WithoutJournalLines()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);
        var journal = await JournalRowsAsync();

        (await FreeEverywhereAsync()).Should().Be((670m, 670m, 670m, 330m), "free-funds, daily-finance and the plan see the whole-wallet position once");
        Amount((await GetAsync($"/api/v1/funds/wallet-reservations/{wallet.Id}")).GetProperty("free")).Should().Be(670m);

        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.15m);

        (await FreeEverywhereAsync()).Should().Be((655m, 655m, 655m, 345m));
        Amount((await GetAsync($"/api/v1/funds/wallet-reservations/{wallet.Id}")).GetProperty("free")).Should().Be(655m);
        (await JournalRowsAsync()).Should().Be(journal, "a revaluation is not a contribution, a spending or a release");
        Amount((await GetAsync($"/api/v1/funds/{fund}")).GetProperty("allocations")[0].GetProperty("amount")).Should().Be(300m, "the nominal is kept");
    }

    // ---- R2: §5 example 2 — report currencies USD and EUR, general then addressed ----

    [Fact]
    public async Task R2_General700Eur_ThenAddressed100Eur_Available670InEveryView_InUsdAndEur()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 500m));
        await ReserveAsync(await NewFundAsync(world.Eur, "Общий"), wallet.Id, null, world.Eur, 700m);

        (await FreeEverywhereAsync()).Should().Be((780m, 780m, 780m, 770m), "1550 − 700 × 1.10");

        await ReserveAsync(await NewFundAsync(world.Eur, "Адресный"), wallet.Id, wallet.Account(world.Eur).Id, world.Eur, 100m);

        var usd = await FreeEverywhereAsync();
        usd.Should().Be((670m, 670m, 670m, 880m), "the full value of 800 EUR, subtracted once");
        var eur = await FreeEverywhereAsync(world.Eur);
        eur.Daily.Should().BeApproximately(670m / 1.10m, 0.01m, "the same position in the report currency EUR");
        eur.Plan.Should().BeApproximately(670m / 1.10m, 0.01m);
        eur.PlanReserved.Should().BeApproximately(800m, 0.01m);

        var reservations = await GetAsync($"/api/v1/funds/wallet-reservations/{wallet.Id}");
        reservations.GetProperty("accounts").EnumerateArray()
            .Select(a => (a.GetProperty("currencyId").GetGuid(), Amount(a.GetProperty("reserved"))))
            .Should().BeEquivalentTo(new[] { (world.Usd, 330m), (world.Eur, 500m) }, "general 400 EUR + 330 USD, addressed 100 EUR");
    }

    // ---- contract acceptance (#174): a change of the primary account and of the report currency, historical facts unchanged ----

    [Fact]
    public async Task PrimaryAccountAndReportCurrencyChange_RevalueTheReserve_HistoricalFactsUnchanged()
    {
        var world = await WorldAsync();
        // Both directions (the primary currency of the rates follows the primary wallet's currency, ADR-0013 §6): EUR→USD 1.25.
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.25m);
        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.8m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1100m), (world.Eur, 0m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);
        var expense = await world.ExpenseAsync(wallet.Id, world.Usd, 100m, date: Today.AddDays(-1));
        var journal = await JournalRowsAsync();
        var plan = await GetAsync($"/api/v1/reporting/financial-plan?scope=SpendableIncluded&currencyId={world.Usd}");
        var actualExpense = Amount(plan.GetProperty("totals").GetProperty("actual").GetProperty("expense"));
        actualExpense.Should().Be(100m);
        (await FreeEverywhereAsync()).Should().Be((625m, 625m, 625m, 375m), "1100 − 100 − 300 × 1.25");

        // The primary account becomes the EUR one: the wallet currency and the report currency of free-funds become EUR, the
        // uncovered rest of the general position moves to the EUR account — the same money, revalued, nothing rewritten.
        var patch = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new Dictionary<string, object?>
        {
            ["name"] = "Кошелёк", ["walletTypeId"] = wallet.WalletTypeId, ["includeInTotal"] = true, ["displayOrder"] = 0,
            ["primaryAccountId"] = wallet.Account(world.Eur).Id,
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());

        var freeFunds = await GetAsync("/api/v1/reporting/free-funds");
        freeFunds.GetProperty("freeAmount").GetProperty("currencyId").GetGuid().Should().Be(world.Eur);
        Amount(freeFunds.GetProperty("freeAmount")).Should().Be(500m, "625 USD × 0.8");
        var inUsd = await FreeEverywhereAsync(world.Usd);
        (inUsd.Daily, inUsd.Plan, inUsd.PlanReserved).Should().Be((625m, 625m, 375m), "the same reserve in the report currency USD");
        var inEur = await FreeEverywhereAsync(world.Eur);
        (inEur.Daily, inEur.Plan, inEur.PlanReserved).Should().Be((500m, 500m, 300m));

        (await JournalRowsAsync()).Should().Be(journal, "neither the primary account nor the report currency writes the journal");
        var after = await GetAsync($"/api/v1/reporting/financial-plan?scope=SpendableIncluded&currencyId={world.Usd}");
        Amount(after.GetProperty("totals").GetProperty("actual").GetProperty("expense")).Should().Be(actualExpense, "the fact keeps its value");
        var operation = await GetAsync($"/api/v1/operations/{expense.Id}");
        Amount(operation.GetProperty("amount")).Should().Be(100m);
        operation.GetProperty("amount").GetProperty("currencyId").GetGuid().Should().Be(world.Usd);
        Amount((await GetAsync($"/api/v1/funds/{fund}")).GetProperty("allocations")[0].GetProperty("amount")).Should().Be(300m);
    }

    // ---- R3: a future linked payment releases the whole-wallet reserve once, by the rule of the fact ----

    [Fact]
    public async Task R3_FuturePayment110Usd_ReleasesTheWholeWalletReserve100EurOnce_ByThePlannerRule()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);
        var date = Today.AddDays(3);
        await PlanAsync(wallet.Id, world.Usd, 110m, date, fund, world.ExpenseTypeId);
        await PlanAsync(wallet.Id, world.Usd, 330m, date.AddDays(1), fund, world.ExpenseTypeId);

        var plan = await GetAsync(
            $"/api/v1/reporting/financial-plan?scope=SpendableIncluded&from={Today:yyyy-MM-dd}&to={date.AddDays(5):yyyy-MM-dd}&currencyId={world.Usd}");

        var movements = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Where(m => m.GetProperty("reserveRelease").GetProperty("status").GetString() == "Released")
            .OrderBy(m => m.GetProperty("projectionDate").GetString())
            .ToList();
        movements.Should().HaveCount(2);
        var first = movements[0].GetProperty("reserveRelease").GetProperty("releases").EnumerateArray().Should().ContainSingle().Subject;
        Amount(first.GetProperty("amount").GetProperty("amount")).Should().Be(110m);
        Amount(first.GetProperty("positionAmount")).Should().Be(100m, "110 USD at 1.10 — the whole-wallet position in EUR");
        first.GetProperty("positionAmount").GetProperty("currencyId").GetGuid().Should().Be(world.Eur);
        first.GetProperty("accountId").GetGuid().Should().Be(wallet.Account(world.Usd).Id);
        var second = movements[1].GetProperty("reserveRelease").GetProperty("releases").EnumerateArray().Should().ContainSingle().Subject;
        Amount(second.GetProperty("positionAmount")).Should().Be(200m, "only the rest 200 EUR — never released twice");
        Amount(second.GetProperty("amount").GetProperty("amount")).Should().Be(220m);

        Amount(plan.GetProperty("totals").GetProperty("balances").GetProperty("reservedEnd")).Should().Be(0m);
        Amount(plan.GetProperty("totals").GetProperty("balances").GetProperty("freeEnd")).Should().Be(560m, "1000 − 440, the reserve released once");
        var journal = await JournalRowsAsync();
        await GetAsync("/api/v1/reporting/daily-finance");
        (await JournalRowsAsync()).Should().Be(journal, "a forecast never writes");
    }

    // ---- R4: no GBP rate — pair and amount named, the reserve is not zero ----

    [Fact]
    public async Task R4_NoGbpRate_OverviewAndPlan_NameThePairAndTheAmount_TheReserveIsNotZero()
    {
        var world = await WorldAsync();
        await world.SetLatestRateAsync(world.Gbp, world.Usd, 1.25m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Gbp, "Лондон");
        await ReserveAsync(fund, wallet.Id, null, world.Gbp, 50m);
        (await FreeEverywhereAsync()).Should().Be((937.5m, 937.5m, 937.5m, 62.5m));

        await DeleteLatestRatesAsync(world.Gbp);

        var freeFunds = await GetAsync("/api/v1/reporting/free-funds");
        var missing = freeFunds.GetProperty("reserveMissingRates").EnumerateArray().Should().ContainSingle().Subject;
        (missing.GetProperty("fromCurrencyId").GetGuid(), missing.GetProperty("toCurrencyId").GetGuid(), Amount(missing.GetProperty("amount")))
            .Should().Be((world.Gbp, world.Usd, 50m));
        missing.GetProperty("walletId").GetGuid().Should().Be(wallet.Id);
        freeFunds.GetProperty("wallets")[0].GetProperty("reserveMissingRates").GetArrayLength().Should().Be(1);

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        var reserved = plan.GetProperty("totals").GetProperty("coverage").EnumerateArray()
            .Single(c => c.GetProperty("metric").GetString() == "ReservedBalance");
        reserved.GetProperty("status").GetString().Should().Be("Partial", "never a complete zero");
        var reason = reserved.GetProperty("details").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "ReserveRateMissing");
        reason.GetProperty("text").GetString().Should().Be("Нет курса GBP→USD: резерв 50 GBP не оценён");
        reason.GetProperty("rateCurrencyId").GetGuid().Should().Be(world.Gbp);
        reason.GetProperty("rateToCurrencyId").GetGuid().Should().Be(world.Usd);
        Amount(reason.GetProperty("amount")).Should().Be(50m);

        var daily = await GetAsync("/api/v1/reporting/daily-finance");
        var freeCoverage = daily.GetProperty("balances").GetProperty("freeCoverage");
        freeCoverage.GetProperty("status").GetString().Should().Be("Partial");
        freeCoverage.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).Should().Contain("Нет курса GBP→USD: резерв 50 GBP не оценён");
    }

    [Fact]
    public async Task R4_ForecastReleaseWithoutARate_IsAnIncompleteEstimate_WithThePairAndTheAmount_NeverAFalseRelease()
    {
        var world = await WorldAsync();
        await world.SetLatestRateAsync(world.Gbp, world.Usd, 1.25m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Gbp, "Лондон");
        await ReserveAsync(fund, wallet.Id, null, world.Gbp, 50m);
        var date = Today.AddDays(3);
        await PlanAsync(wallet.Id, world.Usd, 100m, date, fund, world.ExpenseTypeId);
        await DeleteLatestRatesAsync(world.Gbp);

        var plan = await GetAsync(
            $"/api/v1/reporting/financial-plan?scope=SpendableIncluded&from={Today:yyyy-MM-dd}&to={date.AddDays(2):yyyy-MM-dd}&currencyId={world.Usd}");

        var release = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
            .Single(m => m.GetProperty("reserveRelease").GetProperty("status").GetString() == "Released")
            .GetProperty("reserveRelease");
        release.GetProperty("releases").GetArrayLength().Should().Be(0, "no partial plan: nothing is released");
        var missing = release.GetProperty("missingRates").EnumerateArray().Should().ContainSingle().Subject;
        (missing.GetProperty("fromCurrencyId").GetGuid(), missing.GetProperty("toCurrencyId").GetGuid(), Amount(missing.GetProperty("amount")))
            .Should().Be((world.Usd, world.Gbp, 100m));
        var free = plan.GetProperty("totals").GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("metric").GetString() == "FreeBalance");
        free.GetProperty("status").GetString().Should().Be("Partial");
        free.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("text").GetString())
            .Should().Contain(new[]
            {
                "Нет курса GBP→USD: резерв 50 GBP не оценён",
                "Нет курса USD→GBP: освобождение резерва по платежу 100 USD не оценено",
            });
        Amount(plan.GetProperty("forecast").GetProperty("days").EnumerateArray().Last().GetProperty("reserveRelease")).Should().Be(0m);
    }

    // ---- #160 acceptance gap: fund currency ≠ account currency ≠ reserve currency, every view in one report currency ----

    /// <summary>
    /// §5 example 1 with a fund in GBP: reserve 300 EUR of the whole wallet, the only account in USD (EUR→USD 1.10, GBP→USD 1.25,
    /// so EUR→GBP 0.88). The fund card and GET /funds value the position in the fund currency (264 GBP) — the same amount the
    /// plan and daily-finance show as reserved in the report currency GBP; in USD every view (free-funds, total-amount,
    /// wallet-reservations, daily-finance, the plan) shows reserved 330 and free 670. A linked future payment 110 USD releases
    /// 100 EUR of the position once in both report currencies; the cash-flow forecast starts from cash (reserves do not leave
    /// the account). A rate change revalues everything consistently without journal lines.
    /// </summary>
    [Fact]
    public async Task R1_FundGbp_Reserve300Eur_AccountUsd_EveryViewAgrees_InOneReportCurrency()
    {
        var world = await WorldAsync();
        await world.SetLatestRateAsync(world.Gbp, world.Usd, 1.25m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Gbp, "Лондон");
        var reserve = await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/reserve",
            new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "300" });
        reserve.StatusCode.Should().Be(HttpStatusCode.OK, await reserve.Content.ReadAsStringAsync());
        var date = Today.AddDays(3);
        await PlanAsync(wallet.Id, world.Usd, 110m, date, fund, world.ExpenseTypeId);
        var journal = await JournalRowsAsync();

        await AssertEveryViewAsync(usdReserved: 330m, gbpReserved: 264m, eurToUsd: 1.10m);

        // The linked payment releases 100 EUR of the position once — the same release in the report currencies USD and GBP.
        foreach (var (currency, reservedEnd, freeEnd) in new[] { (world.Usd, 220m, 670m), (world.Gbp, 176m, 536m) })
        {
            var plan = await GetAsync(
                $"/api/v1/reporting/financial-plan?scope=SpendableIncluded&from={Today:yyyy-MM-dd}&to={date.AddDays(2):yyyy-MM-dd}&currencyId={currency}");
            var release = plan.GetProperty("forecast").GetProperty("movements").EnumerateArray()
                .Single(m => m.GetProperty("reserveRelease").GetProperty("status").GetString() == "Released")
                .GetProperty("reserveRelease").GetProperty("releases").EnumerateArray().Should().ContainSingle().Subject;
            Amount(release.GetProperty("positionAmount")).Should().Be(100m, "110 USD at 1.10 — in the position currency EUR");
            release.GetProperty("positionAmount").GetProperty("currencyId").GetGuid().Should().Be(world.Eur);
            var balances = plan.GetProperty("totals").GetProperty("balances");
            Amount(balances.GetProperty("reservedEnd")).Should().Be(reservedEnd, "the rest 200 EUR in the report currency");
            Amount(balances.GetProperty("freeEnd")).Should().Be(freeEnd, "the payment is covered by the reserve, free is unchanged");
        }

        var cashFlow = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        Amount(cashFlow.GetProperty("startBalance")).Should().Be(1000m, "a reserve does not leave the account — the forecast starts from cash");
        cashFlow.GetProperty("startBalance").GetProperty("currencyId").GetGuid().Should().Be(world.Usd);
        Amount(cashFlow.GetProperty("endBalance")).Should().Be(890m);

        // §5 example 1: EUR→USD 1.10 → 1.15 revalues every view the same way (EUR→GBP 0.92), the nominal and the journal stay.
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.15m);
        await AssertEveryViewAsync(usdReserved: 345m, gbpReserved: 276m, eurToUsd: 1.15m);
        (await JournalRowsAsync()).Should().Be(journal, "a revaluation is not a contribution, a spending or a release");

        async Task AssertEveryViewAsync(decimal usdReserved, decimal gbpReserved, decimal eurToUsd)
        {
            var usdFree = 1000m - usdReserved;
            var because = $"EUR→USD {eurToUsd}";

            // The fund card and the list value the position in the fund currency GBP; the nominal stays 300 EUR.
            var card = await GetAsync($"/api/v1/funds/{fund}");
            var listed = (await GetAsync("/api/v1/funds")).GetProperty("data").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == fund);
            foreach (var view in new[] { card, listed })
            {
                Amount(view.GetProperty("reserved")).Should().Be(gbpReserved, because);
                view.GetProperty("reserved").GetProperty("currencyId").GetGuid().Should().Be(world.Gbp);
                view.GetProperty("missingRateCurrencyIds").GetArrayLength().Should().Be(0);
                var position = view.GetProperty("allocations").EnumerateArray().Should().ContainSingle().Subject;
                (Amount(position.GetProperty("amount")), position.GetProperty("amount").GetProperty("currencyId").GetGuid())
                    .Should().Be((300m, world.Eur), "the nominal in the position currency");
                position.GetProperty("accountId").ValueKind.Should().Be(JsonValueKind.Null, "a whole-wallet position");
                Amount(position.GetProperty("convertedAmount")).Should().Be(gbpReserved, because);
                Amount(position.GetProperty("deficit")).Should().Be(0m);
            }

            // Report currency USD (the primary wallet): every view sees the same reserve once.
            (await FreeEverywhereAsync()).Should().Be((usdFree, usdFree, usdFree, usdReserved), because);
            (await FreeEverywhereAsync(world.Usd)).Should().Be((usdFree, usdFree, usdFree, usdReserved), because);
            var freeFunds = await GetAsync("/api/v1/reporting/free-funds");
            Amount(freeFunds.GetProperty("reservedAmount")).Should().Be(usdReserved, because);
            freeFunds.GetProperty("reserveMissingRates").GetArrayLength().Should().Be(0);
            var total = await GetAsync("/api/v1/reporting/total-amount");
            (Amount(total.GetProperty("reservedAmount")), Amount(total.GetProperty("freeAmount"))).Should().Be((usdReserved, usdFree), because);
            var reservations = await GetAsync($"/api/v1/funds/wallet-reservations/{wallet.Id}");
            (Amount(reservations.GetProperty("reserved")), Amount(reservations.GetProperty("free"))).Should().Be((usdReserved, usdFree), because);
            var dailyUsd = await GetAsync($"/api/v1/reporting/daily-finance?currencyId={world.Usd}");
            Amount(dailyUsd.GetProperty("balances").GetProperty("reserved")).Should().Be(usdReserved, because);

            // Report currency GBP (the fund currency): reserved equals the fund card, free is the USD free at GBP→USD 1.25.
            var gbp = await FreeEverywhereAsync(world.Gbp);
            (gbp.Daily, gbp.Plan, gbp.PlanReserved).Should().Be((usdFree / 1.25m, usdFree / 1.25m, gbpReserved), because);
            var dailyGbp = await GetAsync($"/api/v1/reporting/daily-finance?currencyId={world.Gbp}");
            Amount(dailyGbp.GetProperty("balances").GetProperty("reserved")).Should().Be(gbpReserved, "the same reserve as on the fund card");
        }
    }

    // ---- IFundContributionFactsSource: a whole-wallet reserve is a contribution of its wallet ----

    [Fact]
    public async Task ContributionFacts_IncludeTheWholeWalletReserve_WithItsWallet_InThePositionCurrency()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);

        using var scope = Fixture.Factory.Services.CreateScope();
        var lines = await scope.ServiceProvider.GetRequiredService<IFundContributionFactsSource>()
            .ListReserveMovementsAsync(Today.AddDays(-1), Today.AddDays(1), CancellationToken.None);

        var line = lines.Should().ContainSingle(l => l.FundId.Value == fund).Subject;
        (line.AccountId, line.WalletId.Value, line.CurrencyId.Value, line.Amount).Should().Be(((LupexWallet.SharedKernel.AccountId?)null, wallet.Id, world.Eur, 300m));
    }
}

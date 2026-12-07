using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.ReferenceData.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// Issue #67 (ADR-0019): планы расходов на реальной БД через API — CRUD Planning (/spending-plans), 400/409, аудит,
/// ссылки на справочники (использование, слияние типов, удалённый кошелёк) и read model Reporting
/// (/reporting/spending-plans) сквозным путём. asOf = 2026-12-06 через подменённые часы; курсы подложены в таблицы
/// курсов (1 USD = 90 RUB), у EUR курса нет.
/// </summary>
public sealed class SpendingPlansApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Url = "/api/v1/spending-plans";
    private const string ReportUrl = "/api/v1/reporting/spending-plans";
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private sealed record Scenario(Guid Rub, Guid Usd, Guid Eur, Guid Main, Guid UsdWallet, Guid Food, Guid Sweets, Guid Transport);

    private static DateOnly Dec(int day) => new(2026, 12, day);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Dec(JsonElement value) => decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private void SetToday(DateOnly date) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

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

    private async Task<Scenario> ArrangeAsync()
    {
        SetToday(Dec(6));
        await AuthenticateAsync();
        var rub = (await Client.CreateCurrencyAsync("RUB", "Рубль")).Id;
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var main = await Client.CreateWalletAsync(5000m, AccountingStart, "Основной", currencyId: rub);
        var usdWallet = await Client.CreateWalletAsync(100m, AccountingStart, "Доллары", currencyId: usd);
        await SeedRateAsync(usd, rub, 90m);

        var food = await CreateTypeAsync("Еда");
        var sweets = await CreateTypeAsync("Сладкое", food);
        var transport = await CreateTypeAsync("Транспорт");
        return new Scenario(rub, usd, eur, main.Id, usdWallet.Id, food, sweets, transport);
    }

    private async Task<Guid> CreateTypeAsync(string name, Guid? parentId = null, string behavior = "Expense")
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operation-types", new { Name = name, BehaviorKind = behavior, ParentId = parentId });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> SpendAsync(Guid walletId, Guid currencyId, Guid typeId, decimal amount, DateOnly date)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId, CurrencyId = currencyId, OperationTypeId = typeId, Amount = amount, OperationDate = date,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PostPlanAsync(object body) => Client.PostAsJsonAsync(Url, body);

    private async Task<JsonElement> CreatePlanAsync(
        Guid currencyId, decimal amount = 1000m, DateOnly? start = null, DateOnly? end = null,
        Guid[]? walletIds = null, Guid[]? typeIds = null, string name = "Декабрь")
    {
        var response = await PostPlanAsync(new
        {
            Name = name, CurrencyId = currencyId, Amount = amount.ToString(CultureInfo.InvariantCulture),
            StartDate = start, EndDate = end, WalletIds = walletIds ?? [], OperationTypeIds = typeIds ?? [],
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> GetJsonAsync(string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync());
        return expected == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
    }

    private static async Task<string> DetailOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()!;

    // ---- CRUD ----

    [Fact]
    public async Task Create_WithoutDates_FromTodayToEndOfMonth_AndCrudRoundTrip()
    {
        var s = await ArrangeAsync();
        SetToday(Dec(12));

        var created = await CreatePlanAsync(s.Rub, typeIds: [s.Food, s.Food], walletIds: [s.Main]);

        created.GetProperty("startDate").GetString().Should().Be("2026-12-12");
        created.GetProperty("endDate").GetString().Should().Be("2026-12-31");
        created.GetProperty("status").GetString().Should().Be("Active");
        created.GetProperty("amount").GetString().Should().Be("1000");
        created.GetProperty("finishedOn").ValueKind.Should().Be(JsonValueKind.Null);
        created.GetProperty("operationTypeIds").EnumerateArray().Select(e => e.GetGuid()).Should().Equal(s.Food);
        var id = created.GetProperty("id").GetGuid();

        (await GetJsonAsync($"{Url}/{id}")).GetProperty("name").GetString().Should().Be("Декабрь");
        (await GetJsonAsync(Url)).EnumerateArray().Should().ContainSingle();

        var rename = await Client.PatchAsJsonAsync($"{Url}/{id}", new { Name = "Остаток декабря" });
        rename.StatusCode.Should().Be(HttpStatusCode.OK);
        (await rename.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString().Should().Be("Остаток декабря");

        (await Client.DeleteAsync($"{Url}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await GetJsonAsync($"{Url}/{id}", HttpStatusCode.NotFound);
        await GetJsonAsync($"{ReportUrl}/{id}", HttpStatusCode.NotFound);
        (await GetJsonAsync(Url)).EnumerateArray().Should().BeEmpty();
        (await Client.DeleteAsync($"{Url}/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var audit = await GetJsonAsync($"/api/v1/audit-entries?entityType=SpendingPlan&entityId={id}&limit=20");
        audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString())
            .Should().BeEquivalentTo(["Created", "Updated", "Deleted"]);
    }

    [Fact]
    public async Task Create_InvalidInput_Answers400()
    {
        var s = await ArrangeAsync();
        var income = await CreateTypeAsync("Зарплата", behavior: "Income");
        var archived = await CreateTypeAsync("Старое");
        (await Client.PostAsync($"/api/v1/operation-types/{archived}/archive", null)).EnsureSuccessStatusCode();

        object Body(object? start = null, object? end = null, decimal amount = 100m, string name = "П", Guid? currency = null,
            Guid[]? wallets = null, Guid[]? types = null) => new
        {
            Name = name, CurrencyId = currency ?? s.Rub, Amount = amount, StartDate = start, EndDate = end,
            WalletIds = wallets ?? [], OperationTypeIds = types ?? [],
        };

        var onlyStart = await PostPlanAsync(Body(start: Dec(1)));
        onlyStart.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailOf(onlyStart)).Should().Be("Даты начала и окончания задаются вместе.");
        (await PostPlanAsync(Body(end: Dec(1)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(start: Dec(5), end: Dec(4)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(start: new DateOnly(2027, 1, 1), end: new DateOnly(2028, 1, 2)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(amount: 0m))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(name: " "))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(currency: Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(wallets: [Guid.NewGuid()]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(types: [Guid.NewGuid()]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(types: [income]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(Body(types: [archived]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostPlanAsync(new { Name = "П", CurrencyId = s.Rub, WalletIds = Array.Empty<Guid>() })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await GetJsonAsync(Url)).EnumerateArray().Should().BeEmpty();
    }

    [Fact]
    public async Task Update_BaseChangeNeedsConfirmation_FinishedPlanOnlyRenames()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(20));
        var id = plan.GetProperty("id").GetGuid();

        var unconfirmed = await Client.PatchAsJsonAsync($"{Url}/{id}", new { Amount = 2000m });
        unconfirmed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailOf(unconfirmed)).Should().Contain("пересчитаны");

        // The same values are no change: no confirmation needed.
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { Amount = 1000m, StartDate = Dec(1) })).StatusCode.Should().Be(HttpStatusCode.OK);

        var confirmed = await Client.PatchAsJsonAsync($"{Url}/{id}", new { Amount = 2000m, OperationTypeIds = new[] { s.Food }, ConfirmRecalculation = true });
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        (await confirmed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("amount").GetString().Should().Be("2000");

        var finish = await Client.PostAsync($"{Url}/{id}/finish", null);
        finish.StatusCode.Should().Be(HttpStatusCode.OK);
        var finished = await finish.Content.ReadFromJsonAsync<JsonElement>();
        finished.GetProperty("finishedOn").GetString().Should().Be("2026-12-06");
        finished.GetProperty("status").GetString().Should().Be("Completed");
        finished.GetProperty("endDate").GetString().Should().Be("2026-12-20");

        (await Client.PostAsync($"{Url}/{id}/finish", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { Amount = 5m, ConfirmRecalculation = true })).StatusCode
            .Should().Be(HttpStatusCode.Conflict);
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { Name = "Итог" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var future = (await CreatePlanAsync(s.Rub, start: Dec(10), end: Dec(12))).GetProperty("id").GetGuid();
        (await Client.PostAsync($"{Url}/{future}/finish", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var audit = await GetJsonAsync($"/api/v1/audit-entries?entityType=SpendingPlan&entityId={id}&limit=20");
        var actions = audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList();
        actions.Should().Contain(["Created", "Updated", "Finished"]);
        audit.GetProperty("data").EnumerateArray()
            .SelectMany(e => e.GetProperty("changes").EnumerateArray())
            .Should().Contain(c => c.GetProperty("field").GetString() == "Amount"
                                   && c.GetProperty("oldValue").GetString() == "1000" && c.GetProperty("newValue").GetString() == "2000");
    }

    // ---- Read model ----

    [Fact]
    public async Task Pacing_OracleOfAdr_EndToEnd()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(20));
        var id = plan.GetProperty("id").GetGuid();

        await SpendAsync(s.Main, s.Rub, s.Food, 30m, Dec(1));
        await SpendAsync(s.Main, s.Rub, s.Sweets, 65m, Dec(2));
        await SpendAsync(s.Main, s.Rub, s.Transport, 45m, Dec(3));
        await SpendAsync(s.Main, s.Rub, s.Food, 60m, Dec(4));
        var deleted = await SpendAsync(s.Main, s.Rub, s.Food, 500m, Dec(4));
        (await Client.DeleteAsync($"/api/v1/operations/{deleted}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await SpendAsync(s.Main, s.Rub, s.Food, 20m, Dec(5));
        // Not expenses: an income and a transfer.
        var incomeType = await CreateTypeAsync("Зарплата", behavior: "Income");
        await SpendAsync(s.Main, s.Rub, incomeType, 999m, Dec(3));
        (await Client.PostAsJsonAsync("/api/v1/transfers", new { SourceAccountId = s.Main, TargetWalletId = s.UsdWallet, Amount = 90m, TransferDate = Dec(2) }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var pacing = await GetJsonAsync($"{ReportUrl}/{id}");

        pacing.GetProperty("asOf").GetString().Should().Be("2026-12-06");
        var summary = pacing.GetProperty("summary");
        summary.GetProperty("plan").GetProperty("status").GetString().Should().Be("Active");
        summary.GetProperty("daysTotal").GetInt32().Should().Be(20);
        summary.GetProperty("daysCompleted").GetInt32().Should().Be(5);
        summary.GetProperty("daysLeft").GetInt32().Should().Be(15);
        Dec(summary.GetProperty("dailyLimit")).Should().Be(50m);
        Dec(summary.GetProperty("spent")).Should().Be(220m);
        Dec(summary.GetProperty("plannedToDate")).Should().Be(250m);
        Dec(summary.GetProperty("remaining")).Should().Be(780m);
        Dec(summary.GetProperty("deficit")).Should().Be(0m);
        Dec(summary.GetProperty("deviationToDate")).Should().Be(30m);
        Dec(summary.GetProperty("dynamicLimit")).Should().Be(52m);
        Dec(summary.GetProperty("todayAverageLimit")).Should().Be(52m);
        Dec(summary.GetProperty("todaySpent")).Should().Be(0m);
        summary.GetProperty("coverage").GetString().Should().Be("Complete");
        summary.GetProperty("scope").GetProperty("wallets").EnumerateArray().Should().BeEmpty();

        var days = pacing.GetProperty("days").EnumerateArray().ToList();
        days.Should().HaveCount(20);
        days.Take(5).Select(d => Dec(d.GetProperty("dailyDeviation"))).Should().Equal(20m, -15m, 5m, -10m, 30m);
        days.Take(5).Select(d => Dec(d.GetProperty("cumulativeDeviation"))).Should().Equal(20m, 5m, 10m, 0m, 30m);
        days[5].GetProperty("state").GetString().Should().Be("Current");
        days[5].GetProperty("dynamicLimit").ValueKind.Should().Be(JsonValueKind.Null);
        days[6].GetProperty("state").GetString().Should().Be("Future");
        days[6].GetProperty("actual").ValueKind.Should().Be(JsonValueKind.Null);
        pacing.GetProperty("exclusions").EnumerateArray().Should().BeEmpty();
    }

    [Fact]
    public async Task Pacing_ScopeByTypeBranchAndWallet_MultiCurrencyAndMissingRate()
    {
        var s = await ArrangeAsync();
        var eurWallet = await Client.CreateWalletAsync(50m, AccountingStart, "Евро", currencyId: s.Eur);
        var plan = await CreatePlanAsync(
            s.Rub, start: Dec(1), end: Dec(10), walletIds: [s.UsdWallet, eurWallet.Id], typeIds: [s.Food]);
        var id = plan.GetProperty("id").GetGuid();

        await SpendAsync(s.UsdWallet, s.Usd, s.Sweets, 1m, Dec(2));       // 90 RUB, branch of Food
        await SpendAsync(s.UsdWallet, s.Usd, s.Transport, 1m, Dec(2));    // other type
        await SpendAsync(s.Main, s.Rub, s.Food, 100m, Dec(2));            // other wallet
        var noRate = await SpendAsync(eurWallet.Id, s.Eur, s.Food, 7m, Dec(3));
        await SpendAsync(s.UsdWallet, s.Usd, s.Food, 2m, Dec(6));         // today

        var pacing = await GetJsonAsync($"{ReportUrl}/{id}");

        var summary = pacing.GetProperty("summary");
        Dec(summary.GetProperty("spent")).Should().Be(270m);
        Dec(summary.GetProperty("todaySpent")).Should().Be(180m);
        summary.GetProperty("coverage").GetString().Should().Be("Partial");
        var days = pacing.GetProperty("days").EnumerateArray().ToList();
        days[2].GetProperty("partial").GetBoolean().Should().BeTrue();
        days[1].GetProperty("partial").GetBoolean().Should().BeFalse();
        var exclusion = pacing.GetProperty("exclusions").EnumerateArray().Should().ContainSingle().Subject;
        exclusion.GetProperty("operationId").GetGuid().Should().Be(noRate);
        exclusion.GetProperty("amount").GetString().Should().Be("7");
        exclusion.GetProperty("currencyId").GetGuid().Should().Be(s.Eur);
        exclusion.GetProperty("date").GetString().Should().Be("2026-12-03");

        var types = summary.GetProperty("scope").GetProperty("operationTypes").EnumerateArray().ToList();
        types.Should().ContainSingle();
        types[0].GetProperty("path").GetString().Should().Be("Еда");
        types[0].GetProperty("isArchived").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task List_OrderedActiveFutureCompleted_WithOneLedgerRead()
    {
        var s = await ArrangeAsync();
        var completed = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(3), name: "Прошлый")).GetProperty("id").GetGuid();
        var future = (await CreatePlanAsync(s.Rub, start: Dec(10), end: Dec(15), name: "Будущий")).GetProperty("id").GetGuid();
        var activeLate = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(31), name: "Месяц")).GetProperty("id").GetGuid();
        var activeSoon = (await CreatePlanAsync(s.Usd, start: Dec(5), end: Dec(8), name: "Неделя")).GetProperty("id").GetGuid();
        await SpendAsync(s.Main, s.Rub, s.Food, 90m, Dec(2));

        var list = await GetJsonAsync(ReportUrl);

        list.GetProperty("asOf").GetString().Should().Be("2026-12-06");
        var items = list.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("plan").GetProperty("id").GetGuid()).Should().Equal(activeSoon, activeLate, future, completed);
        items.Select(i => i.GetProperty("plan").GetProperty("status").GetString()).Should().Equal("Active", "Active", "Future", "Completed");
        Dec(items[1].GetProperty("spent")).Should().Be(90m);
        Dec(items[3].GetProperty("spent")).Should().Be(90m);
        Dec(items[0].GetProperty("spent")).Should().Be(0m);
        items[2].GetProperty("daysLeft").GetInt32().Should().Be(6);
        items[3].GetProperty("daysLeft").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task List_PlansYearsApart_ReadPerWindow_FactsOfTheGapNotCounted()
    {
        var s = await ArrangeAsync();
        var old = (await CreatePlanAsync(s.Rub, start: new DateOnly(2025, 2, 1), end: new DateOnly(2025, 2, 10), name: "Давний"))
            .GetProperty("id").GetGuid();
        var current = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(20))).GetProperty("id").GetGuid();
        await SpendAsync(s.Main, s.Rub, s.Food, 10m, new DateOnly(2025, 2, 3));
        await SpendAsync(s.Main, s.Rub, s.Food, 777m, new DateOnly(2025, 7, 1));   // between the windows
        await SpendAsync(s.Main, s.Rub, s.Food, 40m, Dec(2));
        await SpendAsync(s.UsdWallet, s.Usd, s.Food, 1m, new DateOnly(2025, 2, 4));

        var items = (await GetJsonAsync(ReportUrl)).GetProperty("items").EnumerateArray()
            .ToDictionary(i => i.GetProperty("plan").GetProperty("id").GetGuid());

        Dec(items[old].GetProperty("spent")).Should().Be(100m);      // 10 RUB + 1 USD × 90
        Dec(items[current].GetProperty("spent")).Should().Be(40m);
        items[old].GetProperty("plan").GetProperty("status").GetString().Should().Be("Completed");
    }

    [Fact]
    public async Task Pacing_FinishedToday_LastDayCompleted_NoTodayLimit()
    {
        var s = await ArrangeAsync();
        var id = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(20))).GetProperty("id").GetGuid();
        await SpendAsync(s.Main, s.Rub, s.Food, 30m, Dec(1));
        await SpendAsync(s.Main, s.Rub, s.Food, 20m, Dec(6));
        (await Client.PostAsync($"{Url}/{id}/finish", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var pacing = await GetJsonAsync($"{ReportUrl}/{id}");

        var summary = pacing.GetProperty("summary");
        summary.GetProperty("plan").GetProperty("status").GetString().Should().Be("Completed");
        summary.GetProperty("daysCompleted").GetInt32().Should().Be(6);
        Dec(summary.GetProperty("spent")).Should().Be(50m);
        Dec(summary.GetProperty("plannedToDate")).Should().Be(300m);
        Dec(summary.GetProperty("deviationToDate")).Should().Be(250m);
        Dec(summary.GetProperty("dynamicLimit")).Should().Be(950m / 14m);
        summary.GetProperty("todayAverageLimit").ValueKind.Should().Be(JsonValueKind.Null);
        summary.GetProperty("todaySpent").ValueKind.Should().Be(JsonValueKind.Null);
        var days = pacing.GetProperty("days").EnumerateArray().ToList();
        days.Should().HaveCount(6);
        days.Should().OnlyContain(d => d.GetProperty("state").GetString() == "Completed");
    }

    [Fact]
    public async Task AvailableAmount_FreeFundsOfWallets_InPlanCurrency()
    {
        var s = await ArrangeAsync();
        var eurWallet = await Client.CreateWalletAsync(50m, AccountingStart, "Евро", currencyId: s.Eur);
        await SpendAsync(s.Main, s.Rub, s.Food, 1000m, Dec(2));

        var all = await GetJsonAsync($"{ReportUrl}/available-amount?currencyId={s.Rub}");
        Dec(all.GetProperty("amount")).Should().Be(4000m + 9000m);
        all.GetProperty("coverage").GetString().Should().Be("Partial");
        all.GetProperty("excludedAccountIds").EnumerateArray().Select(e => e.GetGuid()).Should().Equal(eurWallet.Id);

        var one = await GetJsonAsync($"{ReportUrl}/available-amount?currencyId={s.Rub}&walletIds={s.Main}");
        Dec(one.GetProperty("amount")).Should().Be(4000m);
        one.GetProperty("coverage").GetString().Should().Be("Complete");

        await GetJsonAsync($"{ReportUrl}/available-amount", HttpStatusCode.BadRequest);
        await GetJsonAsync($"{ReportUrl}/available-amount?currencyId={s.Rub}&walletIds={Guid.NewGuid()}", HttpStatusCode.BadRequest);
    }

    // ---- References (ADR-0019 §9) ----

    [Fact]
    public async Task CurrencyAndFilterType_UsedByPlan_CannotBeDeleted_UntilPlanDeleted()
    {
        var s = await ArrangeAsync();
        var pln = (await Client.CreateCurrencyAsync("PLN", "Злотый")).Id;
        var type = await CreateTypeAsync("Подписки");
        var id = (await CreatePlanAsync(pln, start: Dec(1), end: Dec(3), typeIds: [type])).GetProperty("id").GetGuid();

        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            var probe = scope.ServiceProvider.GetServices<IReferenceItemUsageProbe>().Single(p => p.GetType().Name == "PlanningReferenceItemUsageProbe");
            (await probe.IsUsedAsync(ReferenceItemKind.OperationType, type, CancellationToken.None)).Should().BeTrue();
            (await probe.IsUsedAsync(ReferenceItemKind.Currency, pln, CancellationToken.None)).Should().BeTrue();
            (await probe.IsUsedAsync(ReferenceItemKind.OperationType, s.Transport, CancellationToken.None)).Should().BeFalse();
        }

        (await Client.DeleteAsync($"/api/v1/operation-types/{type}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.DeleteAsync($"/api/v1/currencies/{pln}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await Client.DeleteAsync($"{Url}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.DeleteAsync($"/api/v1/operation-types/{type}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.DeleteAsync($"/api/v1/currencies/{pln}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task TypeMerge_RepointsFiltersToTarget_WithoutDuplicates()
    {
        var s = await ArrangeAsync();
        var source = await CreateTypeAsync("Кафе");
        var both = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(3), typeIds: [source, s.Transport])).GetProperty("id").GetGuid();
        var dup = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(3), typeIds: [s.Transport, source])).GetProperty("id").GetGuid();
        var other = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(3), typeIds: [s.Food])).GetProperty("id").GetGuid();

        var merge = await Client.PostAsJsonAsync($"/api/v1/operation-types/{source}/merge", new { TargetId = s.Transport });
        merge.StatusCode.Should().Be(HttpStatusCode.OK, await merge.Content.ReadAsStringAsync());

        async Task<Guid[]> TypesOf(Guid id) =>
            (await GetJsonAsync($"{Url}/{id}")).GetProperty("operationTypeIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();

        (await TypesOf(both)).Should().Equal(s.Transport);
        (await TypesOf(dup)).Should().Equal(s.Transport);
        (await TypesOf(other)).Should().Equal(s.Food);
    }

    [Fact]
    public async Task DeletedWallet_StaysInScope_ReportedAsDeleted_CannotBeAddedAgain()
    {
        var s = await ArrangeAsync();
        var spare = await Client.CreateWalletAsync(0m, AccountingStart, "Запасной", currencyId: s.Rub);
        var id = (await CreatePlanAsync(s.Rub, start: Dec(1), end: Dec(10), walletIds: [spare.Id, s.Main])).GetProperty("id").GetGuid();

        (await Client.DeleteAsync($"/api/v1/wallets/{spare.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await GetJsonAsync($"{Url}/{id}")).GetProperty("walletIds").EnumerateArray().Select(e => e.GetGuid()).Should().Equal(spare.Id, s.Main);
        var wallets = (await GetJsonAsync($"{ReportUrl}/{id}")).GetProperty("summary").GetProperty("scope").GetProperty("wallets")
            .EnumerateArray().ToList();
        wallets[0].GetProperty("isDeleted").GetBoolean().Should().BeTrue();
        wallets[0].GetProperty("name").ValueKind.Should().Be(JsonValueKind.Null);
        wallets[1].GetProperty("name").GetString().Should().Be("Основной");

        // The deleted wallet may stay while editing, may be removed, but cannot be added back.
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { Amount = 2000m, ConfirmRecalculation = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { WalletIds = new[] { s.Main }, ConfirmRecalculation = true })).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await Client.PatchAsJsonAsync($"{Url}/{id}", new { WalletIds = new[] { s.Main, spare.Id }, ConfirmRecalculation = true })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await CreatePlanAsyncStatus(s.Rub, [spare.Id])).Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<HttpStatusCode> CreatePlanAsyncStatus(Guid currencyId, Guid[] walletIds) =>
        (await PostPlanAsync(new { Name = "П", CurrencyId = currencyId, Amount = 10m, WalletIds = walletIds, OperationTypeIds = Array.Empty<Guid>() }))
        .StatusCode;
}

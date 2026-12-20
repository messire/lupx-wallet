using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using LupexWallet.Planning.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// Issue #143 (ADR-0030): лимит категории в финансовом плане хранит свою сумму в плане — шаблон и исключения по месяцам — и не
/// зависит от месячных бюджетов. Приёмка: (1) без бюджетов шаблон 100 USD на 12 месяцев — 1 200, расход 35 по дочернему типу в
/// феврале — факт 35, остаток 65; (2) февраль 150 — 1 250, шаблон 120 — февраль 150, итог 1 470, сброс февраля — 120, после
/// повторного чтения; (3) старый план с январём 100 сохраняет январь, шаблон 100 заполняет остальные месяцы (миграция
/// <c>PlanCategoryLimitAmounts</c>); (4) бюджет 200 и план 100 на одну категорию — план 100, бюджет 200, в прогнозе один лимит;
/// два независимых плана. План — январь–декабрь 2027, кошелёк 10 000 USD.
/// </summary>
public sealed class FinancialPlanCategoryLimitApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);
    private static readonly DateOnly From = new(2027, 1, 1);
    private static readonly DateOnly To = new(2027, 12, 31);

    private sealed record Setup(Guid Usd, Guid WalletId, Guid ParentType, Guid ChildType, Guid Category);

    private void Today(int month, int day) => Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2027, month, day, 10, 0, 0, TimeSpan.Zero));

    private async Task<Setup> ArrangeAsync()
    {
        Today(1, 15);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10000m, AccountingStart, "Основной", currencyId: usd);
        var parent = await TypeAsync("IT");
        var child = await TypeAsync("Хостинг", parent);
        var category = await ReadAsync(
            await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "IT staff", OperationTypeIds = new[] { parent } }), HttpStatusCode.Created);
        return new Setup(usd, wallet.Id, parent, child, category.GetProperty("id").GetGuid());
    }

    private async Task<Guid> TypeAsync(string name, Guid? parentId = null) =>
        (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/operation-types", new { Name = name, BehaviorKind = "Expense", ParentId = parentId }), HttpStatusCode.Created))
        .GetProperty("id").GetGuid();

    private static decimal? Amount(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Object => decimal.Parse(value.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture),
        _ => decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture),
    };

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static object Limit(Guid category, decimal? amount) => amount is { } value
        ? new { Kind = "BudgetCategory", SourceId = category, Amount = value.ToString(CultureInfo.InvariantCulture) }
        : new { Kind = "BudgetCategory", SourceId = category };

    private async Task<JsonElement> CreatePlanAsync(Guid currency, string scope = "SpendableIncluded") =>
        await ReadAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = $"План {Guid.NewGuid():N}"[..20], From, To, CurrencyId = currency, Scope = scope,
        }), HttpStatusCode.Created);

    private async Task<JsonElement> GetPlanAsync(Guid id) => await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{id}"), HttpStatusCode.OK);

    private async Task<JsonElement> TemplateAsync(Guid id, params object[] entries) =>
        await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/template", new
        {
            Version = (await GetPlanAsync(id)).GetProperty("version").GetInt32(), Entries = entries,
        }), HttpStatusCode.OK);

    private async Task<JsonElement> MonthAsync(Guid id, string month, params object[] entries) =>
        await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/months/{month}", new
        {
            Version = (await GetPlanAsync(id)).GetProperty("version").GetInt32(), Entries = entries,
        }), HttpStatusCode.OK);

    private async Task<JsonElement> MatrixAsync(Guid plan)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{plan}/matrix"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private static JsonElement Item(JsonElement matrix, string month, Guid sourceId) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month)
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId);

    private static decimal? Planned(JsonElement matrix, string month, Guid sourceId) =>
        Amount(Item(matrix, month, sourceId).GetProperty("amounts").GetProperty("planned"));

    private static decimal PlannedTotal(JsonElement matrix) => Amount(matrix.GetProperty("totals").GetProperty("expense").GetProperty("planned"))!.Value;

    private static IEnumerable<string> AllTexts(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => AllTexts(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(AllTexts),
        JsonValueKind.String => [element.GetString()!],
        _ => [],
    };

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> BudgetAsync(string month, Guid currency, Guid category, decimal limit)
    {
        var budget = await ReadAsync(await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = month, CurrencyId = currency }), HttpStatusCode.Created);
        var id = budget.GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{id}/limits/{category}", new { Limit = limit.ToString(CultureInfo.InvariantCulture) }))
            .EnsureSuccessStatusCode();
        return id;
    }

    private async Task<decimal> BudgetLimitAsync(Guid budget, Guid category)
    {
        var execution = await ReadAsync(await Client.GetAsync($"/api/v1/budgets/{budget}/execution"), HttpStatusCode.OK);
        return Amount(execution.GetProperty("categories").EnumerateArray()
            .Single(c => c.GetProperty("expenseCategoryId").GetGuid() == category).GetProperty("limit"))!.Value;
    }

    // ---- 1 ----

    [Fact]
    public async Task Without_any_budget_a_template_of_100_gives_1200_and_a_child_type_expense_of_35_leaves_65()
    {
        var s = await ArrangeAsync();
        var plan = (await CreatePlanAsync(s.Usd)).GetProperty("id").GetGuid();
        var saved = await TemplateAsync(plan, Limit(s.Category, 100m));
        Amount(saved.GetProperty("template")[0].GetProperty("amount")).Should().Be(100m);

        var matrix = await MatrixAsync(plan);
        matrix.GetProperty("months").GetArrayLength().Should().Be(12);
        foreach (var month in matrix.GetProperty("months").EnumerateArray())
        {
            var item = Item(matrix, month.GetProperty("month").GetString()!, s.Category);
            Amount(item.GetProperty("amounts").GetProperty("planned")).Should().Be(100m);
            item.GetProperty("status").GetString().Should().Be("Ok");
            item.GetProperty("hasOverride").GetBoolean().Should().BeFalse();
        }

        PlannedTotal(matrix).Should().Be(1200m);
        var row = matrix.GetProperty("rows").EnumerateArray().Single();
        row.GetProperty("template").GetProperty("state").GetString().Should().Be("Amount");
        Amount(row.GetProperty("template").GetProperty("amount")).Should().Be(100m);
        row.GetProperty("editAction").GetProperty("template").GetProperty("action").GetString().Should().Be("EditLimitAmount");
        row.GetProperty("editAction").GetProperty("month").GetProperty("action").GetString().Should().Be("EditLimitAmount");
        AllTexts(matrix).Should().NotContain(t => t.Contains("нет лимита", StringComparison.OrdinalIgnoreCase));

        // February: an expense of 35 by the child type of the category's branch (#141).
        Today(2, 10);
        await Client.CreateOperationReturningIdAsync(s.WalletId, s.ChildType, 35m, new DateOnly(2027, 2, 5));

        matrix = await MatrixAsync(plan);
        var february = Item(matrix, "2027-02", s.Category).GetProperty("amounts");
        Amount(february.GetProperty("planned")).Should().Be(100m);
        Amount(february.GetProperty("actual")).Should().Be(35m);
        Amount(february.GetProperty("remaining")).Should().Be(65m);
        Amount(february.GetProperty("deviation")).Should().Be(-65m);
        Amount(february.GetProperty("forecast")).Should().Be(100m);
        Amount(Item(matrix, "2027-01", s.Category).GetProperty("amounts").GetProperty("planned")).Should().Be(100m, "the closed month keeps its amount");
        PlannedTotal(matrix).Should().Be(1200m);
        var offPlan = matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2027-02")
            .GetProperty("offPlan").GetProperty("expense").GetProperty("amounts");
        Amount(offPlan.GetProperty("actual")).Should().Be(0m, "the fact is inside the limit, once");

        // The rolling forecast and the main page read the same limit.
        var rolling = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{plan}/rolling-forecast"), HttpStatusCode.OK);
        rolling.GetProperty("months").EnumerateArray().SelectMany(m => m.GetProperty("items").EnumerateArray())
            .Should().OnlyContain(i => i.GetProperty("status").GetString() == "Ok" && Amount(i.GetProperty("amount")) == 100m);
        var daily = await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
        daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("Applied");
        Amount(daily.GetProperty("assignedBudget").GetProperty("amount")).Should().Be(65m);
        daily.GetProperty("assignedBudget").GetProperty("reasons").GetArrayLength().Should().Be(0);
    }

    // ---- 2 ----

    [Fact]
    public async Task Month_override_survives_a_template_change_and_a_reset_returns_the_template_after_a_reload()
    {
        var s = await ArrangeAsync();
        var plan = (await CreatePlanAsync(s.Usd)).GetProperty("id").GetGuid();
        await TemplateAsync(plan, Limit(s.Category, 100m));

        await MonthAsync(plan, "2027-02", Limit(s.Category, 150m));
        var matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-02", s.Category).Should().Be(150m);
        Item(matrix, "2027-02", s.Category).GetProperty("hasOverride").GetBoolean().Should().BeTrue();
        Item(matrix, "2027-03", s.Category).GetProperty("hasOverride").GetBoolean().Should().BeFalse();
        PlannedTotal(matrix).Should().Be(1250m);

        await TemplateAsync(plan, Limit(s.Category, 120m));
        matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-02", s.Category).Should().Be(150m, "the exception of the month is kept");
        Planned(matrix, "2027-01", s.Category).Should().Be(120m);
        PlannedTotal(matrix).Should().Be(1470m);
        Amount(matrix.GetProperty("rows").EnumerateArray().Single().GetProperty("template").GetProperty("amount")).Should().Be(120m);

        // Reload: the plan itself stores the template and the exception.
        var reread = await GetPlanAsync(plan);
        Amount(reread.GetProperty("template")[0].GetProperty("amount")).Should().Be(120m);
        var stored = reread.GetProperty("overrides").EnumerateArray().Single();
        stored.GetProperty("month").GetString().Should().Be("2027-02");
        Amount(stored.GetProperty("entries")[0].GetProperty("amount")).Should().Be(150m);
        PlannedTotal(await MatrixAsync(plan)).Should().Be(1470m);

        // An explicit 0 is a value of the month, not «no value».
        await MonthAsync(plan, "2027-03", Limit(s.Category, 0m));
        matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-03", s.Category).Should().Be(0m);
        Item(matrix, "2027-03", s.Category).GetProperty("hasOverride").GetBoolean().Should().BeTrue();
        await MonthAsync(plan, "2027-03");

        await MonthAsync(plan, "2027-02");
        matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-02", s.Category).Should().Be(120m);
        Item(matrix, "2027-02", s.Category).GetProperty("hasOverride").GetBoolean().Should().BeFalse();
        PlannedTotal(matrix).Should().Be(1440m);
        (await GetPlanAsync(plan)).GetProperty("overrides").GetArrayLength().Should().Be(0);

        // History: every change of the amount is a record with the amount before and after.
        var history = (await GetPlanAsync(plan)).GetProperty("history").EnumerateArray().ToList();
        history.Select(h => h.GetProperty("action").GetString()).Should().Equal(
            "Created", "TemplateChanged", "MonthChanged", "TemplateChanged", "MonthChanged", "MonthChanged", "MonthChanged");
        var second = await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{plan}/revisions/4"), HttpStatusCode.OK);
        var change = second.GetProperty("changes").GetProperty("entries").EnumerateArray().Single();
        change.GetProperty("before").GetProperty("amount").GetString().Should().Be("100");
        change.GetProperty("after").GetProperty("amount").GetString().Should().Be("120");
    }

    [Fact]
    public async Task Invalid_amounts_of_a_category_limit_are_rejected()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.Usd);
        var id = plan.GetProperty("id").GetGuid();

        (await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/template", new
        {
            Version = plan.GetProperty("version").GetInt32(), Entries = new[] { Limit(s.Category, -1m) },
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/template", new
        {
            Version = plan.GetProperty("version").GetInt32(),
            Entries = new object[] { new { Kind = "BudgetCategory", SourceId = s.Category, Amount = "100", CurrencyId = Guid.NewGuid() } },
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- 3 ----

    [Fact]
    public async Task Legacy_plan_keeps_the_captured_monthly_amounts_and_a_template_fills_the_other_months()
    {
        var s = await ArrangeAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var gbp = (await Client.CreateCurrencyAsync("GBP", "Фунт")).Id;
        var plan = (await CreatePlanAsync(s.Usd)).GetProperty("id").GetGuid();
        // A plan as it was before #143: the link without an amount; June excluded.
        await TemplateAsync(plan, Limit(s.Category, null));
        await MonthAsync(plan, "2027-06", new { Kind = "BudgetCategory", SourceId = s.Category, Excluded = true });
        Today(2, 10);

        // What the plan showed: the limits of the monthly budgets captured as intents (January — closed; March in EUR with a rate;
        // April in a currency without a rate; May — two budgets, unknown; June — excluded in the plan; July — nothing).
        await SqlAsync($"""
            DELETE FROM planning.financial_plan_intents WHERE financial_plan_id = '{plan}';
            INSERT INTO planning.financial_plan_intents
                (financial_plan_id, month, kind, source_id, occurrence_key, occurrence_date, amount, currency_id, state, captured_at, captured_as_of)
            VALUES
                ('{plan}', DATE '2027-01-01', 'BudgetCategory', '{s.Category}', '*', NULL, NULL, NULL, 'Captured', now(), DATE '2027-01-15'),
                ('{plan}', DATE '2027-01-01', 'BudgetCategory', '{s.Category}', '2027-01', DATE '2027-01-01', 100, '{s.Usd}', 'Known', now(), DATE '2027-01-15'),
                ('{plan}', DATE '2027-03-01', 'BudgetCategory', '{s.Category}', '2027-03', DATE '2027-03-01', 80, '{eur}', 'Known', now(), DATE '2027-01-15'),
                ('{plan}', DATE '2027-04-01', 'BudgetCategory', '{s.Category}', '2027-04', DATE '2027-04-01', 70, '{gbp}', 'Known', now(), DATE '2027-01-15'),
                ('{plan}', DATE '2027-05-01', 'BudgetCategory', '{s.Category}', '2027-05', DATE '2027-05-01', NULL, NULL, 'Unknown', now(), DATE '2027-01-15'),
                ('{plan}', DATE '2027-06-01', 'BudgetCategory', '{s.Category}', '2027-06', DATE '2027-06-01', 60, '{s.Usd}', 'Known', now(), DATE '2027-01-15');
            DELETE FROM exchange_rates.latest_exchange_rates WHERE from_currency_id IN ('{eur}', '{gbp}') OR to_currency_id IN ('{eur}', '{gbp}');
            INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at)
            VALUES ('{eur}', '{s.Usd}', 1.25, now());
            """);

        async Task MigrateAgainAsync()
        {
            using var scope = Fixture.Factory.Services.CreateScope();
            var migrator = scope.ServiceProvider.GetRequiredService<PlanningDbContext>().Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261216113413_FinancialPlanPendingExplicitFunds");
            await migrator.MigrateAsync();
        }

        await MigrateAgainAsync();

        var stored = (await GetPlanAsync(plan)).GetProperty("overrides").EnumerateArray()
            .ToDictionary(o => o.GetProperty("month").GetString()!, o => o.GetProperty("entries")[0]);
        stored.Keys.Should().BeEquivalentTo("2027-01", "2027-03", "2027-04", "2027-06");
        Amount(stored["2027-01"].GetProperty("amount")).Should().Be(100m);
        Amount(stored["2027-03"].GetProperty("amount")).Should().Be(100m, "80 EUR × 1,25 in the plan currency");
        stored["2027-03"].GetProperty("currencyId").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(stored["2027-04"].GetProperty("amount")).Should().Be(70m, "no rate — the amount is kept in the currency of its budget");
        stored["2027-04"].GetProperty("currencyId").GetGuid().Should().Be(gbp);
        stored["2027-06"].GetProperty("excluded").GetBoolean().Should().BeTrue("an exclusion is not undone");
        (await GetPlanAsync(plan)).GetProperty("template")[0].GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null, "no limit is multiplied into the template");

        var matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-01", s.Category).Should().Be(100m, "the closed month keeps what it had");
        Planned(matrix, "2027-03", s.Category).Should().Be(100m);
        foreach (var month in new[] { "2027-02", "2027-05", "2027-07", "2027-12" })
        {
            var item = Item(matrix, month, s.Category);
            item.GetProperty("amounts").GetProperty("planned").ValueKind.Should().Be(JsonValueKind.Null, "no amount is not a 0");
            item.GetProperty("amounts").GetProperty("unavailable").GetProperty("planned").GetString().Should().Be("NoPlannedAmount");
            item.GetProperty("status").GetString().Should().Be("Ok");
            item.GetProperty("reason").ValueKind.Should().Be(JsonValueKind.Null);
            item.GetProperty("hasOverride").GetBoolean().Should().BeFalse();
        }

        var row = matrix.GetProperty("rows").EnumerateArray().Single();
        row.GetProperty("template").GetProperty("state").GetString().Should().Be("NoAmount");
        row.GetProperty("editAction").GetProperty("template").GetProperty("action").GetString().Should().Be("EditLimitAmount");
        AllTexts(matrix).Should().NotContain(t => t.Contains("нет лимита", StringComparison.OrdinalIgnoreCase));

        // The migration can run again: nothing is doubled, an amount already stored is left alone.
        await MonthAsync(plan, "2027-03", Limit(s.Category, 90m));
        await MigrateAgainAsync();
        var again = (await GetPlanAsync(plan)).GetProperty("overrides").EnumerateArray().ToList();
        again.Should().HaveCount(4);
        again.Should().OnlyContain(o => o.GetProperty("entries").GetArrayLength() == 1);
        Amount(again.Single(o => o.GetProperty("month").GetString() == "2027-03").GetProperty("entries")[0].GetProperty("amount")).Should().Be(90m);

        // The template is set once: the months without their own amount are filled, the carried over ones stay.
        await TemplateAsync(plan, Limit(s.Category, 100m));
        matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-01", s.Category).Should().Be(100m);
        Planned(matrix, "2027-02", s.Category).Should().Be(100m);
        Planned(matrix, "2027-03", s.Category).Should().Be(90m);
        Planned(matrix, "2027-05", s.Category).Should().Be(100m);
        Planned(matrix, "2027-12", s.Category).Should().Be(100m);
        Item(matrix, "2027-06", s.Category).GetProperty("excluded").GetBoolean().Should().BeTrue();
        matrix.GetProperty("rows").EnumerateArray().Single().GetProperty("template").GetProperty("state").GetString().Should().Be("Amount");
    }

    // ---- 4 ----

    [Fact]
    public async Task Budget_of_200_and_a_plan_of_100_for_one_category_stay_apart_and_the_forecast_takes_one_limit()
    {
        var s = await ArrangeAsync();
        var freeBefore = Amount((await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK)).GetProperty("freeEnd"));
        var budget = await BudgetAsync("2027-01", s.Usd, s.Category, 200m);
        var withBudget = Amount((await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK)).GetProperty("freeEnd"));
        withBudget.Should().Be(freeBefore - 200m);

        var plan = (await CreatePlanAsync(s.Usd)).GetProperty("id").GetGuid();
        await TemplateAsync(plan, Limit(s.Category, 100m));

        var matrix = await MatrixAsync(plan);
        Planned(matrix, "2027-01", s.Category).Should().Be(100m);
        Amount(Item(matrix, "2027-01", s.Category).GetProperty("amounts").GetProperty("forecast")).Should().Be(100m);
        var january = matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2027-01");
        Amount(january.GetProperty("expense").GetProperty("forecast")).Should().Be(100m, "not 300: the limit is counted once");
        Amount(january.GetProperty("offPlan").GetProperty("expense").GetProperty("amounts").GetProperty("forecast")).Should().Be(0m);
        (await BudgetLimitAsync(budget, s.Category)).Should().Be(200m);
        var daily = await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
        Amount(daily.GetProperty("freeEnd")).Should().Be(freeBefore - 100m, "the forecast of the main page takes the plan's limit once");

        // Editing the plan never writes the budget; editing the budget never changes the plan.
        await MonthAsync(plan, "2027-01", Limit(s.Category, 150m));
        (await BudgetLimitAsync(budget, s.Category)).Should().Be(200m);
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budget}/limits/{s.Category}", new { Limit = "250" })).EnsureSuccessStatusCode();
        Planned(await MatrixAsync(plan), "2027-01", s.Category).Should().Be(150m);

        // Two independent plans (another scope, the same months) limit the same category with their own amounts.
        var other = (await CreatePlanAsync(s.Usd, "IncludedInTotal")).GetProperty("id").GetGuid();
        await TemplateAsync(other, Limit(s.Category, 300m));
        Planned(await MatrixAsync(other), "2027-01", s.Category).Should().Be(300m);
        Planned(await MatrixAsync(other), "2027-02", s.Category).Should().Be(300m);
        Planned(await MatrixAsync(plan), "2027-01", s.Category).Should().Be(150m);
        Planned(await MatrixAsync(plan), "2027-02", s.Category).Should().Be(100m);
        await TemplateAsync(plan, Limit(s.Category, 110m));
        Planned(await MatrixAsync(other), "2027-02", s.Category).Should().Be(300m);
        Amount((await MatrixAsync(other)).GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2027-01")
            .GetProperty("expense").GetProperty("forecast")).Should().Be(300m);
    }
}

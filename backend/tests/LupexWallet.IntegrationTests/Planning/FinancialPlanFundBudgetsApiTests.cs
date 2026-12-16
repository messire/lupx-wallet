using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// #126/#127 (ADR-0027) through the real API: the plan items «Погашение долгов» (one shared budget over the debt queue) and
/// «Накопление на цель» — validation, the 409 of the same debts in two open plans, the matrix breakdown (allocations, unallocated,
/// actual from the reserve journal), the debt queue of the matrix and of the main page, the rolling forecast and the editor rows;
/// every response against openapi.yaml.
/// </summary>
public sealed class FinancialPlanFundBudgetsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static decimal? Dec(JsonElement value) => value.ValueKind == JsonValueKind.Null
        ? null
        : decimal.Parse(value.ValueKind == JsonValueKind.Object ? value.GetProperty("amount").GetString()! : value.GetString()!, CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> PlanAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await ReadAsync(response, expected);
        FinancialPlanContract.Create().ValidateSavedPlan(body);
        return body;
    }

    private async Task<JsonElement> MatrixAsync(Guid id)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/matrix"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private static Guid Id(JsonElement plan) => plan.GetProperty("id").GetGuid();

    private static int Version(JsonElement plan) => plan.GetProperty("version").GetInt32();

    private static JsonElement Item(JsonElement matrix, string month, string kind) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month)
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == kind);

    private static decimal? Part(JsonElement item, Guid fundId) =>
        Dec(item.GetProperty("fundBudget").GetProperty("allocations").EnumerateArray().Single(a => a.GetProperty("fundId").GetGuid() == fundId).GetProperty("amount"));

    private sealed record World(Guid Usd, Guid WalletId, Guid First, Guid Second, Guid Goal);

    /// <summary>12 Dec 2026; 10 000 USD; debts 300 (priority 10) and 200 (priority 5), a goal 1 000.</summary>
    private async Task<World> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10_000m, new DateOnly(2025, 1, 1), "Основной", currencyId: usd);
        async Task<Guid> FundAsync(string name, string kind, decimal target, int priority) =>
            (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
            {
                Name = name, TargetAmount = target.ToString(CultureInfo.InvariantCulture), CurrencyId = usd, Kind = kind, Priority = priority,
            }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        return new World(usd, wallet.Id, await FundAsync("Ивану", "Debt", 300m, 10), await FundAsync("Петру", "Debt", 200m, 5), await FundAsync("Отпуск", "Goal", 1000m, 0));
    }

    private async Task<JsonElement> CreatePlanAsync(World w, string scope = "SpendableIncluded", string name = "План")
    {
        return await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = name, From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 3, 31), CurrencyId = w.Usd, Scope = scope,
        }), HttpStatusCode.Created);
    }

    private Task<HttpResponseMessage> PutTemplateAsync(JsonElement plan, params object[] entries) =>
        Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new { Version = Version(plan), Entries = entries });

    private static object Debts(decimal amount, Guid currency, Guid? key = null) =>
        new { Kind = "DebtRepayment", SourceId = key, Amount = amount.ToString(CultureInfo.InvariantCulture), CurrencyId = currency };

    private static object Saving(Guid goal, decimal amount, Guid currency) =>
        new { Kind = "GoalSaving", SourceId = goal, Amount = amount.ToString(CultureInfo.InvariantCulture), CurrencyId = currency };

    [Fact]
    public async Task Debt_budget_200_a_month_is_distributed_by_priority_with_the_rest_free_and_the_queue_forecast()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd)));
        var entry = plan.GetProperty("template").EnumerateArray().Single();
        entry.GetProperty("sourceId").GetGuid().Should().NotBeEmpty("the server gives the item its stable key");
        entry.GetProperty("currencyId").GetGuid().Should().Be(w.Usd);

        var matrix = await MatrixAsync(Id(plan));

        var december = Item(matrix, "2026-12", "DebtRepayment");
        december.GetProperty("name").GetString().Should().Be("Погашение долгов");
        december.GetProperty("group").GetString().Should().Be("Goals");
        (Part(december, w.First), Part(december, w.Second)).Should().Be(((decimal?)200m, (decimal?)0m));
        var january = Item(matrix, "2027-01", "DebtRepayment");
        (Part(january, w.First), Part(january, w.Second)).Should().Be(((decimal?)100m, (decimal?)100m));
        var february = Item(matrix, "2027-02", "DebtRepayment");
        (Part(february, w.Second), Dec(february.GetProperty("fundBudget").GetProperty("unallocated"))).Should().Be(((decimal?)100m, (decimal?)100m));
        Dec(Item(matrix, "2027-03", "DebtRepayment").GetProperty("fundBudget").GetProperty("unallocated")).Should().Be(200m, "every debt is covered");

        var queue = matrix.GetProperty("debtQueue").EnumerateArray().ToList();
        queue.Select(d => d.GetProperty("fundId").GetGuid()).Should().Equal(w.First, w.Second);
        queue.Select(d => d.GetProperty("coveredMonth").GetString()).Should().Equal("2027-01", "2027-02");

        // The same distribution in the rolling forecast and, for December, on the main page of the plan's scope.
        var rolling = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{Id(plan)}/rolling-forecast"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanExpansion(rolling);
        var main = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);
        FinancialPlanContract.Create().Validate(main);
        main.GetProperty("debtQueue").GetArrayLength().Should().Be(2);
        main.GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
            .Single(p => p.GetProperty("fundId").GetGuid() == w.First)
            .Should().Match<JsonElement>(p => p.GetProperty("status").GetString() == "Estimated" && p.GetProperty("accountId").ValueKind == JsonValueKind.Null);
        matrix.GetProperty("mainPage").GetProperty("matches").GetBoolean().Should().BeTrue("the matrix and the main page share one projection");

        var row = matrix.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("kind").GetString() == "DebtRepayment");
        row.GetProperty("editAction").GetProperty("template").GetProperty("action").GetString().Should().Be("EditItemAmount");
        Dec(row.GetProperty("template").GetProperty("amount")).Should().Be(200m);
    }

    [Fact]
    public async Task A_contribution_made_this_month_is_the_actual_and_only_the_rest_is_distributed()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd)));
        await Client.ReserveFundAsync(w.First, w.WalletId, 50m);

        var december = Item(await MatrixAsync(Id(plan)), "2026-12", "DebtRepayment").GetProperty("fundBudget");

        (Dec(december.GetProperty("actual")), Dec(december.GetProperty("distributed"))).Should().Be(((decimal?)50m, (decimal?)150m));
    }

    [Fact]
    public async Task A_month_override_of_0_skips_the_month_and_goal_saving_reserves_its_goal()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd), Saving(w.Goal, 100m, w.Usd)));
        var key = plan.GetProperty("template").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "DebtRepayment").GetProperty("sourceId").GetGuid();
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2027-01", new
        {
            Version = Version(plan), Entries = new[] { Debts(0m, w.Usd, key) },
        }));

        var matrix = await MatrixAsync(Id(plan));

        Item(matrix, "2027-01", "DebtRepayment").GetProperty("fundBudget").GetProperty("status").GetString().Should().Be("Skipped");
        var goal = Item(matrix, "2027-02", "GoalSaving");
        goal.GetProperty("group").GetString().Should().Be("Goals");
        Part(goal, w.Goal).Should().Be(100m);
    }

    [Fact]
    public async Task Invalid_items_are_400()
    {
        var w = await ArrangeAsync();
        var plan = await CreatePlanAsync(w);

        (await PutTemplateAsync(plan, new { Kind = "DebtRepayment", Amount = "100" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the currency is required");
        (await PutTemplateAsync(plan, Debts(-1m, w.Usd))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PutTemplateAsync(plan, Saving(w.First, 100m, w.Usd))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a debt is not a goal");
        (await PutTemplateAsync(plan, Saving(w.Goal, 100m, w.Usd), new { Kind = "Fund", SourceId = w.Goal }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a goal is planned once");
        (await PutTemplateAsync(plan, Debts(100m, w.Usd, Guid.NewGuid()), Debts(50m, w.Usd, Guid.NewGuid())))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "one debt repayment item a month");
    }

    [Fact]
    public async Task The_same_debts_in_two_open_plans_of_different_scopes_are_a_409_never_summed()
    {
        var w = await ArrangeAsync();
        await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd), Saving(w.Goal, 50m, w.Usd)));
        var other = await CreatePlanAsync(w, "IncludedInTotal", "Другой");

        var debts = await PutTemplateAsync(other, Debts(100m, w.Usd));
        var goal = await PutTemplateAsync(other, Saving(w.Goal, 10m, w.Usd));

        debts.StatusCode.Should().Be(HttpStatusCode.Conflict, await debts.Content.ReadAsStringAsync());
        goal.StatusCode.Should().Be(HttpStatusCode.Conflict);
        // Its own problem type: the client never reads it as «the plan changed» (a version conflict).
        (await debts.Content.ReadAsStringAsync()).Should().Contain("financial-plan-fund-budget-conflict");
        (await PutTemplateAsync(other, Debts(0m, w.Usd))).StatusCode.Should().Be(HttpStatusCode.OK, "a skipped month plans nothing");
    }
}

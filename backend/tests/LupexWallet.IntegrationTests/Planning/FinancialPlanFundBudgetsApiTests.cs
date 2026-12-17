using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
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

    /// <summary>
    /// #126 DoD: the fact history survives an edit of the budget and the archive of the plan — the actual of December (a reserve made
    /// this month) stays, only the distribution of the rest follows the new amount; the archived plan keeps its items.
    /// </summary>
    [Fact]
    public async Task Editing_the_budget_and_archiving_the_plan_keep_the_actual_history()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd)));
        var key = plan.GetProperty("template").EnumerateArray().Single().GetProperty("sourceId").GetGuid();
        await Client.ReserveFundAsync(w.First, w.WalletId, 50m);

        plan = await PlanAsync(await PutTemplateAsync(plan, Debts(300m, w.Usd, key)));
        plan.GetProperty("template").EnumerateArray().Single().GetProperty("sourceId").GetGuid().Should().Be(key, "an edit keeps the stable key");
        var edited = Item(await MatrixAsync(Id(plan)), "2026-12", "DebtRepayment").GetProperty("fundBudget");
        (Dec(edited.GetProperty("planned")), Dec(edited.GetProperty("actual")), Dec(edited.GetProperty("distributed")))
            .Should().Be(((decimal?)300m, (decimal?)50m, (decimal?)250m), "the edit changes the plan, the fact stays");

        plan = await PlanAsync(await Client.PostAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/archive", new { Version = Version(plan) }));
        plan.GetProperty("status").GetString().Should().Be("Archived");
        var archived = await PlanAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}"));
        archived.GetProperty("template").EnumerateArray().Single().GetProperty("kind").GetString().Should().Be("DebtRepayment");
        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f AND amount = 50", ("f", w.First)))
            .Should().Be(1, "the reserve journal (the fact) is untouched by the plan");
        (await Client.GetFundAsync(w.First)).Reserved.Value().Should().Be(50m);
    }

    /// <summary>
    /// #126: in a month of the budget item the debt's own fixed schedule is not added; an open occurrence of an earlier month — here
    /// partially executed (20 of 50) — keeps its open rest and its execution; outside the item months the own schedule works.
    /// </summary>
    [Fact]
    public async Task Own_fixed_schedule_is_not_added_in_the_item_month_an_earlier_partly_executed_occurrence_keeps_its_rest()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10_000m, new DateOnly(2025, 1, 1), "Основной", currencyId: usd);
        var debt = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Ивану", TargetAmount = "1000", CurrencyId = usd, Kind = "Debt", Priority = 1, Strategy = "Fixed",
            Contribution = new { WalletId = wallet.Id, CurrencyId = usd, Day = 12, Amount = "50" },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var due = (await ReadAsync(await Client.GetAsync("/api/v1/reporting/fund-contributions"), HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("fundId").GetGuid() == debt && i.GetProperty("date").GetString() == "2026-11-12");
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{debt}/contributions/execute", new
        {
            ScheduleId = due.GetProperty("scheduleId").GetGuid(),
            Revision = due.GetProperty("revision").GetInt32(),
            OriginalDate = "2026-11-12",
            ExecutedAmount = "20",
        }), HttpStatusCode.OK);

        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "План", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 1, 31), CurrencyId = usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        plan = await PlanAsync(await PutTemplateAsync(plan, Debts(200m, usd)));

        var main = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);
        var reserves = main.GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
            .Where(p => p.GetProperty("fundId").GetGuid() == debt).ToList();
        reserves.Where(p => p.GetProperty("strategy").GetString() == "Fixed").Select(p => p.GetProperty("originalDate").GetString())
            .Should().NotContain("2026-12-12", "the item is authoritative in December: the own schedule of the debt is not added");
        var november = reserves.Where(p => p.GetProperty("strategy").GetString() == "Fixed" && p.GetProperty("originalDate").GetString() == "2026-11-12").ToList();
        november.Should().ContainSingle("the open rest of the earlier occurrence stays");
        november.Single().GetProperty("occurrenceStatus").GetString().Should().Be("PartiallyExecuted");
        Dec(november.Single().GetProperty("amount").GetProperty("amount")).Should().Be(30m, "50 planned − 20 executed");
        var budgetPart = reserves.Where(p => p.GetProperty("strategy").GetString() != "Fixed").Sum(p => Dec(p.GetProperty("amount").GetProperty("amount")) ?? 0m);
        budgetPart.Should().Be(200m, "the budget goes to the debt once, not plus the own 50");
        (await Client.GetFundAsync(debt)).Reserved.Value().Should().Be(20m, "the partial execution is kept");

        // Without the item the own schedule of the debt works as before.
        plan = await PlanAsync(await PutTemplateAsync(plan));
        var withoutItem = (await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK))
            .GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
            .Where(p => p.GetProperty("fundId").GetGuid() == debt && p.GetProperty("strategy").GetString() == "Fixed")
            .Select(p => p.GetProperty("originalDate").GetString()).ToList();
        withoutItem.Should().Contain("2026-12-12", "outside the item months the own schedule works as before");
    }

    /// <summary>#127 acceptance 2: a stale version of the plan is the ordinary version conflict and changes nothing.</summary>
    [Fact]
    public async Task A_stale_version_is_the_version_conflict_and_changes_nothing()
    {
        var w = await ArrangeAsync();
        var created = await CreatePlanAsync(w);
        var plan = await PlanAsync(await PutTemplateAsync(created, Debts(200m, w.Usd), Saving(w.Goal, 100m, w.Usd)));

        var stale = await PutTemplateAsync(created, Debts(500m, w.Usd));

        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await stale.Content.ReadAsStringAsync()).Should().NotContain("financial-plan-fund-budget-conflict");
        var current = await PlanAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}"));
        (Version(current), current.GetProperty("template").GetArrayLength()).Should().Be((Version(plan), 2));
        Dec(current.GetProperty("template").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "DebtRepayment").GetProperty("amount"))
            .Should().Be(200m);
    }
    /// <summary>
    /// Critic C1: a manual release (a withdrawal) is not a contribution — it never enlarges the budget of the month. A November reserve of
    /// 50 released on 12 December: the actual of December stays 0 and the distribution is the planned 100, never 150.
    /// </summary>
    [Fact]
    public async Task A_manual_release_in_the_month_never_distributes_more_than_the_budget()
    {
        var w = await ArrangeAsync();
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));
        await Client.ReserveFundAsync(w.First, w.WalletId, 50m);
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(100m, w.Usd)));
        var account = await Client.SingleAccountIdAsync(w.WalletId);
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{w.First}/release", new { AccountId = account, Amount = "50" }), HttpStatusCode.OK);

        var december = Item(await MatrixAsync(Id(plan)), "2026-12", "DebtRepayment").GetProperty("fundBudget");

        Dec(december.GetProperty("actual")).Should().Be(0m, "a withdrawal is not a contribution of the month");
        Dec(december.GetProperty("distributed")).Should().Be(100m, "the budget of the item is the ceiling");
        december.GetProperty("allocations").EnumerateArray().Sum(a => Dec(a.GetProperty("amount")) ?? 0m).Should().Be(100m);
    }

    /// <summary>
    /// Critic C2: the facts of a closed month are attributed by the fund type at the time of the fact. November: the debt «Ивану» gets a
    /// contribution of 100 and a return of 40 under the item «Погашение долгов» 100; in December it becomes a Goal — November keeps
    /// actual 100 and repaid 40 (no rewriting of a closed month), and the goal's later contributions are not debt facts.
    /// </summary>
    [Fact]
    public async Task A_type_change_never_rewrites_the_actual_and_the_returns_of_a_closed_month()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10_000m, new DateOnly(2025, 1, 1), "Основной", currencyId: usd);
        var debt = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Ивану", TargetAmount = "1000", CurrencyId = usd, Kind = "Debt",
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "План", From = new DateOnly(2026, 11, 1), To = new DateOnly(2027, 1, 31), CurrencyId = usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        plan = await PlanAsync(await PutTemplateAsync(plan, Debts(100m, usd)));
        await Client.ReserveFundAsync(debt, wallet.Id, 100m);
        var type = await Client.CreateOperationTypeIdAsync("Expense", "Возврат долга");
        (await Client.SpendAsync(debt, wallet.Id, type, 40m, new DateOnly(2026, 11, 12))).EnsureSuccessStatusCode();

        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        var before = Item(await MatrixAsync(Id(plan)), "2026-11", "DebtRepayment").GetProperty("fundBudget");
        (Dec(before.GetProperty("actual")), Dec(before.GetProperty("repaid"))).Should().Be(((decimal?)100m, (decimal?)40m));

        (await Client.PatchAsJsonAsync($"/api/v1/funds/{debt}", new { Name = "Ивану", TargetAmount = "1000", CurrencyId = usd, Kind = "Goal" }))
            .EnsureSuccessStatusCode();
        await Client.ReserveFundAsync(debt, wallet.Id, 10m);

        var matrix = await MatrixAsync(Id(plan));
        var november = Item(matrix, "2026-11", "DebtRepayment").GetProperty("fundBudget");
        (Dec(november.GetProperty("actual")), Dec(november.GetProperty("repaid")))
            .Should().Be(((decimal?)100m, (decimal?)40m), "a closed month is never rewritten by a later type change");
        Dec(Item(matrix, "2026-12", "DebtRepayment").GetProperty("fundBudget").GetProperty("actual"))
            .Should().Be(0m, "a contribution to the goal (after the change) is not a debt fact");
        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f AND fund_kind = 'Debt' AND reason = 'Reserve:Manual'", ("f", debt)))
            .Should().Be(1, "the line keeps the type of its time");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_spendings WHERE fund_id = @f AND fund_kind = 'Debt'", ("f", debt)))
            .Should().Be(1, "the return keeps the type of its time");
    }

    /// <summary>
    /// Critic R2-M1: no double attribution after a type change within the month — «Ивану» is a Debt when 60 is contributed on
    /// 12 December, then becomes a Goal and gets its own «Накопление на цель» 100 next to «Погашение долгов» 100: the 60 is the
    /// actual of the debt repayment only (the type at the time of the line), the goal saving's actual is 0 and it distributes 100.
    /// </summary>
    [Fact]
    public async Task A_contribution_made_while_a_debt_is_never_the_goal_saving_actual_after_the_type_change()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(100m, w.Usd)));
        await Client.ReserveFundAsync(w.First, w.WalletId, 60m);
        (await Client.PatchAsJsonAsync($"/api/v1/funds/{w.First}", new { Name = "Ивану", TargetAmount = "300", CurrencyId = w.Usd, Kind = "Goal" }))
            .EnsureSuccessStatusCode();
        plan = await PlanAsync(await PutTemplateAsync(plan, Debts(100m, w.Usd), Saving(w.First, 100m, w.Usd)));

        var matrix = await MatrixAsync(Id(plan));

        var debts = Item(matrix, "2026-12", "DebtRepayment").GetProperty("fundBudget");
        var saving = Item(matrix, "2026-12", "GoalSaving").GetProperty("fundBudget");
        Dec(debts.GetProperty("actual")).Should().Be(60m, "the line was recorded while the fund was a Debt");
        Dec(saving.GetProperty("actual")).Should().Be(0m, "the same 60 is never attributed to the goal saving as well");
        Dec(saving.GetProperty("distributed")).Should().Be(100m);
    }

    /// <summary>
    /// Critic M4: the cross-plan check is symmetric — a goal saved as «Накопление на цель» in one plan and linked as a legacy «Fund» in a plan
    /// of the other scope is a 409 in either order; a saving of 0 (a skipped month) is no conflict, as for debts.
    /// </summary>
    [Fact]
    public async Task A_legacy_fund_link_and_a_goal_saving_of_the_same_goal_in_two_plans_are_a_409_in_either_order()
    {
        var w = await ArrangeAsync();
        var first = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Saving(w.Goal, 50m, w.Usd)));
        var other = await CreatePlanAsync(w, "IncludedInTotal", "Другой");

        var link = await PutTemplateAsync(other, new { Kind = "Fund", SourceId = w.Goal });
        link.StatusCode.Should().Be(HttpStatusCode.Conflict, "the goal is already saved in the first plan");
        (await link.Content.ReadAsStringAsync()).Should().Contain("financial-plan-fund-budget-conflict");

        // Reverse order: the legacy link first, then the saving in the other plan.
        first = await PlanAsync(await PutTemplateAsync(first));
        other = await PlanAsync(await PutTemplateAsync(other, new { Kind = "Fund", SourceId = w.Goal }));
        (await PutTemplateAsync(first, Saving(w.Goal, 50m, w.Usd))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await PutTemplateAsync(first, Saving(w.Goal, 0m, w.Usd))).StatusCode.Should().Be(HttpStatusCode.OK, "0 skips the month — no conflict");
    }
    /// <summary>
    /// Critic M7: in a month of the item the debt's own schedule is superseded everywhere — the contributions list names the month as
    /// governed by the plan item (the client offers no «Исполнить» there), the other months stay the fund's own.
    /// </summary>
    [Fact]
    public async Task The_contributions_list_marks_the_months_where_the_plan_item_supersedes_the_own_schedule()
    {
        var w = await ArrangeAsync();
        var debt = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Сидору", TargetAmount = "1000", CurrencyId = w.Usd, Kind = "Debt", Priority = 1, Strategy = "Fixed",
            Contribution = new { WalletId = w.WalletId, CurrencyId = w.Usd, Day = 20, Amount = "50" },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Декабрь", From = new DateOnly(2026, 12, 1), To = new DateOnly(2026, 12, 31), CurrencyId = w.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        await PlanAsync(await PutTemplateAsync(plan, Debts(200m, w.Usd)));

        var list = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/fund-contributions?fundId={debt}"), HttpStatusCode.OK);

        var months = list.GetProperty("planBudgetMonths").EnumerateArray().ToList();
        months.Should().ContainSingle();
        (months[0].GetProperty("fundId").GetGuid(), months[0].GetProperty("month").GetString(), months[0].GetProperty("planId").GetGuid(),
                months[0].GetProperty("kind").GetString())
            .Should().Be((debt, "2026-12", Id(plan), "DebtRepayment"));
        list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("originalDate").GetString()![..7])
            .Should().Contain("2027-01", "January has no item — the own schedule is offered as before");
    }

    /// <summary>Critic N9: a legacy «Fund» link of a queued debt in a month of «Погашение долгов» says that the item replaces its schedule.</summary>
    [Fact]
    public async Task A_legacy_fund_link_of_a_queued_debt_in_an_item_month_says_the_item_replaces_its_schedule()
    {
        var w = await ArrangeAsync();
        var plan = await PlanAsync(await PutTemplateAsync(await CreatePlanAsync(w), Debts(200m, w.Usd), new { Kind = "Fund", SourceId = w.First }));

        var fund = (await MatrixAsync(Id(plan))).GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2026-12")
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "Fund");

        fund.GetProperty("reason").GetString().Should().Contain("Погашение долгов");
    }
}

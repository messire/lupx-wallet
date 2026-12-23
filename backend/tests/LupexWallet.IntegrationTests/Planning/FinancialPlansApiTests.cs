using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Npgsql;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// R4 (issue #80, ADR-0020 §5) and #114 (ADR-0024): the saved financial plan through the real API — CRUD and contract against
/// openapi.yaml, periods (366 days, leap year, invalid), optimistic concurrency, an open plan applied at once (no activation or
/// approval, 410 on the removed paths), the automatic history, template + override with one stored record per regular source,
/// overlap of assignments, closed months, the rolling forecast, unavailable sources, FX, audit of every command and B of the
/// daily limit (80 → 30, no double deduction of a budget link, no effect of an archived plan or of a plan of another scope).
/// One open plan per month and scope — FinancialPlanPeriodsApiTests.
/// </summary>
public sealed class FinancialPlansApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private static decimal Amount(JsonElement money) =>
        decimal.Parse(money.ValueKind == JsonValueKind.Object ? money.GetProperty("amount").GetString()! : money.GetString()!, CultureInfo.InvariantCulture);

    private void Today(int year, int month, int day) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> PlanResponseAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await ReadAsync(response, expected);
        FinancialPlanContract.Create().ValidateSavedPlan(body);
        return body;
    }

    private Task<HttpResponseMessage> CreateRawAsync(string name, DateOnly from, DateOnly to, Guid currencyId, string? scope = null) =>
        Client.PostAsJsonAsync("/api/v1/financial-plans", new { Name = name, From = from, To = to, CurrencyId = currencyId, Scope = scope });

    private async Task<JsonElement> CreateAsync(string name, DateOnly from, DateOnly to, Guid currencyId, string? scope = null) =>
        await PlanResponseAsync(await CreateRawAsync(name, from, to, currencyId, scope), HttpStatusCode.Created);

    private static Guid Id(JsonElement plan) => plan.GetProperty("id").GetGuid();

    private static int Version(JsonElement plan) => plan.GetProperty("version").GetInt32();

    private Task<HttpResponseMessage> TemplateRawAsync(JsonElement plan, params object[] entries) =>
        Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new { Version = Version(plan), Entries = entries });

    private async Task<JsonElement> TemplateAsync(JsonElement plan, params object[] entries) =>
        await PlanResponseAsync(await TemplateRawAsync(plan, entries));

    private Task<HttpResponseMessage> CommandRawAsync(JsonElement plan, string command) =>
        Client.PostAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/{command}", new { Version = Version(plan) });

    private async Task<JsonElement> ArchiveAsync(JsonElement plan) => await PlanResponseAsync(await CommandRawAsync(plan, "archive"));

    private async Task<JsonElement> GetPlanAsync(Guid id) => await PlanResponseAsync(await Client.GetAsync($"/api/v1/financial-plans/{id}"));

    private async Task<JsonElement> RevisionAsync(Guid id, int number)
    {
        var revision = await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{id}/revisions/{number}"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanRevision(revision);
        return revision;
    }

    private async Task<JsonElement> RollingAsync(Guid id)
    {
        var expansion = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/rolling-forecast"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanExpansion(expansion);
        return expansion;
    }

    private async Task<JsonElement> DailyAsync()
    {
        var body = await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateDailyFinance(body);
        return body;
    }

    private async Task SeedLatestRateAsync(Guid from, Guid to, decimal rate)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at) VALUES (@f, @t, @r, @latest)
            ON CONFLICT (from_currency_id, to_currency_id) DO UPDATE SET rate = EXCLUDED.rate, fetched_at = EXCLUDED.fetched_at;
            """,
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("r", rate);
        command.Parameters.AddWithValue("latest", new DateTimeOffset(2026, 12, 12, 6, 0, 0, TimeSpan.Zero));
        await command.ExecuteNonQueryAsync();
    }

    private static object Everyday(decimal amount, string name, params Guid[] types) =>
        new { Kind = "Everyday", Name = name, Amount = amount.ToString(CultureInfo.InvariantCulture), OperationTypeIds = types };

    private static object Link(string kind, Guid sourceId) => new { Kind = kind, SourceId = sourceId };

    private async Task<Guid> CreatePlannedAsync(Guid operationTypeId, Guid currencyId, DateOnly start, decimal amount, object? recurrence = null)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = operationTypeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            StartDate = start,
            Recurrence = recurrence,
        });
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static JsonElement Month(JsonElement expansionOrPlan, string month) =>
        expansionOrPlan.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month);

    private static JsonElement Item(JsonElement month, Guid sourceId) =>
        month.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId);

    // ---- CRUD, contract, audit ----

    [Fact]
    public async Task Crud_with_versions_template_override_archive_delete_history_and_audit_of_every_command()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");

        var plan = await CreateAsync("План 2027", new DateOnly(2026, 12, 1), new DateOnly(2027, 11, 30), usd);
        plan.GetProperty("status").GetString().Should().Be("Open", "#114: план действует сразу, без черновика");
        plan.GetProperty("scope").GetString().Should().Be("SpendableIncluded");
        Version(plan).Should().Be(1);
        plan.GetProperty("latestRevision").GetInt32().Should().Be(1);
        plan.GetProperty("isEmpty").GetBoolean().Should().BeTrue();
        plan.GetProperty("parametersEditable").GetBoolean().Should().BeTrue();
        plan.GetProperty("history").EnumerateArray().Select(h => (h.GetProperty("number").GetInt32(), h.GetProperty("action").GetString()))
            .Should().Equal((1, "Created"));
        plan.GetProperty("editFrom").GetString().Should().Be("2026-12");
        plan.GetProperty("months").GetArrayLength().Should().Be(12);
        var id = Id(plan);

        plan = await PlanResponseAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{id}", new { Version = 1, Name = "Семейный план" }));
        (plan.GetProperty("name").GetString(), Version(plan)).Should().Be(("Семейный план", 2));
        var stale = await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{id}", new { Version = 1, Name = "Устаревшая правка" });
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict, "версия 1 уже устарела — оптимистичная конкурентность");
        (await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{id}", new { Name = "Без версии" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // The same name again: a no-op — no version, no history record, no audit entry.
        plan = await PlanResponseAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{id}", new { Version = 2, Name = "Семейный план" }));
        (Version(plan), plan.GetProperty("latestRevision").GetInt32(), plan.GetProperty("name").GetString())
            .Should().Be((2, 2, "Семейный план"));

        plan = await TemplateAsync(plan, Everyday(600m, "Еда", food));
        var key = plan.GetProperty("template")[0].GetProperty("sourceId").GetGuid();
        plan.GetProperty("isEmpty").GetBoolean().Should().BeFalse();
        plan.GetProperty("parametersEditable").GetBoolean().Should().BeFalse("план заполнен");
        var january = await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/months/2027-01", new
        {
            Version = Version(plan),
            Entries = new[] { new { Kind = "Everyday", SourceId = key, Name = "Еда", Amount = "800", OperationTypeIds = new[] { food } } },
        });
        plan = await PlanResponseAsync(january);
        // The override wins over the template only in its month; the template stays one record.
        plan.GetProperty("template").GetArrayLength().Should().Be(1);
        plan.GetProperty("overrides").GetArrayLength().Should().Be(1);
        Amount(Month(plan, "2027-01").GetProperty("entries")[0].GetProperty("amount")).Should().Be(800m);
        Month(plan, "2027-01").GetProperty("hasOverride").GetBoolean().Should().BeTrue();
        Amount(Month(plan, "2026-12").GetProperty("entries")[0].GetProperty("amount")).Should().Be(600m);
        Amount(Month(plan, "2027-02").GetProperty("entries")[0].GetProperty("amount")).Should().Be(600m);
        (await Client.PutAsJsonAsync($"/api/v1/financial-plans/{id}/months/2028-01", new { Version = Version(plan), Entries = Array.Empty<object>() }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "месяц вне периода плана");

        // The removed workflow: 410 on the old paths, nothing changes.
        foreach (var removed in new[] { "activate", "approve" })
        {
            var gone = await CommandRawAsync(plan, removed);
            gone.StatusCode.Should().Be(HttpStatusCode.Gone);
            (await gone.Content.ReadAsStringAsync()).Should().Contain("financial-plan-workflow-removed");
        }

        (Version(await GetPlanAsync(id)), (await GetPlanAsync(id)).GetProperty("latestRevision").GetInt32()).Should().Be((Version(plan), 4));
        (await Client.DeleteAsync($"/api/v1/financial-plans/{id}?version={Version(plan)}")).StatusCode
            .Should().Be(HttpStatusCode.Conflict, "открытый план не удаляется — сначала архив");

        plan = await ArchiveAsync(plan);
        plan.GetProperty("status").GetString().Should().Be("Archived");
        plan.GetProperty("archivedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        (await CommandRawAsync(plan, "archive")).StatusCode.Should().Be(HttpStatusCode.Conflict, "повторный архив — 409");
        plan.GetProperty("history").EnumerateArray().Select(h => (h.GetProperty("number").GetInt32(), h.GetProperty("action").GetString()))
            .Should().Equal((1, "Created"), (2, "ParametersChanged"), (3, "TemplateChanged"), (4, "MonthChanged"), (5, "Archived"));

        // The previous values are in the history: the rename 2, the override 4.
        var renamed = await RevisionAsync(id, 2);
        renamed.GetProperty("kind").GetString().Should().Be("Change");
        renamed.GetProperty("planVersion").GetInt32().Should().Be(2);
        renamed.GetProperty("changes").GetProperty("name").GetProperty("from").GetString().Should().Be("План 2027");
        renamed.GetProperty("changes").GetProperty("name").GetProperty("to").GetString().Should().Be("Семейный план");
        renamed.GetProperty("expansion").ValueKind.Should().Be(JsonValueKind.Null, "факт и прогноз в историю не пишутся");
        var monthChange = (await RevisionAsync(id, 4)).GetProperty("changes");
        monthChange.GetProperty("month").GetString().Should().Be("2027-01");
        var changed = monthChange.GetProperty("entries").EnumerateArray().Single();
        changed.GetProperty("before").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(changed.GetProperty("after").GetProperty("amount")).Should().Be(800m);

        var list = await ReadAsync(await Client.GetAsync("/api/v1/financial-plans"), HttpStatusCode.OK);
        list.EnumerateArray().Should().ContainSingle(p => p.GetProperty("id").GetGuid() == id);
        foreach (var item in list.EnumerateArray())
        {
            FinancialPlanContract.Create().ValidateSavedPlan(item);
        }

        (await Client.DeleteAsync($"/api/v1/financial-plans/{id}?version={Version(plan)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.GetAsync($"/api/v1/financial-plans/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync($"/api/v1/financial-plans/{id}/revisions/5")).StatusCode.Should().Be(HttpStatusCode.OK, "история удалённого плана сохраняется");

        var audit = await ReadAsync(await Client.GetAsync($"/api/v1/audit-entries?entityType=FinancialPlan&entityId={id}&limit=50"), HttpStatusCode.OK);
        audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString()).Should().BeEquivalentTo(
            ["Created", "Updated", "TemplateChanged", "MonthChanged", "Archived", "Deleted"]);
    }

    [Fact]
    public async Task Periods_366_days_and_leap_year_are_accepted_and_invalid_periods_scope_and_currency_are_rejected()
    {
        // The end of a plan is at most today + 731 days: from 2027-03-01 a plan may end on 2029-01-31.
        Today(2027, 3, 1);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;

        var leap = await CreateAsync("Високосный", new DateOnly(2028, 1, 1), new DateOnly(2028, 12, 31), usd);
        leap.GetProperty("months").GetArrayLength().Should().Be(12);
        // #114: one open plan per month and scope — the others are archived in between.
        await ArchiveAsync(leap);
        var shifted = await CreateAsync("Февраль–январь", new DateOnly(2028, 2, 1), new DateOnly(2029, 1, 31), usd);
        (shifted.GetProperty("to").GetString(), shifted.GetProperty("months").GetArrayLength()).Should().Be(("2029-01-31", 12));
        await ArchiveAsync(shifted);
        var february = await CreateAsync("Февраль", new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29), usd);
        february.GetProperty("months").GetArrayLength().Should().Be(1);

        (await CreateRawAsync("13 месяцев", new DateOnly(2027, 1, 1), new DateOnly(2028, 1, 31), usd)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("Не с 1-го", new DateOnly(2027, 1, 15), new DateOnly(2027, 3, 31), usd)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("Не до конца месяца", new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 30), usd)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("Наоборот", new DateOnly(2027, 3, 1), new DateOnly(2027, 1, 31), usd)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("Область", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd, "Everything")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateRawAsync("Валюта", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.BadRequest, "неизвестная валюта — как у плановых операций");

        var total = await CreateAsync("Весь баланс", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd, "IncludedInTotal");
        total.GetProperty("scope").GetString().Should().Be("IncludedInTotal");
    }

    // ---- Template, overrides, links ----

    [Fact]
    public async Task Regular_source_is_one_record_overlaps_are_blocked_and_a_closed_month_is_not_rewritten()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(5000m, AccountingStart, "Основной", currencyId: usd);
        var salary = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var cafe = await Client.CreateOperationTypeIdAsync("Expense", "Кафе");
        var monthly = await CreatePlannedAsync(salary, usd, new DateOnly(2026, 12, 20), 2000m, new { Frequency = "monthly", Interval = 1 });

        var plan = await CreateAsync("Год", new DateOnly(2026, 12, 1), new DateOnly(2027, 11, 30), usd);
        plan = await TemplateAsync(plan, Link("PlannedTransaction", monthly), Everyday(300m, "Еда", food));
        plan.GetProperty("template").GetArrayLength().Should().Be(2, "регулярный источник — одна запись шаблона, не 12");
        plan.GetProperty("months").EnumerateArray().Should().OnlyContain(m => m.GetProperty("entries").GetArrayLength() == 2);

        (await TemplateRawAsync(plan, Everyday(300m, "Еда", food), Everyday(100m, "Ещё еда", food)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "два повседневных назначения с общим типом расхода");
        var category = await ReadAsync(
            await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Еда и кафе", OperationTypeIds = new[] { food, cafe } }),
            HttpStatusCode.Created);
        (await TemplateRawAsync(plan, Everyday(300m, "Еда", food), Link("BudgetCategory", category.GetProperty("id").GetGuid())))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "назначение пересекается со ссылкой на лимит категории");
        (await TemplateRawAsync(plan, Link("PlannedTransaction", Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await TemplateRawAsync(plan, Everyday(-5m, "Минус", food))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // A month later December is closed: it keeps its records and cannot be overridden.
        Today(2027, 1, 5);
        plan = await GetPlanAsync(Id(plan));
        plan.GetProperty("editFrom").GetString().Should().Be("2027-01");
        Month(plan, "2026-12").GetProperty("closed").GetBoolean().Should().BeTrue();
        (await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2026-12", new { Version = Version(plan), Entries = Array.Empty<object>() }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        plan = await TemplateAsync(plan, Link("PlannedTransaction", monthly));
        Month(plan, "2026-12").GetProperty("entries").GetArrayLength().Should().Be(2, "закрытый месяц не переписывается правкой шаблона");
        Month(plan, "2027-01").GetProperty("entries").GetArrayLength().Should().Be(1);
    }

    // ---- Rolling forecast, revisions, unavailable sources ----

    [Fact]
    public async Task Changing_a_source_changes_the_rolling_forecast_but_not_the_plan_history()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(5000m, AccountingStart, "Основной", currencyId: usd);
        var salary = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var rent = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var income = await CreatePlannedAsync(salary, usd, new DateOnly(2026, 12, 20), 2000m, new { Frequency = "monthly", Interval = 1 });
        var payment = await CreatePlannedAsync(rent, usd, new DateOnly(2026, 12, 25), 700m, new { Frequency = "monthly", Interval = 1 });

        var plan = await CreateAsync("Квартал", new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), usd);
        plan = await TemplateAsync(plan, Link("PlannedTransaction", income), Link("PlannedTransaction", payment), Everyday(500m, "Еда", food));
        var id = Id(plan);

        var rolling = await RollingAsync(id);
        rolling.GetProperty("months").GetArrayLength().Should().Be(3);
        var january = Month(rolling, "2027-01");
        Amount(Item(january, income).GetProperty("amount")).Should().Be(2000m);
        Item(january, income).GetProperty("direction").GetString().Should().Be("Income");
        Amount(Item(january, payment).GetProperty("amount")).Should().Be(700m);
        (Amount(january.GetProperty("income")), Amount(january.GetProperty("assigned")), Amount(january.GetProperty("unallocated")))
            .Should().Be((2000m, 1200m, 800m));

        plan = await GetPlanAsync(id);
        plan.GetProperty("latestRevision").GetInt32().Should().Be(2, "Created и TemplateChanged");
        var templateRecord = await RevisionAsync(id, 2);
        templateRecord.GetProperty("action").GetString().Should().Be("TemplateChanged");
        templateRecord.GetProperty("changes").GetProperty("effectiveFrom").GetString().Should().Be("2026-12");
        var recorded = templateRecord.GetProperty("changes").GetProperty("entries").EnumerateArray().ToList();
        recorded.Should().HaveCount(3);
        var salaryRecord = recorded.Single(e => e.GetProperty("sourceId").GetGuid() == income);
        salaryRecord.GetProperty("name").GetString().Should().NotBeNullOrWhiteSpace();
        salaryRecord.GetProperty("after").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null, "номиналы источников в историю не копируются");
        // #116 (N3): an entry of a record carries the context of its source stored with the record.
        var recordedEntries = templateRecord.GetProperty("parameters").GetProperty("months")[1].GetProperty("entries").EnumerateArray().ToList();
        var recordedSalary = recordedEntries.Single(e => e.GetProperty("sourceId").GetGuid() == income);
        (recordedSalary.GetProperty("direction").GetString(), recordedSalary.GetProperty("unavailableReason").ValueKind)
            .Should().Be(("Income", JsonValueKind.Null));
        recordedEntries.Single(e => e.GetProperty("sourceId").GetGuid() == payment).GetProperty("direction").GetString().Should().Be("Expense");
        recordedEntries.Single(e => e.GetProperty("kind").GetString() == "Everyday").GetProperty("direction").ValueKind.Should().Be(JsonValueKind.Null);

        var patch = await Client.PatchAsJsonAsync($"/api/v1/planned-transactions/{income}", new
        {
            OperationTypeId = salary,
            Amount = "2500",
            CurrencyId = usd,
            StartDate = new DateOnly(2026, 12, 20),
            Recurrence = new { Frequency = "monthly", Interval = 1 },
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());

        Amount(Item(Month(await RollingAsync(id), "2027-01"), income).GetProperty("amount")).Should().Be(2500m, "rolling forecast читает источник");
        // A change of a source is traced by the audit of the source, not by a new record of the plan history.
        (await GetPlanAsync(id)).GetProperty("latestRevision").GetInt32().Should().Be(2);
        (await GetPlanAsync(id)).GetProperty("version").GetInt32().Should().Be(Version(plan));
        (await Client.GetAsync($"/api/v1/financial-plans/{id}/revisions/3")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A deleted source stays in the plan and is shown as explicitly unavailable — no amount, no silent drop.
        (await Client.DeleteAsync($"/api/v1/planned-transactions/{payment}")).EnsureSuccessStatusCode();
        var afterDelete = await RollingAsync(id);
        var deleted = Item(Month(afterDelete, "2027-01"), payment);
        (deleted.GetProperty("status").GetString(), deleted.GetProperty("amount").ValueKind).Should().Be(("Unavailable", JsonValueKind.Null));
        deleted.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        afterDelete.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        // The history keeps what the plan said at the time: the payment and its name then.
        (await RevisionAsync(id, 2)).GetProperty("parameters").GetProperty("months")[1].GetProperty("entries").EnumerateArray()
            .Should().Contain(e => e.GetProperty("sourceId").GetGuid() == payment);
        // A record made after the delete keeps the payment with the reason it is unavailable (#116, N3).
        plan = await TemplateAsync(await GetPlanAsync(id), Link("PlannedTransaction", income), Link("PlannedTransaction", payment), Everyday(600m, "Еда", food));
        var afterDeleteRecord = await RevisionAsync(id, plan.GetProperty("latestRevision").GetInt32());
        afterDeleteRecord.GetProperty("parameters").GetProperty("months")[1].GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("sourceId").GetGuid() == payment).GetProperty("unavailableReason").GetString().Should().NotBeNullOrWhiteSpace();

        (await Client.GetAsync($"/api/v1/reporting/financial-plans/{Guid.NewGuid()}/rolling-forecast")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Closed_fund_is_shown_as_unavailable_in_the_rolling_forecast()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(5000m, AccountingStart, "Основной", currencyId: usd);
        var fund = await Client.CreateFundAsync(usd, 1000m, name: "Отпуск");
        var plan = await CreateAsync("С фондом", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), usd);
        plan = await TemplateAsync(plan, Link("Fund", fund.Id));
        Item(Month(await RollingAsync(Id(plan)), "2027-01"), fund.Id).GetProperty("status").GetString().Should().NotBe("Unavailable");

        (await Client.DeleteAsync($"/api/v1/funds/{fund.Id}")).IsSuccessStatusCode.Should().BeTrue();
        var item = Item(Month(await RollingAsync(Id(plan)), "2027-01"), fund.Id);
        item.GetProperty("status").GetString().Should().Be("Unavailable");
        item.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Source_in_another_currency_is_converted_with_a_rate_marked_without_one_and_a_plan_in_another_currency_does_not_bound_the_limit()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var rent = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var payment = await CreatePlannedAsync(rent, eur, new DateOnly(2027, 1, 10), 200m);

        var plan = await CreateAsync("В долларах", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), usd);
        plan = await TemplateAsync(plan, Link("PlannedTransaction", payment), Everyday(100m, "Еда", food));

        var withoutRate = await RollingAsync(Id(plan));
        var missing = Item(Month(withoutRate, "2027-01"), payment);
        (missing.GetProperty("status").GetString(), missing.GetProperty("amount").ValueKind).Should().Be(("RateMissing", JsonValueKind.Null));
        Month(withoutRate, "2027-01").GetProperty("assigned").ValueKind.Should().Be(JsonValueKind.Null, "итог с суммой без курса неизвестен");
        withoutRate.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");

        await SeedLatestRateAsync(eur, usd, 1.10m);
        var converted = Item(Month(await RollingAsync(Id(plan)), "2027-01"), payment);
        converted.GetProperty("status").GetString().Should().Be("Ok");
        Amount(converted.GetProperty("amount")).Should().Be(220m, "200 EUR по курсу 1.10 в валюте плана (USD)");

        (await CreateRawAsync("В евро", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), eur)).StatusCode
            .Should().Be(HttpStatusCode.Conflict, "#114: тот же месяц и область заняты — в любой валюте");
        await ArchiveAsync(await GetPlanAsync(Id(plan)));
        var euro = await CreateAsync("В евро", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), eur);
        euro = await TemplateAsync(euro, Everyday(100m, "Еда", food));
        var daily = await DailyAsync();
        daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("CurrencyMismatch");
        Amount(daily.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(80m, "B не применяется, лимит как без плана");
    }

    // ---- B of the daily limit ----

    [Fact]
    public async Task Open_everyday_assignment_bounds_the_daily_limit_80_to_30_at_once_and_archived_or_other_scope_plans_do_not()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var other = await Client.CreateOperationTypeIdAsync("Expense", "Связь");

        var none = await DailyAsync();
        none.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoPlan");
        Amount(none.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(80m);

        var plan = await CreateAsync("Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd);
        var empty = await DailyAsync();
        empty.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoAssignments", "пустой план применим, но ничего не ограничивает");
        Amount(empty.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(80m);

        plan = await TemplateAsync(plan, Everyday(600m, "Еда", food));
        var applied = await DailyAsync();
        var b = applied.GetProperty("assignedBudget");
        (b.GetProperty("status").GetString(), b.GetProperty("planId").GetGuid()).Should().Be(("Applied", Id(plan)));
        Amount(b.GetProperty("amount")).Should().Be(600m);
        Amount(applied.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(30m);
        applied.GetProperty("dailyLimit").GetProperty("limitingFactor").GetString().Should().Be("AssignedBudget");

        await Client.CreateOperationReturningIdAsync(wallet.Id, food, 100m, new DateOnly(2026, 12, 12), currencyId: usd);
        await Client.CreateOperationReturningIdAsync(wallet.Id, other, 50m, new DateOnly(2026, 12, 12), currencyId: usd);
        var spent = await DailyAsync();
        Amount(spent.GetProperty("assignedBudget").GetProperty("amount")).Should().Be(500m, "трата другого типа B не уменьшает");
        Amount(spent.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(25m, "без двойного вычета: 500/20");

        plan = await ArchiveAsync(plan);
        var archived = await DailyAsync();
        archived.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoPlan");
        Amount(archived.GetProperty("freeEnd")).Should().Be(1450m, "архив не трогает факты: 1600 − 150");

        var total = await CreateAsync("Весь баланс", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd, "IncludedInTotal");
        total = await TemplateAsync(total, Everyday(600m, "Еда", food));
        var mismatch = await DailyAsync();
        var mb = mismatch.GetProperty("assignedBudget");
        mb.GetProperty("status").GetString().Should().Be("ScopeMismatch");
        mb.GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null);
        mb.GetProperty("reasons").GetArrayLength().Should().BeGreaterThan(0, "несовпадение области видно явно");
        mismatch.GetProperty("dailyLimit").GetProperty("limitingFactor").GetString().Should().NotBe("AssignedBudget");
        // #99: a plan of another scope is absent B, not unknown B — the rest for life is the mandatory free 1600 − 150, exact.
        Amount(mismatch.GetProperty("availableToMonthEnd")).Should().Be(1450m);
        mismatch.GetProperty("availableCoverage").GetProperty("status").GetString().Should().Be("Complete");
    }

    // ---- Release blocker #99: unknown B ≠ absent B ----

    [Fact]
    public async Task Matching_plan_with_a_missing_rate_in_B_makes_the_rest_for_life_unknown_not_the_mandatory_free_1000()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        await Client.CreateWalletAsync(1000m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        // A planned food expense in EUR without a rate: the assignment «Еда» of the matching USD plan cannot be valued.
        await CreatePlannedAsync(food, eur, new DateOnly(2026, 12, 20), 50m);
        var plan = await CreateAsync("Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd);
        plan = await TemplateAsync(plan, Everyday(600m, "Еда", food));

        var daily = await DailyAsync();

        var b = daily.GetProperty("assignedBudget");
        b.GetProperty("status").GetString().Should().Be("Applied");
        b.GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null, "B неизвестен");
        daily.GetProperty("availableToMonthEnd").ValueKind.Should().Be(JsonValueKind.Null, "не 1000 как точный остаток");
        daily.GetProperty("availableCoverage").GetProperty("status").GetString().Should().Be("Partial");
        daily.GetProperty("availableCoverage").GetProperty("reasons").EnumerateArray().Select(r => r.GetString())
            .Should().Contain(r => r!.Contains("Еда"));
        daily.GetProperty("dailyLimit").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(daily.GetProperty("freeEnd")).Should().Be(1000m, "freeEnd — отдельная метрика проекции");
        daily.GetProperty("freeEndCoverage").GetProperty("status").GetString().Should().Be("Partial");
    }

    [Fact]
    public async Task B_zero_is_a_known_bound_the_rest_for_life_and_the_limit_are_exactly_0()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        await Client.CreateOperationReturningIdAsync(wallet.Id, food, 600m, new DateOnly(2026, 12, 5), currencyId: usd);
        var plan = await CreateAsync("Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd);
        plan = await TemplateAsync(plan, Everyday(600m, "Еда", food));

        var daily = await DailyAsync();

        Amount(daily.GetProperty("assignedBudget").GetProperty("amount")).Should().Be(0m);
        Amount(daily.GetProperty("availableToMonthEnd")).Should().Be(0m);
        daily.GetProperty("availableCoverage").GetProperty("status").GetString().Should().Be("Complete");
        Amount(daily.GetProperty("dailyLimit").GetProperty("amount")).Should().Be(0m);
        daily.GetProperty("dailyLimit").GetProperty("limitingFactor").GetString().Should().Be("AssignedBudget");
        Amount(daily.GetProperty("freeEnd")).Should().Be(1000m);
    }

    [Fact]
    public async Task Everyday_assignment_without_budgets_reads_the_planned_expenses_after_To_in_the_same_month()
    {
        // Ревью PR #90: назначение «Еда» 600, плановая трата еды 200 на 28.12; период до 20.12 — остаток назначения 400, а не 600
        // (20 в день с 12.12 по 31.12), как и при периоде до конца месяца.
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        await CreatePlannedAsync(food, usd, new DateOnly(2026, 12, 28), 200m);
        var plan = await CreateAsync("Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd);
        plan = await TemplateAsync(plan, Everyday(600m, "Еда", food));

        async Task<decimal> CashCloseOn20(string to)
        {
            var body = await ReadAsync(
                await Client.GetAsync($"/api/v1/reporting/financial-plan?from=2026-12-01&to={to}&currencyId={usd}&scope=SpendableIncluded"), HttpStatusCode.OK);
            var day = body.GetProperty("forecast").GetProperty("days").EnumerateArray()
                .Single(d => d.GetProperty("date").GetString() == "2026-12-20");
            return Amount(day.GetProperty("cashClose"));
        }

        var shortPeriod = await CashCloseOn20("2026-12-20");
        var wholeMonth = await CashCloseOn20("2026-12-31");
        shortPeriod.Should().Be(wholeMonth, "the residual of the month does not depend on the end of the period");
        shortPeriod.Should().Be(1600m - 20m * 9, "400 / 20 days from 12.12 = 20 a day, 9 days 12.12–20.12");
    }

    [Fact]
    public async Task Category_limit_bounds_the_daily_limit_without_doubling_the_forecast_and_a_next_month_plan_does_not_apply()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var category = (await ReadAsync(
            await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Еда", OperationTypeIds = new[] { food } }),
            HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var budget = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = "2026-12", CurrencyId = usd }), HttpStatusCode.Created))
            .GetProperty("id").GetGuid();
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budget}/limits/{category}", new { Limit = "600" })).EnsureSuccessStatusCode();

        var before = await DailyAsync();
        var freeEndBefore = Amount(before.GetProperty("freeEnd"));

        var next = await CreateAsync("Январь", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd);
        next = await TemplateAsync(next, Everyday(100m, "Еда", food));
        (await DailyAsync()).GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoPlan", "будущий план не влияет на текущий месяц");

        // #114: the December plan and the January plan are neighbours — both open at once.
        var plan = await CreateAsync("Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), usd);
        // #143: the link alone carries no amount — the budget of the month stays in the forecast, the plan bounds nothing.
        plan = await TemplateAsync(plan, Link("BudgetCategory", category));
        var unset = await DailyAsync();
        unset.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoAssignments");
        unset.GetProperty("assignedBudget").GetProperty("reasons").GetArrayLength().Should().Be(0);
        Amount(unset.GetProperty("freeEnd")).Should().Be(freeEndBefore);

        // The plan's own limit of 400 replaces the budget's 600 in the forecast — one limit, never 1 000.
        plan = await TemplateAsync(plan, new { Kind = "BudgetCategory", SourceId = category, Amount = "400" });
        var linked = await DailyAsync();
        linked.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("Applied");
        Amount(linked.GetProperty("assignedBudget").GetProperty("amount")).Should().Be(400m);
        Amount(linked.GetProperty("freeEnd")).Should().Be(freeEndBefore + 200m, "лимит плана и лимит бюджета одной категории не складываются");
        Amount(linked.GetProperty("dailyLimit").GetProperty("amount")).Should().BeLessThanOrEqualTo(30m);
    }
}

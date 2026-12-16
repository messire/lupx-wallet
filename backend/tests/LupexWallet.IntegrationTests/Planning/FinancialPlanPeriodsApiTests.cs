using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.Planning.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// #114 (ADR-0024 §1–2, §6): один открытый план на календарный месяц и область через реальный API и БД — 409
/// <c>financial-plan-period-overlap</c> со списком конфликтов (и в другой валюте), соседние месяцы и другая область разрешены,
/// архив освобождает период, гонка create/PATCH даёт ровно один успех, триггер-страховка ловит обход приложения, блокировка
/// параметров заполненного плана и устаревшая версия ничего не меняют, no-op не пишет историю; миграция существующих данных
/// (ID, ревизии, soft-deleted, legacy-пересечение → Conflict без точного B), повторный Migrate, Down/Up без потерь.
/// </summary>
public sealed class FinancialPlanPeriodsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string OverlapType = "https://lupexwallet/errors/financial-plan-period-overlap";
    private const string LockedType = "https://lupexwallet/errors/financial-plan-parameters-locked";
    private const string OpenFinancialPlansMigration = "20261216041953_OpenFinancialPlans";
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private void Today(int year, int month, int day) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> PlanAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await ReadAsync(response, expected);
        FinancialPlanContract.Create().ValidateSavedPlan(body);
        return body;
    }

    private static Task<HttpResponseMessage> CreateRawAsync(HttpClient client, string name, DateOnly from, DateOnly to, Guid currencyId, string? scope = null) =>
        client.PostAsJsonAsync("/api/v1/financial-plans", new { Name = name, From = from, To = to, CurrencyId = currencyId, Scope = scope });

    private async Task<JsonElement> CreateAsync(string name, DateOnly from, DateOnly to, Guid currencyId, string? scope = null) =>
        await PlanAsync(await CreateRawAsync(Client, name, from, to, currencyId, scope), HttpStatusCode.Created);

    private async Task<JsonElement> GetAsync(Guid id) => await PlanAsync(await Client.GetAsync($"/api/v1/financial-plans/{id}"));

    private async Task<JsonElement> ArchiveAsync(JsonElement plan) =>
        await PlanAsync(await Client.PostAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/archive", new { Version = Version(plan) }));

    private static Guid Id(JsonElement plan) => plan.GetProperty("id").GetGuid();

    private static int Version(JsonElement plan) => plan.GetProperty("version").GetInt32();

    private static int LatestRevision(JsonElement plan) => plan.GetProperty("latestRevision").GetInt32();

    private static object Everyday(decimal amount, string name, params Guid[] types) =>
        new { Kind = "Everyday", Name = name, Amount = amount.ToString(CultureInfo.InvariantCulture), OperationTypeIds = types };

    private static async Task<JsonElement> OverlapProblemAsync(HttpResponseMessage response)
    {
        var problem = await ReadAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("type").GetString().Should().Be(OverlapType);
        return problem;
    }

    private async Task<Guid> ArrangeAsync()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        await Client.CreateWalletAsync(1600m, AccountingStart, "Основной", currencyId: usd);
        return usd;
    }

    // ---- One open plan per month and scope ----

    [Fact]
    public async Task Year_plan_blocks_a_february_plan_with_409_and_its_conflicts_even_in_another_currency_and_through_patch()
    {
        var usd = await ArrangeAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var year = await CreateAsync("Год 2027", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), usd);

        foreach (var currency in new[] { usd, eur })
        {
            var problem = await OverlapProblemAsync(await CreateRawAsync(Client, "Февраль", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), currency));
            var conflict = problem.GetProperty("conflicts").EnumerateArray().Should().ContainSingle().Subject;
            conflict.GetProperty("planId").GetGuid().Should().Be(Id(year));
            conflict.GetProperty("name").GetString().Should().Be("Год 2027");
            (conflict.GetProperty("from").GetString(), conflict.GetProperty("to").GetString()).Should().Be(("2027-01-01", "2027-12-31"));
            conflict.GetProperty("months").EnumerateArray().Select(m => m.GetString()).Should().Equal("2027-02");
            problem.GetProperty("detail").GetString().Should().Contain("Год 2027").And.Contain("2027-02");
        }

        // A two-month overlap names both months; an empty plan moved into the year through PATCH gets the same 409.
        var spring = await OverlapProblemAsync(await CreateRawAsync(Client, "Зима", new DateOnly(2026, 11, 1), new DateOnly(2027, 2, 28), usd));
        spring.GetProperty("conflicts")[0].GetProperty("months").EnumerateArray().Select(m => m.GetString()).Should().Equal("2027-01", "2027-02");
        var next = await CreateAsync("2028", new DateOnly(2028, 1, 1), new DateOnly(2028, 3, 31), usd);
        await OverlapProblemAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(next)}", new
        {
            Version = Version(next), From = new DateOnly(2027, 12, 1), To = new DateOnly(2028, 3, 31),
        }));
        var unchanged = await GetAsync(Id(next));
        (unchanged.GetProperty("from").GetString(), Version(unchanged), LatestRevision(unchanged)).Should().Be(("2028-01-01", 1, 1));

        var list = await ReadAsync(await Client.GetAsync("/api/v1/financial-plans"), HttpStatusCode.OK);
        list.EnumerateArray().Should().HaveCount(2);
        list.EnumerateArray().Should().OnlyContain(p => p.GetProperty("overlaps").GetArrayLength() == 0, "новые данные не пересекаются");
    }

    [Fact]
    public async Task Adjacent_months_and_another_scope_are_allowed_and_an_archive_frees_the_period()
    {
        var usd = await ArrangeAsync();
        var january = await CreateAsync("Январь", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd);
        await CreateAsync("Февраль", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), usd);
        await CreateAsync("Все кошельки", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), usd, "IncludedInTotal");

        // Borders are calendar months: December–January touches the January plan.
        await OverlapProblemAsync(await CreateRawAsync(Client, "Декабрь–январь", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), usd));

        (await Client.DeleteAsync($"/api/v1/financial-plans/{Id(january)}?version={Version(january)}")).StatusCode
            .Should().Be(HttpStatusCode.Conflict, "открытый план не удаляется");
        january = await ArchiveAsync(january);
        january.GetProperty("status").GetString().Should().Be("Archived");
        var replacement = await CreateAsync("Январь заново", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), usd);
        replacement.GetProperty("status").GetString().Should().Be("Open");
        (await Client.DeleteAsync($"/api/v1/financial-plans/{Id(january)}?version={Version(january)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Concurrent_creates_and_period_patches_of_the_same_month_let_exactly_one_win()
    {
        var usd = await ArrangeAsync();
        var creates = await Task.WhenAll(Enumerable.Range(1, 6).Select(i =>
            CreateRawAsync(Client, $"Гонка {i}", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 31), usd)));
        creates.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        foreach (var failed in creates.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            failed.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await failed.Content.ReadAsStringAsync()).Should().Contain("financial-plan-period-overlap");
        }

        var april = await CreateAsync("Апрель", new DateOnly(2027, 4, 1), new DateOnly(2027, 4, 30), usd);
        var may = await CreateAsync("Май", new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 31), usd);
        var patches = await Task.WhenAll(new[] { april, may }.Select(plan => Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}", new
        {
            Version = Version(plan), From = new DateOnly(2027, 6, 1), To = new DateOnly(2027, 6, 30),
        })));
        patches.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);

        var plans = (await ReadAsync(await Client.GetAsync("/api/v1/financial-plans"), HttpStatusCode.OK)).EnumerateArray().ToList();
        plans.Count(p => p.GetProperty("from").GetString() == "2027-06-01").Should().Be(1);
        plans.Count(p => p.GetProperty("from").GetString() == "2027-03-01").Should().Be(1);
    }

    [Fact]
    public async Task Database_guard_rejects_an_overlap_that_bypasses_the_application()
    {
        var usd = await ArrangeAsync();
        var plan = await CreateAsync("Год", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), usd);
        var archived = await ArchiveAsync(await CreateAsync("Старый", new DateOnly(2028, 1, 1), new DateOnly(2028, 1, 31), usd));
        await CreateAsync("Новый", new DateOnly(2028, 1, 1), new DateOnly(2028, 1, 31), usd);

        var insert = () => ExecuteAsync(Fixture.ConnectionString, $"""
            INSERT INTO planning.financial_plans
                (id, name, period_from, period_to, currency_id, scope, status, version, latest_revision, created_at, updated_at, template, overrides)
            VALUES ('{Guid.NewGuid()}', 'Обход', DATE '2027-06-01', DATE '2027-06-30', '{usd}', 'SpendableIncluded', 'Open', 1, 1, now(), now(), '[]', '[]')
            """);
        var reopen = () => ExecuteAsync(Fixture.ConnectionString,
            $"UPDATE planning.financial_plans SET status = 'Open', archived_at = NULL WHERE id = '{Id(archived)}'");
        foreach (var bypass in new[] { insert, reopen })
        {
            (await bypass.Should().ThrowAsync<PostgresException>())
                .Where(e => e.SqlState == PostgresErrorCodes.ExclusionViolation && e.ConstraintName == "ex_financial_plans_open_period");
        }

        // A change that keeps the period and the scope is not re-checked; another scope is free.
        await ExecuteAsync(Fixture.ConnectionString, $"UPDATE planning.financial_plans SET name = 'Год 2027' WHERE id = '{Id(plan)}'");
        await ExecuteAsync(Fixture.ConnectionString, $"UPDATE planning.financial_plans SET scope = 'IncludedInTotal', status = 'Open' WHERE id = '{Id(archived)}'");
        (await GetAsync(Id(plan))).GetProperty("name").GetString().Should().Be("Год 2027");
    }

    [Fact]
    public async Task Database_guard_violation_past_the_command_check_is_the_same_409_with_conflicts_and_writes_nothing()
    {
        var usd = await ArrangeAsync();
        var year = await CreateAsync("Год 2027", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), usd);

        // A host whose command check sees no conflicts: the write reaches the trigger (23P01), the unit of work reads the
        // conflicts again in a new transaction and answers with the same problem as the command check.
        await using var blind = Fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFinancialPlanRepository>();
            services.AddScoped<FinancialPlanRepository>();
            services.AddScoped<IFinancialPlanRepository>(sp => new NoConflictsFinancialPlanRepository(sp.GetRequiredService<FinancialPlanRepository>()));
        }));
        var client = blind.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);

        var problem = await OverlapProblemAsync(await CreateRawAsync(client, "Февраль 2027", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), usd));
        var conflict = problem.GetProperty("conflicts").EnumerateArray().Should().ContainSingle().Subject;
        conflict.GetProperty("planId").GetGuid().Should().Be(Id(year));
        conflict.GetProperty("months").EnumerateArray().Select(m => m.GetString()).Should().Equal("2027-02");

        var plans = await ReadAsync(await Client.GetAsync("/api/v1/financial-plans"), HttpStatusCode.OK);
        plans.EnumerateArray().Select(Id).Should().Equal(Id(year));
        (await ScalarAsync(Fixture.ConnectionString, $"""
            SELECT (SELECT count(*) FROM planning.financial_plans WHERE id <> '{Id(year)}')
                 + (SELECT count(*) FROM planning.financial_plan_revisions WHERE financial_plan_id <> '{Id(year)}')
                 + (SELECT count(*) FROM audit.audit_entries WHERE entity_type = 'FinancialPlan' AND entity_id <> '{Id(year)}')
            """)).Should().Be("0", "отказ БД откатывает команду целиком: ни плана, ни истории, ни аудита");
    }

    /// <summary>Hides the conflicts from the command check only; everything else is the real repository.</summary>
    private sealed class NoConflictsFinancialPlanRepository(FinancialPlanRepository inner) : IFinancialPlanRepository
    {
        public void Add(FinancialPlan plan) => inner.Add(plan);

        public void AddRevision(FinancialPlanRevision revision) => inner.AddRevision(revision);

        public Task<FinancialPlan?> GetAsync(FinancialPlanId id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

        public Task<FinancialPlan?> GetForUpdateAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
            inner.GetForUpdateAsync(id, cancellationToken);

        public Task<IReadOnlyList<FinancialPlan>> ListAsync(CancellationToken cancellationToken) => inner.ListAsync(cancellationToken);

        public Task<IReadOnlyList<FinancialPlan>> ListOpenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            inner.ListOpenAsync(from, to, cancellationToken);

        public Task<IReadOnlyList<FinancialPlanRevision>> ListRevisionsAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
            inner.ListRevisionsAsync(id, cancellationToken);

        public Task<FinancialPlanRevision?> GetRevisionAsync(FinancialPlanId id, int number, CancellationToken cancellationToken) =>
            inner.GetRevisionAsync(id, number, cancellationToken);

        public Task<IReadOnlyList<FinancialPlanIntent>> ListIntentsAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
            inner.ListIntentsAsync(id, cancellationToken);

        public Task<List<FinancialPlanIntent>> ListIntentsForCaptureAsync(FinancialPlanId id, DateOnly fromMonth, CancellationToken cancellationToken) =>
            inner.ListIntentsForCaptureAsync(id, fromMonth, cancellationToken);

        public void AddIntent(FinancialPlanIntent intent) => inner.AddIntent(intent);

        public void RemoveIntent(FinancialPlanIntent intent) => inner.RemoveIntent(intent);

        public Task<IReadOnlyList<FinancialPlan>> ListWithOpenMonthAsync(DateOnly asOf, CancellationToken cancellationToken) =>
            inner.ListWithOpenMonthAsync(asOf, cancellationToken);

        public Task<bool> HadContentAsync(FinancialPlanId id, CancellationToken cancellationToken) => inner.HadContentAsync(id, cancellationToken);

        public Task<IReadOnlySet<FinancialPlanId>> ListIdsWithContentAsync(CancellationToken cancellationToken) =>
            inner.ListIdsWithContentAsync(cancellationToken);

        public Task AcquirePeriodLockAsync(CancellationToken cancellationToken) => inner.AcquirePeriodLockAsync(cancellationToken);

        public Task<IReadOnlyList<FinancialPlanPeriodConflict>> ListPeriodConflictsAsync(
            FinancialPlanId exceptId, FinancialPlanScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FinancialPlanPeriodConflict>>([]);
    }

    // ---- Parameters, versions, history ----

    [Fact]
    public async Task Filled_plan_locks_its_parameters_a_stale_version_mutates_nothing_and_a_no_op_writes_no_history()
    {
        var usd = await ArrangeAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var food = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var plan = await CreateAsync("Год", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), usd);

        // An empty plan corrects its parameters (history ParametersChanged), a no-op neither versions nor records.
        plan = await PlanAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}", new
        {
            Version = Version(plan), From = new DateOnly(2027, 2, 1), CurrencyId = eur, Scope = "IncludedInTotal",
        }));
        (plan.GetProperty("from").GetString(), plan.GetProperty("scope").GetString(), Version(plan), LatestRevision(plan))
            .Should().Be(("2027-02-01", "IncludedInTotal", 2, 2));
        var changes = (await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}/revisions/2"), HttpStatusCode.OK)).GetProperty("changes");
        changes.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["from", "currencyId", "scope"]);
        plan = await PlanAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}", new
        {
            Version = Version(plan), From = new DateOnly(2027, 2, 1), To = new DateOnly(2027, 12, 31), CurrencyId = eur, Scope = "IncludedInTotal", Name = "Год",
        }));
        (Version(plan), LatestRevision(plan)).Should().Be((2, 2));

        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan), Entries = new[] { Everyday(600m, "Еда", food) },
        }));
        plan.GetProperty("parametersEditable").GetBoolean().Should().BeFalse();

        var locked = await ReadAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}", new
        {
            Version = Version(plan), To = new DateOnly(2027, 6, 30),
        }), HttpStatusCode.Conflict);
        locked.GetProperty("type").GetString().Should().Be(LockedType);
        var stale = await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan) - 1, Entries = Array.Empty<object>(),
        }), HttpStatusCode.Conflict);
        stale.GetProperty("type").GetString().Should().NotBe(LockedType);

        var after = await GetAsync(Id(plan));
        (after.GetProperty("to").GetString(), Version(after), LatestRevision(after), after.GetProperty("template").GetArrayLength())
            .Should().Be(("2027-12-31", Version(plan), LatestRevision(plan), 1), "отказ — без мутации и без записи истории");

        // A filled plan is still renamed; emptying it does not unlock the parameters (it had content).
        after = await PlanAsync(await Client.PatchAsJsonAsync($"/api/v1/financial-plans/{Id(after)}", new { Version = Version(after), Name = "Год-2" }));
        after = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(after)}/template", new
        {
            Version = Version(after), Entries = Array.Empty<object>(),
        }));
        (after.GetProperty("isEmpty").GetBoolean(), after.GetProperty("parametersEditable").GetBoolean()).Should().Be((true, false));
        after.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString())
            .Should().Equal("Created", "ParametersChanged", "TemplateChanged", "ParametersChanged", "TemplateChanged");
    }

    // ---- Migration of existing data ----

    [Fact]
    public async Task Migration_keeps_ids_revisions_and_deleted_plans_reruns_as_a_no_op_rolls_back_without_loss_and_a_legacy_overlap_is_a_conflict()
    {
        Today(2026, 12, 12);
        var database = "fp114_migration_" + Guid.NewGuid().ToString("N");
        var admin = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = "postgres", Pooling = false };
        await ExecuteAsync(admin.ConnectionString, $"CREATE DATABASE \"{database}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:LupexWallet", connectionString));
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
            (await client.GetAsync("/api/v1/wallets")).EnsureSuccessStatusCode();
            await ExecuteAsync(connectionString,
                "INSERT INTO reference_data.available_currencies (code, name, refreshed_at) VALUES ('MGT', 'Тестовая', now()) ON CONFLICT (code) DO NOTHING");
            var wallet = await client.CreateWalletAsync(1000m, accountingStartDate: AccountingStart, currencyCode: "MGT");
            var food = await client.CreateOperationTypeIdAsync("Expense", "Еда");

            await MigratePlanningAsync(host, before: OpenFinancialPlansMigration);

            // The data of the previous model: an active plan with two approved revisions and a draft over the same December
            // (allowed before #114), an archived plan and a soft-deleted draft.
            var active = Guid.NewGuid();
            var draft = Guid.NewGuid();
            var archived = Guid.NewGuid();
            var deleted = Guid.NewGuid();
            var template = $$"""[{"kind":"Everyday","sourceId":"{{Guid.NewGuid()}}","name":"Еда","amount":300,"operationTypeIds":["{{food}}"],"excluded":false,"effectiveFrom":"2026-12-01"}]""";
            await ExecuteAsync(connectionString, $$"""
                INSERT INTO planning.financial_plans
                    (id, name, period_from, period_to, currency_id, scope, status, version, latest_revision, activated_at, archived_at,
                     created_at, updated_at, deleted_at, template, overrides)
                VALUES
                    ('{{active}}', 'Активный', DATE '2026-12-01', DATE '2027-11-30', '{{wallet.CurrencyId}}', 'SpendableIncluded', 'Active', 5, 2,
                     now(), NULL, now(), now(), NULL, '{{template}}', '[]'),
                    ('{{draft}}', 'Черновик', DATE '2026-12-01', DATE '2027-02-28', '{{wallet.CurrencyId}}', 'SpendableIncluded', 'Draft', 1, 0,
                     NULL, NULL, now(), now(), NULL, '[]', '[]'),
                    ('{{archived}}', 'Архивный', DATE '2025-01-01', DATE '2025-12-31', '{{wallet.CurrencyId}}', 'SpendableIncluded', 'Archived', 3, 1,
                     now(), now(), now(), now(), NULL, '[]', '[]'),
                    ('{{deleted}}', 'Удалённый', DATE '2026-12-01', DATE '2026-12-31', '{{wallet.CurrencyId}}', 'SpendableIncluded', 'Draft', 1, 0,
                     NULL, NULL, now(), now(), now(), '[]', '[]');
                INSERT INTO planning.financial_plan_revisions (id, financial_plan_id, number, as_of, approved_at, parameters, expansion)
                VALUES
                    ('{{Guid.NewGuid()}}', '{{active}}', 1, DATE '2026-11-01', TIMESTAMPTZ '2026-11-01 10:00+00', '{"name":"Активный"}', '{"months":[]}'),
                    ('{{Guid.NewGuid()}}', '{{active}}', 2, DATE '2026-12-01', TIMESTAMPTZ '2026-12-01 10:00+00', '{"name":"Активный"}', '{"months":[]}'),
                    ('{{Guid.NewGuid()}}', '{{archived}}', 1, DATE '2025-01-01', TIMESTAMPTZ '2025-01-01 10:00+00', '{"name":"Архивный"}', '{"months":[]}');
                """);

            await MigratePlanningAsync(host);
            await MigratePlanningAsync(host); // a repeated run is a no-op

            (await ScalarAsync(connectionString, """
                SELECT string_agg(name || ':' || status || ':' || coalesce(legacy_status, '-') || ':' || (deleted_at IS NOT NULL), ',' ORDER BY name)
                FROM planning.financial_plans
                """)).Should().Be("Активный:Open:Active:false,Архивный:Archived:Archived:false,Удалённый:Open:Draft:true,Черновик:Open:Draft:false");
            (await ScalarAsync(connectionString, $"""
                SELECT string_agg(financial_plan_id::text || ':' || number || ':' || kind || ':' || (recorded_at = approved_at), ',' ORDER BY financial_plan_id, number)
                FROM planning.financial_plan_revisions WHERE financial_plan_id = '{active}'
                """)).Should().Be($"{active}:1:Approved:true,{active}:2:Approved:true");
            (await ScalarAsync(connectionString, "SELECT count(*)::text FROM planning.financial_plan_revisions")).Should().Be("3");

            // The legacy overlap stays visible: the list marks it, the main page does not guess an exact B.
            var plans = await ReadAsync(await client.GetAsync("/api/v1/financial-plans"), HttpStatusCode.OK);
            var activeView = plans.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == active);
            FinancialPlanContract.Create().ValidateSavedPlan(activeView);
            activeView.GetProperty("overlaps").EnumerateArray().Select(o => o.GetProperty("planId").GetGuid()).Should().Equal(draft);
            (activeView.GetProperty("isEmpty").GetBoolean(), activeView.GetProperty("parametersEditable").GetBoolean()).Should().Be((false, false));
            var daily = await ReadAsync(await client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
            FinancialPlanContract.Create().ValidateDailyFinance(daily);
            daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("Conflict");
            daily.GetProperty("dailyLimit").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null, "при конфликте планов точного B нет");
            var matrix = await ReadAsync(await client.GetAsync($"/api/v1/reporting/financial-plans/{draft}/matrix"), HttpStatusCode.OK);
            matrix.GetProperty("mainPage").GetProperty("status").GetString().Should().Be("Conflict");

            // The history continues the counter of the legacy revisions; a filled legacy plan is renamed but not re-periodised.
            var renamed = await ReadAsync(await client.PatchAsJsonAsync($"/api/v1/financial-plans/{active}", new { Version = 5, Name = "Год" }), HttpStatusCode.OK);
            (LatestRevision(renamed), Version(renamed)).Should().Be((3, 6));
            (await client.PatchAsJsonAsync($"/api/v1/financial-plans/{active}", new { Version = 6, To = new DateOnly(2027, 1, 31) }))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Archiving the draft resolves the overlap; the main page gets its exact B back.
            (await client.PostAsJsonAsync($"/api/v1/financial-plans/{draft}/archive", new { Version = 1 })).EnsureSuccessStatusCode();
            daily = await ReadAsync(await client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);
            daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("Applied");

            // Down: the old statuses come back from legacy_status, automatic history is kept aside, nothing is deleted.
            await MigratePlanningAsync(host, before: OpenFinancialPlansMigration);
            (await ScalarAsync(connectionString, "SELECT string_agg(name || ':' || status, ',' ORDER BY name) FROM planning.financial_plans"))
                .Should().Be("Архивный:Archived,Год:Active,Удалённый:Draft,Черновик:Archived");
            (await ScalarAsync(connectionString, "SELECT count(*)::text FROM planning.financial_plan_revisions")).Should().Be("3");
            (await ScalarAsync(connectionString, "SELECT string_agg(action, ',' ORDER BY action) FROM planning.financial_plan_history_backup"))
                .Should().Be("Archived,ParametersChanged", "записи Change после миграции (переименование, архив) отложены, не удалены");
            (await ScalarAsync(connectionString, "SELECT string_agg(name || ':' || latest_revision, ',' ORDER BY name) FROM planning.financial_plans"))
                .Should().Be("Архивный:1,Год:2,Удалённый:0,Черновик:0", "старый код читает latest_revision как номер последней утверждённой ревизии");

            await MigratePlanningAsync(host);
            (await ScalarAsync(connectionString, """
                SELECT string_agg(name || ':' || status || ':' || coalesce(legacy_status, '-'), ',' ORDER BY name) FROM planning.financial_plans
                """)).Should().Be("Архивный:Archived:Archived,Год:Open:Active,Удалённый:Open:Draft,Черновик:Archived:Archived");
            (await ScalarAsync(connectionString, "SELECT count(*)::text FROM planning.financial_plan_revisions WHERE kind = 'Approved'")).Should().Be("3");

            // The repeated Up continues the numbering after the records set aside by Down: no number is given twice.
            var backupMax = int.Parse((await ScalarAsync(connectionString,
                $"SELECT max(number)::text FROM planning.financial_plan_history_backup WHERE financial_plan_id = '{active}'"))!, CultureInfo.InvariantCulture);
            backupMax.Should().Be(3);
            int.Parse((await ScalarAsync(connectionString, $"SELECT latest_revision::text FROM planning.financial_plans WHERE id = '{active}'"))!,
                CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(backupMax);
            var renamedAgain = await ReadAsync(await client.PatchAsJsonAsync($"/api/v1/financial-plans/{active}", new { Version = 6, Name = "Год-2" }), HttpStatusCode.OK);
            LatestRevision(renamedAgain).Should().BeGreaterThan(backupMax);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(admin.ConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    private static async Task MigratePlanningAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, string? before = null)
    {
        using var scope = host.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<LupexWallet.Planning.Infrastructure.PlanningDbContext>();
        if (before is null)
        {
            await context.Database.MigrateAsync();
            return;
        }

        var previous = context.Database.GetMigrations().TakeWhile(id => id != before).Last();
        await context.GetService<IMigrator>().MigrateAsync(previous);
    }

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

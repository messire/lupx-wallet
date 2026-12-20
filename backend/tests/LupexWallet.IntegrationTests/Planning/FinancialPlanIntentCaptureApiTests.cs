using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// S3 (#114 для #115, ADR-0024 §5): the planned intent of the open months is captured by the background writer of Planning (the
/// hosted service is removed in the test host — the tests run its pass and its signals directly), and the closed months of the
/// matrix are compared with it. #139 (ADR-0028): funds have no contribution schedule — the intents an old schedule captured keep
/// the past months of a legacy «Fund» link, an explicit change of the fund ends the old schedule in the open months (no amount of
/// its own); a retro edit of a loan schedule does not change the intent; a source without occurrences in a captured month is 0; a
/// failure of the capture never rolls back the source command; archived plans are captured. Today 12.12.2026, 10 000 USD.
/// </summary>
public sealed class FinancialPlanIntentCaptureApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    /// <summary>Runs the queued signals and a daily pass of the capture (ADR-0024 §5) — what the hosted service does.</summary>
    public static async Task CaptureAsync(ApiTestFixture fixture, IServiceProvider? services = null)
    {
        var capture = (services ?? fixture.Factory.Services).GetRequiredService<FinancialPlanIntentCaptureService>();
        await capture.ProcessSignalsAsync(CancellationToken.None);
        await capture.RunPassAsync(FinancialPlanIntentTrigger.Daily, CancellationToken.None);
    }

    private static async Task SignalsAsync(IServiceProvider services) =>
        await services.GetRequiredService<FinancialPlanIntentCaptureService>().ProcessSignalsAsync(CancellationToken.None);

    private void Today(int year, int month, int day) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));

    private static decimal? Amount(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> MatrixAsync(Guid id)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/matrix"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private static JsonElement Cell(JsonElement matrix, string month, Guid sourceId) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month)
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId).GetProperty("amounts");

    private async Task<string?> IntentsAsync(Guid planId) => await ScalarAsync($"""
        SELECT string_agg(to_char(month, 'YYYY-MM') || '|' || kind || '|' || occurrence_key || '|' || state || '|' || coalesce(amount::text, '-')
                          || '|' || captured_at::text, ',' ORDER BY month, kind, source_id, occurrence_key)
        FROM planning.financial_plan_intents WHERE financial_plan_id = '{planId}'
        """);

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync()) as string;
    }

    private sealed record Setup(Guid Usd, Guid WalletId, Guid RentType);

    private async Task<Setup> ArrangeAsync()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10000m, AccountingStart, "Основной", currencyId: usd);
        var rentType = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        return new Setup(usd, wallet.Id, rentType);
    }

    private async Task<Guid> PlanAsync(Setup setup, DateOnly from, DateOnly to, params object[] entries)
    {
        var plan = await ReadAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = $"План {Guid.NewGuid():N}"[..20], From = from, To = to, CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        var updated = await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{plan.GetProperty("id").GetGuid()}/template", new
        {
            Version = plan.GetProperty("version").GetInt32(), Entries = entries,
        }), HttpStatusCode.OK);
        return updated.GetProperty("id").GetGuid();
    }

    private static object Link(string kind, Guid sourceId) => new { Kind = kind, SourceId = sourceId };

    private async Task<Guid> FundAsync(Setup setup, decimal target)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = target.ToString(CultureInfo.InvariantCulture), CurrencyId = setup.Usd, Kind = "Goal",
        });
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    /// <summary>
    /// #139: the intents a capture wrote before #139 from the Fixed 100 schedule of the fund (the 5th and the 15th of December, the 15th
    /// of January and February; captured on 01.12) — the existing data of a plan with a legacy «Fund» link.
    /// </summary>
    private async Task SeedOldScheduleIntentsAsync(Guid plan, Guid fund, Guid usd)
    {
        var rows = new List<string>();
        foreach (var (month, days) in new[] { ("2026-12-01", new[] { 5, 15 }), ("2027-01-01", new[] { 15 }), ("2027-02-01", new[] { 15 }) })
        {
            rows.Add($"('{plan}', '{month}', 'Fund', '{fund}', '*', NULL, NULL, NULL, 'Captured', '2026-12-01T10:00:00Z', '2026-12-01')");
            foreach (var day in days)
            {
                var date = $"{month[..8]}{day:00}";
                rows.Add($"('{plan}', '{month}', 'Fund', '{fund}', 'aaaaaaaa-0000-0000-0000-000000000001:1:{date}', '{date}', 100, '{usd}', 'Known', '2026-12-01T10:00:00Z', '2026-12-01')");
            }
        }

        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"""
            INSERT INTO planning.financial_plan_intents
                (financial_plan_id, month, kind, source_id, occurrence_key, occurrence_date, amount, currency_id, state, captured_at, captured_as_of)
            VALUES {string.Join(", ", rows)}
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static IEnumerable<string> Rows(string? intents, string month) =>
        intents!.Split(',').Where(r => r.StartsWith(month, StringComparison.Ordinal)).Select(r => string.Join('|', r.Split('|')[..5]));

    [Fact]
    public async Task Old_schedule_intents_keep_the_passed_obligation_and_nothing_is_planned_from_the_old_schedule()
    {
        // #139: a fund has no contribution schedule any more — the capture deletes the keys of the old schedule dated from asOf (12.12),
        // keeps the passed obligation of 05.12 and never rewrites a closed month.
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, 1000m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await SeedOldScheduleIntentsAsync(plan, fund, setup.Usd);

        await CaptureAsync(Fixture);
        var captured = await IntentsAsync(plan);
        Rows(captured, "2026-12").Should().BeEquivalentTo("2026-12|Fund|*|Captured|-", "2026-12|Fund|aaaaaaaa-0000-0000-0000-000000000001:1:2026-12-05|Known|100");
        Rows(captured, "2027-01").Should().Equal("2027-01|Fund|*|NotApplicable|-");
        Rows(captured, "2027-02").Should().Equal("2027-02|Fund|*|NotApplicable|-");
        await CaptureAsync(Fixture);
        (await IntentsAsync(plan)).Should().Be(captured, "a repeated pass writes nothing");

        var matrix = await MatrixAsync(plan);
        Amount(Cell(matrix, "2026-12", fund).GetProperty("planned")).Should().Be(100m, "the passed obligation stays the intent of its month");
        var january = Cell(matrix, "2027-01", fund);
        Amount(january.GetProperty("planned")).Should().BeNull();
        january.GetProperty("unavailable").GetProperty("planned").GetString().Should().Be("NoPlannedAmount");
        Amount(january.GetProperty("forecast")).Should().Be(0m, "nothing is forecast from the old schedule");

        // January: December is closed and keeps 100 / 0 / −100.
        Today(2027, 1, 12);
        await CaptureAsync(Fixture);
        var december = Cell(await MatrixAsync(plan), "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual")), Amount(december.GetProperty("deviation")))
            .Should().Be((100m, 0m, -100m));
        Rows(await IntentsAsync(plan), "2026-12").Should().Equal(Rows(captured, "2026-12"), "a closed month is never rewritten");
    }

    [Fact]
    public async Task Closing_a_fund_keeps_the_passed_obligations_and_removes_the_old_schedule_from_the_date_of_the_capture()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, 1000m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await SeedOldScheduleIntentsAsync(plan, fund, setup.Usd);

        // 15.12 is missed; 16.12 the fund is closed.
        Today(2026, 12, 16);
        (await Client.PostAsync($"/api/v1/funds/{fund}/close", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await SignalsAsync(Fixture.Factory.Services);

        var intents = await IntentsAsync(plan);
        Rows(intents, "2026-12").Should().Contain("2026-12|Fund|aaaaaaaa-0000-0000-0000-000000000001:1:2026-12-15|Known|100", "the passed obligation stays");
        Rows(intents, "2027-01").Should().Equal("2027-01|Fund|*|NotApplicable|-");
        var matrix = await MatrixAsync(plan);
        var december = Cell(matrix, "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual"))).Should().Be((200m, 0m));
        Amount(Cell(matrix, "2027-01", fund).GetProperty("planned")).Should().BeNull();
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2027-01")
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == fund)
            .GetProperty("reason").GetString().Should().Be("Фонд закрыт");
    }

    [Fact]
    public async Task Retro_edit_of_a_loan_schedule_does_not_change_the_closed_month_and_a_source_without_occurrences_is_zero()
    {
        var setup = await ArrangeAsync();
        var creditor = await Client.CreateCreditorAsync();
        var loan = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/loans", new
        {
            CreditorId = creditor.Id, Name = "Рассрочка", CurrencyId = setup.Usd, MonthlyPaymentAmount = "100",
            FirstPaymentDate = new DateOnly(2026, 12, 20), NumberOfPayments = 2,
            DefaultWalletId = setup.WalletId, ExpenseOperationTypeId = setup.RentType,
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        // A one-off rent payment of February only: December and January have no occurrence of it.
        var oneOff = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = setup.RentType, Amount = "500", CurrencyId = setup.Usd, WalletId = setup.WalletId, StartDate = new DateOnly(2027, 2, 10),
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Loan", loan), Link("PlannedTransaction", oneOff));
        await CaptureAsync(Fixture);

        Today(2027, 1, 12);
        // ADR-0026: «change the payment amount» of the overdue December item and of January (positions 0 and 1).
        await ReadAsync(await Client.ChangeAmountAsync(loan, 0, 300m), HttpStatusCode.OK);
        await ReadAsync(await Client.ChangeAmountAsync(loan, 1, 250m), HttpStatusCode.OK);
        await CaptureAsync(Fixture);

        var matrix = await MatrixAsync(plan);
        Amount(Cell(matrix, "2026-12", loan).GetProperty("planned")).Should().Be(100m, "the retro edit does not rewrite the closed month");
        Amount(Cell(matrix, "2027-01", loan).GetProperty("planned")).Should().Be(250m, "the open month follows the current schedule");
        var noOccurrence = Cell(matrix, "2026-12", oneOff);
        Amount(noOccurrence.GetProperty("planned")).Should().Be(0m, "the marker without occurrences is 0, not unknown");
        noOccurrence.GetProperty("unavailable").GetProperty("planned").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(Cell(matrix, "2027-02", oneOff).GetProperty("planned")).Should().Be(500m);
    }

    [Fact]
    public async Task Archived_plan_is_captured_and_a_failed_capture_does_not_roll_back_the_source_command()
    {
        var setup = await ArrangeAsync();
        var rent = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = setup.RentType, Amount = "1500", CurrencyId = setup.Usd, WalletId = setup.WalletId, StartDate = new DateOnly(2026, 12, 20),
            Recurrence = new { Frequency = "Monthly", Interval = 1 },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("PlannedTransaction", rent));
        var version = (await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{plan}"), HttpStatusCode.OK)).GetProperty("version").GetInt32();
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/financial-plans/{plan}/archive", new { Version = version }), HttpStatusCode.OK);

        // A host whose capture always fails: the edit of the source commits, the capture logs the error and writes nothing.
        await using var failing = Fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFinancialPlanExpansion>();
            services.AddScoped<IFinancialPlanExpansion, FailingExpansion>();
        }));
        var client = failing.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        var patch = await client.PatchAsJsonAsync($"/api/v1/planned-transactions/{rent}", new
        {
            OperationTypeId = setup.RentType, Amount = "1700", CurrencyId = setup.Usd, WalletId = setup.WalletId, StartDate = new DateOnly(2026, 12, 20),
            Recurrence = new { Frequency = "Monthly", Interval = 1 },
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        await CaptureAsync(Fixture, failing.Services);
        (await IntentsAsync(plan)).Should().BeNull("the failed capture writes nothing");
        (await ReadAsync(await Client.GetAsync($"/api/v1/planned-transactions/{rent}"), HttpStatusCode.OK))
            .GetProperty("amount").ToString().Should().Contain("1700", "the source command is not rolled back");

        // The real writer captures the archived plan too.
        await CaptureAsync(Fixture);
        (await IntentsAsync(plan)).Should().Contain("2026-12|PlannedTransaction|2026-12-20|Known|1700");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Explicit_fund_change_whose_capture_failed_or_was_lost_is_applied_by_the_next_pass(bool captureFailed)
    {
        // Codex review of PR #119 (ADR-0024 §5): an explicit change of the fund (here — closing it) whose capture failed, or whose
        // in-memory signal was lost before the capture (a restart), must not leave the old intent forever: the next pass of any
        // process applies it. #139: the old schedule rows are seeded as the existing data.
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, 1000m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await SeedOldScheduleIntentsAsync(plan, fund, setup.Usd);

        await using var failing = Fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFinancialPlanExpansion>();
            services.AddScoped<IFinancialPlanExpansion, FailingExpansion>();
        }));
        var client = failing.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        (await client.PostAsync($"/api/v1/funds/{fund}/close", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        if (captureFailed)
        {
            await SignalsAsync(failing.Services);
        }

        Rows(await IntentsAsync(plan), "2027-01").Should().Contain(r => r.EndsWith(":2027-01-15|Known|100"));

        // Another process (the signal is not in its memory): its daily pass applies the change, once.
        await CaptureAsync(Fixture);
        Rows(await IntentsAsync(plan), "2027-01").Should().Equal("2027-01|Fund|*|NotApplicable|-");
        Rows(await IntentsAsync(plan), "2027-02").Should().Equal("2027-02|Fund|*|NotApplicable|-");
        Amount(Cell(await MatrixAsync(plan), "2027-01", fund).GetProperty("planned")).Should().BeNull();
        (await ScalarAsync($"SELECT count(*)::text FROM planning.financial_plan_pending_explicit_funds WHERE fund_id = '{fund}'")).Should().Be("0", "applied");
    }

    private sealed class FailingExpansion : IFinancialPlanExpansion
    {
        public Task<FinancialPlanIntentCapture> CaptureIntentsAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Прогноз периода недоступен");
    }
}

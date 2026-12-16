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
/// matrix are compared with it: a missed Fixed contribution stays 100 after the month closes without opening any screen; a retro
/// edit of a loan schedule, a cancelled remainder, an unplanned reserve and a skipped contribution do not change the intent; an
/// explicit change of the fund does (open months only); a source without occurrences in a captured month is 0; a failure of the
/// capture never rolls back the source command; archived plans are captured. Today 12.12.2026, 10 000 USD.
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

    private async Task<Guid> FundAsync(Setup setup, string strategy, decimal target, decimal? amount = null, DateOnly? targetDate = null)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/funds", FundBody(setup, strategy, target, amount, targetDate));
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static object FundBody(Setup setup, string strategy, decimal target, decimal? amount, DateOnly? targetDate) => new
    {
        Name = "Отпуск", TargetAmount = target.ToString(CultureInfo.InvariantCulture), CurrencyId = setup.Usd, Priority = 0, Strategy = strategy,
        TargetDate = targetDate,
        Contribution = new { WalletId = setup.WalletId, CurrencyId = setup.Usd, Day = 15, Amount = amount?.ToString(CultureInfo.InvariantCulture) },
    };

    private async Task<JsonElement> ContributionAsync(Guid fundId, string originalDate)
    {
        var items = (await ReadAsync(await Client.GetAsync($"/api/v1/reporting/fund-contributions?fundId={fundId}"), HttpStatusCode.OK)).GetProperty("items");
        return items.EnumerateArray().SingleOrDefault(i => i.GetProperty("originalDate").GetString() == originalDate) is { ValueKind: JsonValueKind.Object } item
            ? item
            : throw new InvalidOperationException(items.GetRawText());
    }

    private static object Key(JsonElement item, decimal? executed = null) => new
    {
        ScheduleId = item.GetProperty("scheduleId").GetGuid(),
        Revision = item.GetProperty("revision").GetInt32(),
        OriginalDate = item.GetProperty("originalDate").GetString(),
        ExecutedAmount = executed?.ToString(CultureInfo.InvariantCulture),
    };

    [Fact]
    public async Task Missed_fixed_contribution_of_a_closed_month_stays_100_without_opening_any_screen_and_the_capture_is_idempotent()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Fixed", 1000m, amount: 100m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));

        // The startup/daily pass captures the open months; the matrix is never opened in December.
        await CaptureAsync(Fixture);
        var captured = await IntentsAsync(plan);
        captured.Should().Contain("2026-12|Fund|").And.Contain("|Known|100|");
        await CaptureAsync(Fixture);
        (await IntentsAsync(plan)).Should().Be(captured, "a repeated pass writes nothing");

        // January: the contribution of 15.12 was never executed — Funds no longer plans it for December.
        Today(2027, 1, 12);
        await CaptureAsync(Fixture);
        var december = Cell(await MatrixAsync(plan), "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual")), Amount(december.GetProperty("deviation")))
            .Should().Be((100m, 0m, -100m));
        (await IntentsAsync(plan))!.Split(',').Where(r => r.StartsWith("2026-12")).Should()
            .Equal(captured!.Split(',').Where(r => r.StartsWith("2026-12")), "a closed month is never rewritten");
    }

    [Fact]
    public async Task Skipped_contribution_and_an_unplanned_reserve_keep_the_planned_deadline_and_an_explicit_deadline_edit_changes_open_months()
    {
        var setup = await ArrangeAsync();
        // Deadline 1 200 by 31.05: six dates (15.12 … 15.05) — 200 each.
        var fund = await FundAsync(setup, "Deadline", 1200m, targetDate: new DateOnly(2027, 5, 31));
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 3, 31), Link("Fund", fund));
        await CaptureAsync(Fixture);
        Amount(Cell(await MatrixAsync(plan), "2027-01", fund).GetProperty("planned")).Should().Be(200m);

        // 15.12 is skipped (not executed) and an unplanned reserve of 300 is made: Funds recalculates, the intent does not.
        Today(2027, 1, 12);
        await Client.ReserveFundAsync(fund, setup.WalletId, 300m);
        await CaptureAsync(Fixture);
        var matrix = await MatrixAsync(plan);
        var january = Cell(matrix, "2027-01", fund);
        Amount(january.GetProperty("planned")).Should().Be(200m, "a skip or an unplanned reserve does not change the plan");
        Amount(january.GetProperty("forecastDeviation")).Should().NotBe(0m, "the recalculation of Funds is only in the forecast");
        Amount(Cell(matrix, "2027-02", fund).GetProperty("planned")).Should().Be(200m, "the skip does not raise the next months");
        Amount(Cell(matrix, "2026-12", fund).GetProperty("planned")).Should().Be(200m);

        // An explicit edit of the deadline (FundUpdated.PlanningChanged): the open months take the new schedule.
        var patch = await Client.PatchAsJsonAsync($"/api/v1/funds/{fund}", FundBody(setup, "Deadline", 1200m, null, new DateOnly(2027, 3, 31)));
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        await SignalsAsync(Fixture.Factory.Services);
        matrix = await MatrixAsync(plan);
        var newPlanned = Amount(Cell(matrix, "2027-02", fund).GetProperty("planned"));
        newPlanned.Should().BeGreaterThan(200m, "the new schedule of the shorter deadline");
        Amount(Cell(matrix, "2027-03", fund).GetProperty("planned")).Should().Be(newPlanned);
        Amount(Cell(matrix, "2026-12", fund).GetProperty("planned")).Should().Be(200m, "the closed month keeps its intent");
    }

    [Fact]
    public async Task Closing_a_fund_removes_its_keys_from_the_date_of_the_capture_and_keeps_the_missed_contribution()
    {
        // Review S3/S4 (R3): FundClosed is an explicit change of the planning of the fund from asOf.
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Fixed", 1000m, amount: 100m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await CaptureAsync(Fixture);

        // 15.12 is missed; 16.12 the fund is closed.
        Today(2026, 12, 16);
        (await Client.PostAsync($"/api/v1/funds/{fund}/close", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await SignalsAsync(Fixture.Factory.Services);

        var intents = (await IntentsAsync(plan))!.Split(',');
        intents.Should().Contain(r => r.StartsWith("2026-12|Fund|") && r.Contains(":2026-12-15|Known|100|"), "the passed obligation stays");
        intents.Should().Contain(r => r.StartsWith("2027-01|Fund|") && r.Contains(":2027-01-15|Removed|"));
        intents.Should().Contain(r => r.StartsWith("2027-02|Fund|") && r.Contains(":2027-02-15|Removed|"));

        var matrix = await MatrixAsync(plan);
        var december = Cell(matrix, "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual")), Amount(december.GetProperty("deviation")))
            .Should().Be((100m, 0m, -100m));
        var january = Cell(matrix, "2027-01", fund);
        (Amount(january.GetProperty("planned")), Amount(january.GetProperty("forecastDeviation"))).Should().Be((0m, 0m));
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == "2027-01")
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == fund)
            .GetProperty("reason").GetString().Should().Be("Фонд закрыт");

        // A later daily pass does not bring the schedule back.
        Today(2026, 12, 17);
        await CaptureAsync(Fixture);
        Amount(Cell(await MatrixAsync(plan), "2027-02", fund).GetProperty("planned")).Should().Be(0m);
    }

    [Fact]
    public async Task Remainder_cancelled_after_the_month_closed_does_not_change_the_closed_month()
    {
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Fixed", 1000m, amount: 100m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await CaptureAsync(Fixture);

        Today(2026, 12, 15);
        var due = await ContributionAsync(fund, "2026-12-15");
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/execute", Key(due, 40m)), HttpStatusCode.OK);
        await CaptureAsync(Fixture);

        Today(2027, 1, 12);
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/contributions/cancel-remainder", Key(due)), HttpStatusCode.OK);
        await CaptureAsync(Fixture);

        var december = Cell(await MatrixAsync(plan), "2026-12", fund);
        (Amount(december.GetProperty("planned")), Amount(december.GetProperty("actual")), Amount(december.GetProperty("deviation")))
            .Should().Be((100m, 40m, -60m));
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
        // Codex review of PR #119 (ADR-0024 §5): an explicit change of the fund (here — closing it: the keys of its schedule stay,
        // so without the explicit signal the passes only insert missing keys and keep the Known 100) whose capture failed, or whose
        // in-memory signal was lost before the capture (a restart), must not leave the old intent forever: the next pass of any
        // process applies it.
        var setup = await ArrangeAsync();
        var fund = await FundAsync(setup, "Fixed", 1000m, amount: 100m);
        var plan = await PlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), Link("Fund", fund));
        await CaptureAsync(Fixture);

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

        (await IntentsAsync(plan))!.Split(',').Should().Contain(r => r.StartsWith("2027-01|Fund|") && r.Contains(":2027-01-15|Known|100|"));

        // Another process (the signal is not in its memory): its daily pass applies the explicit change, once.
        await CaptureAsync(Fixture);
        var intents = (await IntentsAsync(plan))!.Split(',');
        intents.Should().Contain(r => r.StartsWith("2027-01|Fund|") && r.Contains(":2027-01-15|Removed|"));
        intents.Should().Contain(r => r.StartsWith("2027-02|Fund|") && r.Contains(":2027-02-15|Removed|"));
        Amount(Cell(await MatrixAsync(plan), "2027-01", fund).GetProperty("planned")).Should().Be(0m);
        (await ScalarAsync($"SELECT count(*)::text FROM planning.financial_plan_pending_explicit_funds WHERE fund_id = '{fund}'")).Should().Be("0", "applied");
    }

    private sealed class FailingExpansion : IFinancialPlanExpansion
    {
        public Task<FinancialPlanIntentCapture> CaptureIntentsAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Прогноз периода недоступен");
    }
}

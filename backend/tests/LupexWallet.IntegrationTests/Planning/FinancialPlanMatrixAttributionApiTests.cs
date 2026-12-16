using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// Release blocker #98 (ADR-0020 §2, §5; ADR-0025; #115): through the real API, the matrix, the rolling forecast and the revision of a
/// saved plan count every assignment and every operation once. Today 12.12.2026, 10 000 USD; salary 1 000 on the 5th, grocery
/// 200 on the 10th (type «Продукты»), everyday «Еда» 500 of the same type, Fixed contribution 100 on the 12th. Every response
/// against openapi.yaml.
/// </summary>
public sealed class FinancialPlanMatrixAttributionApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private static decimal Amount(JsonElement value) => decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Guid Id(JsonElement plan) => plan.GetProperty("id").GetGuid();

    private static int Version(JsonElement plan) => plan.GetProperty("version").GetInt32();

    private async Task<JsonElement> MatrixAsync(Guid id)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/matrix"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private async Task<JsonElement> RollingAsync(Guid id)
    {
        var body = await ReadAsync(await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/rolling-forecast"), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanExpansion(body);
        return body;
    }

    private async Task<Guid> PlannedAsync(Guid typeId, Guid currencyId, Guid walletId, DateOnly start, decimal amount, bool monthly = true)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start,
            Recurrence = monthly ? new { Frequency = "Monthly", Interval = 1 } : null,
        });
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static object Link(string kind, Guid sourceId) => new { Kind = kind, SourceId = sourceId };

    private static JsonElement Month(JsonElement matrix, string month) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month);

    private static JsonElement Item(JsonElement month, Guid sourceId) =>
        month.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId);

    private static JsonElement EverydayItem(JsonElement month) =>
        month.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "Everyday");

    private sealed record Setup(Guid Usd, Guid WalletId, Guid Salary, Guid Grocery, Guid Fund, Guid FoodType, Guid SalaryType);

    private async Task<Setup> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10000m, AccountingStart, "Основной", currencyId: usd);
        var salaryType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var foodType = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var salary = await PlannedAsync(salaryType, usd, wallet.Id, new DateOnly(2027, 1, 5), 1000m);
        var grocery = await PlannedAsync(foodType, usd, wallet.Id, new DateOnly(2026, 12, 10), 200m);
        var fund = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "100000", CurrencyId = usd, Priority = 0, Strategy = "Fixed",
            Contribution = new { WalletId = wallet.Id, CurrencyId = usd, Day = 12, Amount = "100" },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        return new Setup(usd, wallet.Id, salary, grocery, fund, foodType, salaryType);
    }

    private async Task<JsonElement> PlanAsync(Setup setup, params object[] extra)
    {
        var plan = await ReadAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Зима", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 1, 31), CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        var entries = new List<object>
        {
            Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Grocery), Link("Fund", setup.Fund),
            new { Kind = "Everyday", Name = "Еда", Amount = "500", OperationTypeIds = new[] { setup.FoodType } },
        };
        entries.AddRange(extra);
        return await ReadAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan), Entries = entries,
        }), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Scheduled_expense_inside_the_cap_and_executed_items_are_counted_once()
    {
        var setup = await ArrangeAsync();
        var plan = await PlanAsync(setup);

        // Before any execution: January — income 1 000; assigned «Еда» 500 (the grocery 200 inside it) + contribution 100 = 600.
        var rolling = Month(await RollingAsync(Id(plan)), "2027-01");
        Amount(rolling.GetProperty("assigned")).Should().Be(600m, "not 800: the grocery 200 is inside the 500 cap");
        Amount(rolling.GetProperty("unallocated")).Should().Be(400m);
        var inside = Item(rolling, setup.Grocery).GetProperty("includedIn");
        inside.GetProperty("kind").GetString().Should().Be("Everyday");

        var before = Month(await MatrixAsync(Id(plan)), "2026-12");
        Amount(before.GetProperty("effectiveAssigned")).Should().Be(600m);
        Amount(before.GetProperty("expense").GetProperty("planned")).Should().Be(500m, "the limit of the user, the grocery inside it once");
        var unallocatedBefore = Amount(before.GetProperty("unallocated"));
        unallocatedBefore.Should().Be(-600m, "no salary in December: 0 − 600");

        // The grocery of 10.12 is paid today, and the contribution of 12.12 is executed.
        (await Client.PostAsync($"/api/v1/planned-transactions/{setup.Grocery}/occurrences/2026-12-10/execute", null)).EnsureSuccessStatusCode();
        var due = (await ReadAsync(await Client.GetAsync("/api/v1/reporting/fund-contributions"), HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("fundId").GetGuid() == setup.Fund && i.GetProperty("date").GetString() == "2026-12-12");
        await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{setup.Fund}/contributions/execute", new
        {
            ScheduleId = due.GetProperty("scheduleId").GetGuid(),
            Revision = due.GetProperty("revision").GetInt32(),
            OriginalDate = due.GetProperty("originalDate").GetString(),
            ExecutedAmount = "100",
        }), HttpStatusCode.OK);

        var matrix = await MatrixAsync(Id(plan));
        var december = Month(matrix, "2026-12");
        Amount(december.GetProperty("effectiveAssigned")).Should().Be(600m);
        Amount(december.GetProperty("expense").GetProperty("actual")).Should().Be(200m, "grocery 200 once (not 400)");
        Amount(december.GetProperty("reserve").GetProperty("actual")).Should().Be(100m);
        Amount(december.GetProperty("unallocated")).Should().Be(unallocatedBefore, "an execution does not free an assignment");

        var food = EverydayItem(december).GetProperty("amounts");
        Amount(food.GetProperty("planned")).Should().Be(500m);
        Amount(food.GetProperty("actual")).Should().Be(200m);
        Amount(food.GetProperty("remaining")).Should().Be(300m);
        var grocery = Item(december, setup.Grocery);
        grocery.GetProperty("includedIn").GetProperty("kind").GetString().Should().Be("Everyday");
        grocery.GetProperty("details").EnumerateArray().Should().ContainSingle(d => d.GetProperty("type").GetString() == "Execution");

        var fund = Item(december, setup.Fund).GetProperty("amounts");
        Amount(fund.GetProperty("planned")).Should().Be(100m);
        Amount(fund.GetProperty("actual")).Should().Be(100m);
        Amount(fund.GetProperty("remaining")).Should().Be(0m);

        Amount(matrix.GetProperty("totals").GetProperty("effectiveAssigned")).Should().Be(1200m, "600 a month, no position twice");
    }

    [Fact]
    public async Task Approved_revision_is_not_rewritten_and_a_deleted_income_keeps_its_direction_from_the_plan_history()
    {
        var setup = await ArrangeAsync();
        var bonus = await PlannedAsync(setup.SalaryType, setup.Usd, setup.WalletId, new DateOnly(2027, 1, 15), 300m, monthly: false);
        var plan = await PlanAsync(setup, Link("PlannedTransaction", bonus));
        // #114: a revision approved before the migration (approve itself is 410) — the stored snapshot is never rewritten.
        var number = await LegacyPlanApproval.ApproveAsync(Fixture.Factory.Services, Id(plan), Fixture.Factory.Clock.GetUtcNow());
        var revision = await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}/revisions/{number}"), HttpStatusCode.OK);
        revision.GetProperty("kind").GetString().Should().Be("Approved");
        FinancialPlanContract.Create().ValidateSavedPlanRevision(revision);
        var approved = Month(revision.GetProperty("expansion"), "2027-01");
        Amount(approved.GetProperty("income")).Should().Be(1300m);
        Amount(approved.GetProperty("assigned")).Should().Be(600m);

        (await Client.DeleteAsync($"/api/v1/planned-transactions/{bonus}")).EnsureSuccessStatusCode();

        Item(Month(await RollingAsync(Id(plan)), "2027-01"), bonus).GetProperty("status").GetString().Should().Be("Unavailable");

        // #115 (ADR-0024 §3): the direction of the deleted source — from the history record of the template that listed it.
        var matrix = await MatrixAsync(Id(plan));
        matrix.TryGetProperty("baseline", out _).Should().BeFalse();
        var january = Month(matrix, "2027-01");
        var row = Item(january, bonus);
        row.GetProperty("direction").GetString().Should().Be("Income", "the history keeps the original meaning, not an expense");
        row.GetProperty("group").GetString().Should().Be("Income");
        row.GetProperty("status").GetString().Should().Be("Unavailable");
        row.GetProperty("amounts").GetProperty("planned").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(january.GetProperty("effectiveAssigned")).Should().Be(600m);
        january.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        matrix.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("sourceId").GetGuid() == bonus)
            .GetProperty("direction").GetString().Should().Be("Income");

        var stored = await ReadAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}/revisions/{number}"), HttpStatusCode.OK);
        var storedJanuary = Month(stored.GetProperty("expansion"), "2027-01");
        Amount(storedJanuary.GetProperty("income")).Should().Be(1300m);
        Item(storedJanuary, bonus).GetProperty("direction").GetString().Should().Be("Income");
    }
}

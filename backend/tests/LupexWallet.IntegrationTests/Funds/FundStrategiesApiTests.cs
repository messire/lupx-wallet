using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// R3 (issue #79, ADR-0020 §4, ADR-0023): fund deadline, priority, strategies Manual/Fixed/Deadline/Surplus, explicit account
/// and contribution day, execution of occurrences (partial, undo, retry, concurrency, cancel/restore of the remainder), audit,
/// distinct progress, the shared projection (GET /reporting/fund-contributions, daily limit) — through the real API with a
/// fixed business date (UTC), contract against openapi.yaml.
/// </summary>
public sealed class FundStrategiesApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2026, 1, 1);
    private static readonly DateOnly Today = new(2027, 1, 15);

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private void SetToday(DateOnly date) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    private async Task<WalletResponse> ArrangeAsync(decimal balance)
    {
        SetToday(Today);
        await AuthenticateAsync();
        return await Client.CreateWalletAsync(balance, AccountingStart, "Основной");
    }

    private static object FundBody(
        WalletResponse wallet, decimal target, string strategy, DateOnly? targetDate = null, int day = 15, decimal? amount = null,
        int priority = 0, string name = "Цель") => new
    {
        Name = name,
        TargetAmount = target.ToString(CultureInfo.InvariantCulture),
        CurrencyId = wallet.CurrencyId,
        TargetDate = targetDate,
        Priority = priority,
        Strategy = strategy,
        Contribution = strategy == "Manual"
            ? null
            : new { WalletId = wallet.Id, CurrencyId = wallet.CurrencyId, Day = day, Amount = amount },
    };

    private async Task<JsonElement> CreateFundAsync(object body)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/funds", body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> FundAsync(Guid id) =>
        await Client.GetFromJsonAsync<JsonElement>($"/api/v1/funds/{id}");

    private async Task<List<JsonElement>> ContributionsAsync(Guid? fundId = null, DateOnly? to = null)
    {
        var url = "/api/v1/reporting/fund-contributions?" + (fundId is { } id ? $"fundId={id}&" : "") + (to is { } t ? $"to={t:yyyy-MM-dd}" : "");
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        FinancialPlanContract.Create().ValidateFundContributions(body);
        return body.GetProperty("items").EnumerateArray().ToList();
    }

    private async Task<List<JsonElement>> ExecutionsAsync(Guid fundId)
    {
        var items = (await Client.GetFromJsonAsync<List<JsonElement>>($"/api/v1/funds/contribution-executions?fundId={fundId}"))!;
        var contract = FinancialPlanContract.Create();
        items.ForEach(contract.ValidateFundContributionExecution);
        return items;
    }

    private static object Key(JsonElement item, decimal? executed = null) => new
    {
        ScheduleId = item.GetProperty("scheduleId").GetGuid(),
        Revision = item.GetProperty("revision").GetInt32(),
        OriginalDate = item.GetProperty("originalDate").GetString(),
        ExecutedAmount = executed?.ToString(CultureInfo.InvariantCulture),
    };

    private Task<HttpResponseMessage> PostAsync(Guid fundId, string action, object body) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/contributions/{action}", body);

    private async Task<JsonElement> ExecuteAsync(Guid fundId, JsonElement item, decimal total)
    {
        var response = await PostAsync(fundId, "execute", Key(item, total));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var execution = await response.Content.ReadFromJsonAsync<JsonElement>();
        FinancialPlanContract.Create().ValidateFundContributionExecution(execution);
        return execution;
    }

    [Fact]
    public async Task Deadline_1200_paid200_reserved400_two_dates_gives_300_each_and_progress_stays_distinct()
    {
        var wallet = await ArrangeAsync(5000m);
        var expense = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");
        var fund = await CreateFundAsync(FundBody(wallet, 1200m, "Deadline", new DateOnly(2027, 2, 28)));
        var fundId = fund.GetProperty("id").GetGuid();
        fund.GetProperty("strategy").GetString().Should().Be("Deadline");
        fund.GetProperty("targetDate").GetString().Should().Be("2027-02-28");
        fund.GetProperty("contribution").GetProperty("accountId").GetGuid().Should().Be(wallet.Id);

        (await Client.SpendAsync(fundId, wallet.Id, expense, 200m, Today)).EnsureSuccessStatusCode();
        await Client.ReserveFundAsync(fundId, wallet.Id, 400m);

        var view = await FundAsync(fundId);
        Amount(view.GetProperty("reserved")).Should().Be(400m);
        Amount(view.GetProperty("spent")).Should().Be(200m, "погашенное не смешивается с резервом");
        Amount(view.GetProperty("covered")).Should().Be(600m, "покрыто = погашено 200 + резерв 400");
        view.GetProperty("nextContribution").GetProperty("date").GetString().Should().Be("2027-01-15");
        Amount(view.GetProperty("nextContribution").GetProperty("amount")).Should().Be(300m);

        var items = await ContributionsAsync(fundId);
        items.Select(i => (i.GetProperty("date").GetString(), Amount(i.GetProperty("required"))))
            .Should().Equal(("2027-01-15", 300m), ("2027-02-15", 300m));
        items.Should().OnlyContain(i => i.GetProperty("coverage").GetString() == "Covered");

        var patch = await Client.PatchAsJsonAsync($"/api/v1/funds/{fundId}", FundBody(wallet, 1200m, "Deadline", new DateOnly(2027, 1, 14)));
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var noDates = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Amount(noDates.GetProperty("scheduleDeficit")).Should().Be(600m, "до срока не осталось дат взноса — дефицит");
        noDates.GetProperty("nextContribution").ValueKind.Should().Be(JsonValueKind.Null);
        (await ContributionsAsync(fundId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Fixed_150_with_400_left_gives_150_150_100_and_manual_plans_are_not_summed()
    {
        var wallet = await ArrangeAsync(5000m);
        var fund = await CreateFundAsync(FundBody(wallet, 400m, "Fixed", amount: 150m));
        var fundId = fund.GetProperty("id").GetGuid();
        var plan = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve-plans",
            new { AccountId = wallet.Id, Amount = "999", Frequency = "Monthly", StartDate = Today });
        plan.StatusCode.Should().Be(HttpStatusCode.Created);

        var items = await ContributionsAsync(fundId, new DateOnly(2027, 6, 30));
        items.Select(i => (i.GetProperty("date").GetString(), Amount(i.GetProperty("required"))))
            .Should().Equal(("2027-01-15", 150m), ("2027-02-15", 150m), ("2027-03-15", 100m));
        items.Should().OnlyContain(i => i.GetProperty("strategy").GetString() == "Fixed", "ручной план при автоматической стратегии не суммируется");
    }

    [Fact]
    public async Task Surplus_300_over_goals_200_and_400_gives_200_then_100_by_priority()
    {
        var wallet = await ArrangeAsync(300m);
        var low = await CreateFundAsync(FundBody(wallet, 400m, "Surplus", priority: 5, name: "Низкий"));
        var high = await CreateFundAsync(FundBody(wallet, 200m, "Surplus", priority: 10, name: "Высокий"));

        var items = (await ContributionsAsync(to: new DateOnly(2027, 1, 31))).Where(i => i.GetProperty("date").GetString() == "2027-01-15").ToList();
        items.Select(i => (i.GetProperty("fundId").GetGuid(), Amount(i.GetProperty("required"))))
            .Should().Equal((high.GetProperty("id").GetGuid(), 200m), (low.GetProperty("id").GetGuid(), 100m));
    }

    [Fact]
    public async Task Partial_100_of_300_leaves_200_retry_does_not_double_undo_returns_300_and_history_is_kept()
    {
        var wallet = await ArrangeAsync(5000m);
        var fund = await CreateFundAsync(FundBody(wallet, 600m, "Deadline", new DateOnly(2027, 2, 28)));
        var fundId = fund.GetProperty("id").GetGuid();
        var first = (await ContributionsAsync(fundId)).First();
        Amount(first.GetProperty("required")).Should().Be(300m);

        var execution = await ExecuteAsync(fundId, first, 100m);
        execution.GetProperty("status").GetString().Should().Be("PartiallyExecuted");
        Amount(execution.GetProperty("outstandingAmount")).Should().Be(200m);
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(100m);

        var retry = await ExecuteAsync(fundId, first, 100m);
        retry.GetProperty("id").GetGuid().Should().Be(execution.GetProperty("id").GetGuid());
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(100m, "повтор того же итога не удваивает резерв");

        var open = (await ContributionsAsync(fundId)).First();
        open.GetProperty("occurrenceStatus").GetString().Should().Be("PartiallyExecuted");
        Amount(open.GetProperty("required")).Should().Be(200m);
        Amount(open.GetProperty("executed")).Should().Be(100m);

        var undo = await ExecuteAsync(fundId, first, 0m);
        undo.GetProperty("id").GetGuid().Should().Be(execution.GetProperty("id").GetGuid(), "запись исполнения сохраняется");
        Amount(undo.GetProperty("outstandingAmount")).Should().Be(300m);
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(0m);

        await ExecuteAsync(fundId, first, 100m);
        var cancel = await PostAsync(fundId, "cancel-remainder", Key(first));
        cancel.StatusCode.Should().Be(HttpStatusCode.OK, await cancel.Content.ReadAsStringAsync());
        (await cancel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString().Should().Be("RemainderCancelled");
        (await ContributionsAsync(fundId)).Should().NotContain(i => i.GetProperty("originalDate").GetString() == "2027-01-15");
        (await PostAsync(fundId, "cancel-remainder", Key(first))).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var restore = await PostAsync(fundId, "restore-remainder", Key(first));
        restore.StatusCode.Should().Be(HttpStatusCode.OK, await restore.Content.ReadAsStringAsync());
        Amount((await restore.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outstandingAmount")).Should().Be(200m);

        (await ExecutionsAsync(fundId)).Should().ContainSingle().Which.GetProperty("id").GetGuid()
            .Should().Be(execution.GetProperty("id").GetGuid());

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=Fund&entityId={fundId}&limit=100");
        audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString())
            .Should().Contain(["ContributionExecuted", "ContributionRemainderCancelled", "ContributionRemainderRestored"]);
    }

    [Fact]
    public async Task Concurrent_executions_of_the_same_total_reserve_once()
    {
        var wallet = await ArrangeAsync(5000m);
        var fund = await CreateFundAsync(FundBody(wallet, 600m, "Deadline", new DateOnly(2027, 2, 28)));
        var fundId = fund.GetProperty("id").GetGuid();
        var first = (await ContributionsAsync(fundId)).First();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostAsync(fundId, "execute", Key(first, 300m))));
        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.OK || s == HttpStatusCode.Conflict);
        responses.Should().Contain(r => r.StatusCode == HttpStatusCode.OK);
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(300m);
        (await ExecutionsAsync(fundId)).Should().ContainSingle();
    }

    [Fact]
    public async Task Execution_rules_insufficient_funds_future_date_and_over_planned_are_rejected()
    {
        var wallet = await ArrangeAsync(250m);
        var fund = await CreateFundAsync(FundBody(wallet, 600m, "Deadline", new DateOnly(2027, 2, 28)));
        var fundId = fund.GetProperty("id").GetGuid();
        var items = await ContributionsAsync(fundId);
        items[0].GetProperty("coverage").GetString().Should().Be("PartiallyCovered", "свободно 250 из 300");
        Amount(items[0].GetProperty("shortfall")).Should().Be(50m);

        (await PostAsync(fundId, "execute", Key(items[0], 300m))).StatusCode.Should().Be(HttpStatusCode.Conflict, "не хватает свободных денег");
        (await PostAsync(fundId, "execute", Key(items[0], 301m))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "больше запланированного");
        (await PostAsync(fundId, "execute", Key(items[1], 100m))).StatusCode.Should().Be(HttpStatusCode.Conflict, "будущая дата");
        (await PostAsync(fundId, "execute", new { ScheduleId = Guid.NewGuid(), Revision = 1, OriginalDate = "2027-01-15", ExecutedAmount = "1" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        await ExecuteAsync(fundId, items[0], 250m);
    }

    [Fact]
    public async Task Occurrence_executed_under_an_earlier_revision_is_not_executed_again_after_a_schedule_change()
    {
        var wallet = await ArrangeAsync(5000m);
        var fund = await CreateFundAsync(FundBody(wallet, 1000m, "Manual"));
        var fundId = fund.GetProperty("id").GetGuid();
        var created = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve-plans",
            new { AccountId = wallet.Id, Amount = "100", Frequency = "Monthly", StartDate = Today });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var planId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var first = (await ContributionsAsync(fundId)).First(i => i.GetProperty("originalDate").GetString() == "2027-01-15");
        await ExecuteAsync(fundId, first, 100m);

        // The frequency changes on the same day (Monthly → Once): the new revision also has January 15.
        var updated = await Client.PatchAsJsonAsync($"/api/v1/funds/{fundId}/reserve-plans/{planId}",
            new { AccountId = wallet.Id, Amount = "100", Frequency = "Once", StartDate = Today });
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());

        var again = await PostAsync(fundId, "execute", new
        {
            ScheduleId = planId,
            Revision = first.GetProperty("revision").GetInt32() + 1,
            OriginalDate = "2027-01-15",
            ExecutedAmount = "100",
        });
        again.StatusCode.Should().BeOneOf(HttpStatusCode.Conflict, HttpStatusCode.NotFound);
        (await ExecutionsAsync(fundId)).Should().ContainSingle("the January 15 contribution is recorded once");
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(100m);
    }

    [Fact]
    public async Task Validation_of_planning_fields_returns_400()
    {
        var wallet = await ArrangeAsync(1000m);
        foreach (var body in new[]
                 {
                     FundBody(wallet, 100m, "Deadline"),
                     FundBody(wallet, 100m, "Fixed"),
                     FundBody(wallet, 100m, "Weekly"),
                     FundBody(wallet, 100m, "Fixed", amount: 10m, day: 32),
                     FundBody(wallet, 100m, "Manual", priority: 101),
                 })
        {
            var response = await Client.PostAsJsonAsync("/api/v1/funds", body);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        }

        var noAccount = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Цель", TargetAmount = "100", CurrencyId = wallet.CurrencyId, Strategy = "Surplus",
            Contribution = new { WalletId = wallet.Id, CurrencyId = Guid.NewGuid(), Day = 1 },
        });
        noAccount.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Spending_release_and_restore_after_an_executed_contribution_keep_the_execution()
    {
        var wallet = await ArrangeAsync(5000m);
        var expense = await Client.CreateOperationTypeIdAsync("Expense", "Покупка");
        var fund = await CreateFundAsync(FundBody(wallet, 600m, "Deadline", new DateOnly(2027, 2, 28)));
        var fundId = fund.GetProperty("id").GetGuid();
        var first = (await ContributionsAsync(fundId)).First();
        var execution = await ExecuteAsync(fundId, first, 300m);

        var spent = await (await Client.SpendAsync(fundId, wallet.Id, expense, 200m, Today)).ReadAsync<FundResponse>();
        spent.Reserved.Value().Should().Be(100m);
        spent.Spent.Value().Should().Be(200m);
        (await Client.DeleteAsync($"/api/v1/operations/{spent.Spendings.Single().OperationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Amount((await FundAsync(fundId)).GetProperty("reserved")).Should().Be(300m, "удалённый расход возвращает резерв");

        var executions = await ExecutionsAsync(fundId);
        executions.Should().ContainSingle();
        executions[0].GetProperty("id").GetGuid().Should().Be(execution.GetProperty("id").GetGuid());
        Amount(executions[0].GetProperty("executedAmount")).Should().Be(300m, "расход не переписывает историю исполнения");
        executions[0].GetProperty("status").GetString().Should().Be("Executed");
    }

    [Fact]
    public async Task A_planned_contribution_lowers_the_daily_limit_without_touching_actual_money()
    {
        var wallet = await ArrangeAsync(1700m);
        var before = await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/daily-finance");
        await CreateFundAsync(FundBody(wallet, 300m, "Fixed", amount: 300m, day: 20));
        var after = await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/daily-finance");

        Amount(after.GetProperty("dailyLimit").GetProperty("amount"))
            .Should().BeLessThan(Amount(before.GetProperty("dailyLimit").GetProperty("amount")));
        Amount(after.GetProperty("balances").GetProperty("total")).Should().Be(1700m, "взнос не списывает деньги");
    }
}

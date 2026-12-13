using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Release blocker #97 (ADR-0020 §2, ADR-0023 §2–§3, §6): сверка legacy-взносов через реальный API — начальный резерв
/// 100 на дату перехода, два плана по 100 на одном счёте: первый сверен на 100 — второй те же 100 зачесть не может;
/// частичные сверки, отмена (0), повтор и параллельная сверка двух планов не превышают начальный резерв и не создают
/// аллокацию; cutoff 15.12 не сверен — 16-го смена начала плана или стратегии фонда проходит (200), а взнос 15.12 остаётся
/// «требует сверки» по ключу ревизии 1 и сверяется/исполняется/отменяется по нему (ADR-0023 §6, решение владельца
/// 2026-12-13); пометка снимается только сверкой. Legacy-состояние, которое
/// создаёт только миграция R3, ставится SQL-ом (tracking_start, reconcile_on_tracking_start, initial_amount).
/// </summary>
public sealed class FundReconciliationIntegrityApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2026, 1, 1);
    private static readonly DateOnly Cutoff = new(2026, 12, 15);

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private void SetToday(DateOnly date) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    private sealed record Legacy(WalletResponse Wallet, Guid FundId, Guid FirstPlanId, Guid SecondPlanId);

    /// <summary>A Manual fund with 100 reserved before the cutoff and two monthly plans of 100 on the 15th, made legacy.</summary>
    private async Task<Legacy> ArrangeLegacyAsync(decimal initialReserve = 100m)
    {
        SetToday(Cutoff);
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(5000m, AccountingStart, "Основной");
        var fund = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "1000", CurrencyId = wallet.CurrencyId, Priority = 0, Strategy = "Manual",
        });
        fund.StatusCode.Should().Be(HttpStatusCode.Created, await fund.Content.ReadAsStringAsync());
        var fundId = (await fund.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var reserve = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve",
            new { AccountId = wallet.Id, Amount = initialReserve.ToString(CultureInfo.InvariantCulture) });
        reserve.StatusCode.Should().Be(HttpStatusCode.OK, await reserve.Content.ReadAsStringAsync());

        var first = await CreatePlanAsync(fundId, wallet.Id);
        var second = await CreatePlanAsync(fundId, wallet.Id);

        await using var connection = await Fixture.OpenConnectionAsync();
        await ExecAsync(connection,
            """
            UPDATE funds.fund_reserve_plans
            SET tracking_start = @cutoff, effective_from = @cutoff, reconcile_on_tracking_start = true
            WHERE fund_id = @fund;
            UPDATE funds.fund_allocations SET initial_amount = amount WHERE fund_id = @fund;
            """,
            ("cutoff", Cutoff), ("fund", fundId));

        SetToday(Cutoff.AddDays(1));
        return new Legacy(wallet, fundId, first, second);
    }

    private async Task<Guid> CreatePlanAsync(Guid fundId, Guid accountId, string start = "2026-11-15")
    {
        var response = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve-plans",
            new { AccountId = accountId, Amount = "100", Frequency = "Monthly", StartDate = start });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static object Key(Guid planId, decimal executed, int revision = 1) => new
    {
        ScheduleId = planId,
        Revision = revision,
        OriginalDate = Cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ExecutedAmount = executed.ToString(CultureInfo.InvariantCulture),
    };

    private Task<HttpResponseMessage> PostAsync(Guid fundId, string action, object body) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/contributions/{action}", body);

    private async Task<JsonElement> ReconcileAsync(Guid fundId, Guid planId, decimal total)
    {
        var response = await PostAsync(fundId, "reconcile", Key(planId, total));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var execution = await response.Content.ReadFromJsonAsync<JsonElement>();
        FinancialPlanContract.Create().ValidateFundContributionExecution(execution);
        return execution;
    }

    private async Task<List<JsonElement>> ExecutionsAsync(Guid fundId)
    {
        var items = (await Client.GetFromJsonAsync<List<JsonElement>>($"/api/v1/funds/contribution-executions?fundId={fundId}"))!;
        var contract = FinancialPlanContract.Create();
        items.ForEach(contract.ValidateFundContributionExecution);
        return items;
    }

    private async Task<decimal> ReservedAsync(Guid fundId) =>
        Amount((await Client.GetFromJsonAsync<JsonElement>($"/api/v1/funds/{fundId}")).GetProperty("reserved"));

    private async Task<List<JsonElement>> ContributionsAsync(Guid fundId)
    {
        var body = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/reporting/fund-contributions?fundId={fundId}&to=2026-12-31");
        FinancialPlanContract.Create().ValidateFundContributions(body);
        return body.GetProperty("items").EnumerateArray().ToList();
    }

    private Task<HttpResponseMessage> PatchPlanAsync(Legacy legacy, Guid planId, string start) =>
        Client.PatchAsJsonAsync($"/api/v1/funds/{legacy.FundId}/reserve-plans/{planId}",
            new { AccountId = legacy.Wallet.Id, Amount = "100", Frequency = "Monthly", StartDate = start });

    [Fact]
    public async Task Initial_reserve_100_two_plans_of_100_the_second_cannot_reconcile_the_same_100()
    {
        var legacy = await ArrangeLegacyAsync();
        (await ContributionsAsync(legacy.FundId)).Count(i => i.GetProperty("needsReconciliation").GetBoolean()).Should().Be(2);

        await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 100m);
        var second = await PostAsync(legacy.FundId, "reconcile", Key(legacy.SecondPlanId, 100m));

        second.StatusCode.Should().Be(HttpStatusCode.Conflict, await second.Content.ReadAsStringAsync());
        (await second.Content.ReadAsStringAsync()).Should().Contain("начального резерва");
        (await ReservedAsync(legacy.FundId)).Should().Be(100m, "a reconciliation creates no allocation");
        (await ExecutionsAsync(legacy.FundId)).Should().ContainSingle();

        // The second confirms it was not executed — a regular expected occurrence of 100, no longer «needs reconciliation».
        var notExecuted = await ReconcileAsync(legacy.FundId, legacy.SecondPlanId, 0m);
        notExecuted.GetProperty("status").GetString().Should().Be("Planned");
        (await ContributionsAsync(legacy.FundId)).Should().OnlyContain(i => !i.GetProperty("needsReconciliation").GetBoolean());
    }

    [Fact]
    public async Task Partial_reconciliations_cancel_and_retry_stay_within_the_initial_reserve()
    {
        var legacy = await ArrangeLegacyAsync();

        var first = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 60m);
        Amount(first.GetProperty("reconciledAmount")).Should().Be(60m);
        Amount(first.GetProperty("outstandingAmount")).Should().Be(40m);
        (await PostAsync(legacy.FundId, "reconcile", Key(legacy.SecondPlanId, 41m))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        await ReconcileAsync(legacy.FundId, legacy.SecondPlanId, 40m);

        // Retry of the same total — the same record, no new audit entry.
        var retry = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 60m);
        retry.GetProperty("id").GetGuid().Should().Be(first.GetProperty("id").GetGuid());

        // Cancel (0) of the first frees its 60 for the second (40 → 100).
        await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 0m);
        await ReconcileAsync(legacy.FundId, legacy.SecondPlanId, 100m);

        (await ExecutionsAsync(legacy.FundId)).Should().HaveCount(2);
        (await ReservedAsync(legacy.FundId)).Should().Be(100m);

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=Fund&entityId={legacy.FundId}&limit=100");
        audit.GetProperty("data").EnumerateArray().Count(e => e.GetProperty("action").GetString() == "ContributionReconciled")
            .Should().Be(4, "60, 40, 0 and 100 — the retry wrote nothing");
    }

    [Fact]
    public async Task Concurrent_reconciliations_of_two_plans_never_attribute_more_than_the_initial_reserve()
    {
        var legacy = await ArrangeLegacyAsync();

        var responses = await Task.WhenAll(
            PostAsync(legacy.FundId, "reconcile", Key(legacy.FirstPlanId, 100m)),
            PostAsync(legacy.FundId, "reconcile", Key(legacy.SecondPlanId, 100m)),
            PostAsync(legacy.FundId, "reconcile", Key(legacy.FirstPlanId, 100m)));

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.OK || s == HttpStatusCode.Conflict);
        var executions = await ExecutionsAsync(legacy.FundId);
        executions.Sum(e => Amount(e.GetProperty("reconciledAmount"))).Should().BeLessThanOrEqualTo(100m);
        executions.Select(e => e.GetProperty("scheduleId").GetGuid()).Should().OnlyHaveUniqueItems();
        (await ReservedAsync(legacy.FundId)).Should().Be(100m);
    }

    [Fact]
    public async Task A_reserve_after_the_cutoff_is_not_attributable_and_a_release_does_not_shrink_the_initial_fact()
    {
        var legacy = await ArrangeLegacyAsync();
        var reserve = await Client.PostAsJsonAsync($"/api/v1/funds/{legacy.FundId}/reserve", new { AccountId = legacy.Wallet.Id, Amount = "300" });
        reserve.StatusCode.Should().Be(HttpStatusCode.OK);

        await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 100m);
        (await PostAsync(legacy.FundId, "reconcile", Key(legacy.SecondPlanId, 1m))).StatusCode.Should().Be(HttpStatusCode.Conflict,
            "the 300 reserved after the cutoff is not the initial fact");

        var release = await Client.PostAsJsonAsync($"/api/v1/funds/{legacy.FundId}/release", new { AccountId = legacy.Wallet.Id, Amount = "400" });
        release.StatusCode.Should().Be(HttpStatusCode.OK);
        var correction = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 100m);
        Amount(correction.GetProperty("reconciledAmount")).Should().Be(100m);
        (await ReservedAsync(legacy.FundId)).Should().Be(0m);
    }

    private Task<HttpResponseMessage> SwitchToFixedAsync(Legacy legacy) =>
        Client.PatchAsJsonAsync($"/api/v1/funds/{legacy.FundId}", new
        {
            Name = "Отпуск", TargetAmount = "1000", CurrencyId = legacy.Wallet.CurrencyId, Priority = 0, Strategy = "Fixed",
            Contribution = new { WalletId = legacy.Wallet.Id, CurrencyId = legacy.Wallet.CurrencyId, Day = 20, Amount = "50" },
        });

    private static JsonElement CutoffItem(IEnumerable<JsonElement> items, Guid planId) =>
        items.Should().ContainSingle(i => i.GetProperty("scheduleId").GetGuid() == planId
                                          && i.GetProperty("originalDate").GetString() == "2026-12-15").Subject;

    private async Task<HttpResponseMessage> ExpectOkAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return response;
    }

    [Fact]
    public async Task Cutoff_15th_not_reconciled_start_changed_on_the_16th_is_200_and_the_15th_is_reconciled_by_revision_1()
    {
        var legacy = await ArrangeLegacyAsync();

        var changed = await ExpectOkAsync(PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16"));
        (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt32().Should().Be(2);

        var kept = CutoffItem(await ContributionsAsync(legacy.FundId), legacy.FirstPlanId);
        (kept.GetProperty("revision").GetInt32(), kept.GetProperty("needsReconciliation").GetBoolean(),
                kept.GetProperty("occurrenceStatus").GetString(), Amount(kept.GetProperty("required")))
            .Should().Be((1, true, "NeedsReconciliation", 100m));
        var record = (await ExecutionsAsync(legacy.FundId)).Should().ContainSingle().Subject;
        (record.GetProperty("revision").GetInt32(), record.GetProperty("status").GetString())
            .Should().Be((1, "NeedsReconciliation"));

        // The old key is not executed before the reconciliation; a key of another earlier revision is not opened.
        var executed = await PostAsync(legacy.FundId, "execute", Key(legacy.FirstPlanId, 100m));
        executed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await executed.Content.ReadAsStringAsync()).Should().Contain("требует сверки");
        SetToday(Cutoff.AddDays(2));
        await ExpectOkAsync(PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-17"));
        var stale = await PostAsync(legacy.FundId, "execute", new
        {
            ScheduleId = legacy.FirstPlanId, Revision = 2, OriginalDate = "2026-12-16", ExecutedAmount = "100",
        });
        stale.StatusCode.Should().Be(HttpStatusCode.NotFound, await stale.Content.ReadAsStringAsync());

        var reconciled = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 100m);
        (reconciled.GetProperty("id").GetGuid(), reconciled.GetProperty("revision").GetInt32(), reconciled.GetProperty("status").GetString())
            .Should().Be((record.GetProperty("id").GetGuid(), 1, "Executed"));
        var after = await ContributionsAsync(legacy.FundId);
        after.Should().NotContain(i => i.GetProperty("scheduleId").GetGuid() == legacy.FirstPlanId
                                       && i.GetProperty("originalDate").GetString() == "2026-12-15");
        after.Where(i => i.GetProperty("scheduleId").GetGuid() == legacy.FirstPlanId)
            .Should().OnlyContain(i => !i.GetProperty("needsReconciliation").GetBoolean());
        (await ReservedAsync(legacy.FundId)).Should().Be(100m, "a reconciliation creates no allocation");

        // The second plan is untouched: its cutoff still needs reconciliation as a regular occurrence of revision 1.
        CutoffItem(after, legacy.SecondPlanId).GetProperty("needsReconciliation").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Kept_cutoff_reconciled_in_part_the_mark_is_removed_and_the_remainder_is_executed_by_the_old_key()
    {
        var legacy = await ArrangeLegacyAsync();
        await ExpectOkAsync(PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16"));

        var partial = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 60m);
        (partial.GetProperty("status").GetString(), Amount(partial.GetProperty("outstandingAmount")))
            .Should().Be(("PartiallyExecuted", 40m));
        var item = CutoffItem(await ContributionsAsync(legacy.FundId), legacy.FirstPlanId);
        (item.GetProperty("needsReconciliation").GetBoolean(), item.GetProperty("occurrenceStatus").GetString(), Amount(item.GetProperty("required")))
            .Should().Be((false, "PartiallyExecuted", 40m));

        var executed = await ExpectOkAsync(PostAsync(legacy.FundId, "execute", Key(legacy.FirstPlanId, 100m)));
        (await executed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString().Should().Be("Executed");
        (await ReservedAsync(legacy.FundId)).Should().Be(140m, "only the remainder 40 is a new reserve");
    }

    [Fact]
    public async Task Kept_cutoff_remainder_cancelled_by_the_old_key_leaves_the_schedule()
    {
        var legacy = await ArrangeLegacyAsync();
        await ExpectOkAsync(PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16"));

        var cancelled = await ExpectOkAsync(PostAsync(legacy.FundId, "cancel-remainder", Key(legacy.FirstPlanId, 0m)));
        var record = await cancelled.Content.ReadFromJsonAsync<JsonElement>();
        (record.GetProperty("revision").GetInt32(), record.GetProperty("status").GetString()).Should().Be((1, "RemainderCancelled"));
        (await ContributionsAsync(legacy.FundId)).Should().NotContain(i =>
            i.GetProperty("scheduleId").GetGuid() == legacy.FirstPlanId && i.GetProperty("originalDate").GetString() == "2026-12-15");
        (await ReservedAsync(legacy.FundId)).Should().Be(100m);
    }

    [Fact]
    public async Task Switch_to_an_automatic_strategy_is_200_and_the_unreconciled_cutoffs_stay_reconcilable()
    {
        var legacy = await ArrangeLegacyAsync();
        var partly = await ReconcileAsync(legacy.FundId, legacy.SecondPlanId, 30m);

        await ExpectOkAsync(SwitchToFixedAsync(legacy));

        var items = await ContributionsAsync(legacy.FundId);
        var first = CutoffItem(items, legacy.FirstPlanId);
        (first.GetProperty("revision").GetInt32(), first.GetProperty("needsReconciliation").GetBoolean()).Should().Be((1, true));
        var second = CutoffItem(items, legacy.SecondPlanId);
        (second.GetProperty("needsReconciliation").GetBoolean(), Amount(second.GetProperty("required"))).Should().Be((false, 70m));

        await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 70m);
        (await ContributionsAsync(legacy.FundId)).Should().OnlyContain(i => !i.GetProperty("needsReconciliation").GetBoolean());
        var executions = await ExecutionsAsync(legacy.FundId);
        executions.Should().HaveCount(2);
        executions.Single(e => e.GetProperty("scheduleId").GetGuid() == legacy.SecondPlanId).GetProperty("id").GetGuid()
            .Should().Be(partly.GetProperty("id").GetGuid());
        (await ReservedAsync(legacy.FundId)).Should().Be(100m);
    }
}

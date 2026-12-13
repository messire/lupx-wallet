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
/// аллокацию; cutoff 15.12 не сверен — 16-го смена начала плана или стратегии фонда отклоняется 409 «Сначала сверьте взнос
/// от 15.12.2026.», после сверки разрешена, а исходная запись (id, ключ ревизии 1) сохраняется. Legacy-состояние, которое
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

    [Fact]
    public async Task Cutoff_not_reconciled_a_change_of_the_start_is_409_until_reconciled_and_the_old_key_is_kept()
    {
        var legacy = await ArrangeLegacyAsync();

        var rejected = await PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16");
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Сначала сверьте взнос от 15.12.2026.");

        var automatic = await Client.PatchAsJsonAsync($"/api/v1/funds/{legacy.FundId}", new
        {
            Name = "Отпуск", TargetAmount = "1000", CurrencyId = legacy.Wallet.CurrencyId, Priority = 0, Strategy = "Fixed",
            Contribution = new { WalletId = legacy.Wallet.Id, CurrencyId = legacy.Wallet.CurrencyId, Day = 16, Amount = "50" },
        });
        automatic.StatusCode.Should().Be(HttpStatusCode.Conflict, "an automatic strategy would suspend the unreconciled cutoff");

        // Partly reconciled — still 409 until the remainder is cancelled.
        var record = await ReconcileAsync(legacy.FundId, legacy.FirstPlanId, 60m);
        var partly = await PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16");
        partly.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await partly.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Сначала исполните или отмените остаток взноса от 15.12.2026.");

        (await PostAsync(legacy.FundId, "cancel-remainder", Key(legacy.FirstPlanId, 0m))).StatusCode.Should().Be(HttpStatusCode.OK);
        var changed = await PatchPlanAsync(legacy, legacy.FirstPlanId, "2026-11-16");
        changed.StatusCode.Should().Be(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
        (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt32().Should().Be(2);

        var kept = (await ExecutionsAsync(legacy.FundId)).Single();
        kept.GetProperty("id").GetGuid().Should().Be(record.GetProperty("id").GetGuid());
        (kept.GetProperty("revision").GetInt32(), kept.GetProperty("originalDate").GetString(), kept.GetProperty("status").GetString())
            .Should().Be((1, "2026-12-15", "RemainderCancelled"));

        // The second plan is untouched: its cutoff still needs reconciliation under revision 1.
        (await ContributionsAsync(legacy.FundId)).Should().Contain(i =>
            i.GetProperty("scheduleId").GetGuid() == legacy.SecondPlanId
            && i.GetProperty("revision").GetInt32() == 1
            && i.GetProperty("needsReconciliation").GetBoolean());
    }
}

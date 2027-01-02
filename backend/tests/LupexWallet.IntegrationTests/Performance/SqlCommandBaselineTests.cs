using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using Xunit;
using Xunit.Abstractions;

namespace LupexWallet.IntegrationTests.Performance;

/// <summary>
/// Issue #174, baseline before the architecture refactoring: the number of SQL commands really sent to PostgreSQL by the
/// hot command/query paths, on identical deterministic scenarios. The counts are taken from the Npgsql ActivitySource (as
/// in FinancialPlanApiTests.SqlCommandCount_DoesNotGrowWithPlansAndOperations) and classified by the statement text.
/// Each scenario is first run once on a twin wallet (warm-up: EF models, compiled queries, caches), then measured.
/// The upper bounds are the measured values (staging 61160e4 = v0.21.0, lowered after R1 of #174): a regression fails the
/// test, an improvement is visible in the output (ITestOutputHelper) and the bound is lowered by hand.
/// World: EUR (primary), USD→EUR 0.8, GBP→EUR 1.25; wallet with EUR 100 / USD 100 / GBP 100, fund EUR reserve 30 on the
/// EUR account, fund USD reserve 20 on the USD account; an expense of 250 EUR touches all three accounts
/// (100 EUR + 80 EUR from USD + 70 EUR from GBP).
/// </summary>
public sealed class SqlCommandBaselineTests(ApiTestFixture fixture, ITestOutputHelper output) : IntegrationTestBase(fixture)
{
    private const decimal ExpenseAmount = 250m;

    public sealed record SqlCounts(int Total, int Reads, int Writes, int RateQueries, int Locks, IReadOnlyList<string> Statements)
    {
        public override string ToString() =>
            $"total={Total} reads={Reads} writes={Writes} rateQueries={RateQueries} locks={Locks}";
    }

    private sealed record Arranged(MultiCurrencyWorld World, McWallet Wallet, FundResponse EurFund);

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    private async Task<Arranged> ArrangeWalletAsync(MultiCurrencyWorld world, string name)
    {
        var wallet = await world.CreateWalletAsync(name, (world.Eur, 100m), (world.Usd, 100m), (world.Gbp, 100m));
        var eurFund = await Client.CreateFundAsync(world.Eur, 1000m, name: $"{name} EUR");
        var usdFund = await Client.CreateFundAsync(world.Usd, 1000m, name: $"{name} USD");
        await ReserveAsync(eurFund.Id, wallet.Account(world.Eur).Id, 30m);
        await ReserveAsync(usdFund.Id, wallet.Account(world.Usd).Id, 20m);
        return new Arranged(world, await world.GetWalletAsync(wallet.Id), eurFund);
    }

    private async Task ReserveAsync(Guid fundId, Guid accountId, decimal amount)
    {
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/funds/{fundId}/reserve", new { AccountId = accountId, Amount = amount.ToString(CultureInfo.InvariantCulture) });
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
    }

    private static async Task<SqlCounts> CountAsync(Func<Task> action)
    {
        var statements = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => statements.Enqueue(
                activity.GetTagItem("db.statement") as string ?? activity.DisplayName),
        };
        ActivitySource.AddActivityListener(listener);
        await action();

        var list = statements.ToList();
        static bool IsRead(string sql) => sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
                                          && !sql.Contains("pg_advisory", StringComparison.Ordinal);
        static bool IsLock(string sql) => sql.Contains("pg_advisory", StringComparison.Ordinal);
        static bool IsRate(string sql) => sql.Contains("exchange_rates.", StringComparison.Ordinal)
                                          || sql.Contains("\"exchange_rates\".", StringComparison.Ordinal);
        var locks = list.Count(IsLock);
        var reads = list.Count(IsRead);
        return new SqlCounts(list.Count, reads, list.Count - reads - locks, list.Count(IsRate), locks, list);
    }

    private void Report(string scenario, SqlCounts counts)
    {
        output.WriteLine($"BASELINE {scenario}: {counts}");
        for (var i = 0; i < counts.Statements.Count; i++)
        {
            var sql = counts.Statements[i].ReplaceLineEndings(" ");
            output.WriteLine($"  #{i + 1}: {(sql.Length > 220 ? sql[..220] + "…" : sql)}");
        }
    }

    /// <summary>
    /// Sanity check of the measurement itself: an empty or broken listener (counter = 0) must fail, not pass every upper
    /// bound. The floors are the commands a scenario cannot do without (e.g. S1 writes at least one balance per touched
    /// account and converts USD/GBP at least once); they are far below the measured values on purpose.
    /// </summary>
    private static void AssertMeasured(SqlCounts counts, int minTotal, int minReads, int minWrites, int minRates, int minLocks)
    {
        counts.Total.Should().BeGreaterThan(0, "the Npgsql listener must see the commands of the request");
        counts.Total.Should().BeGreaterThanOrEqualTo(minTotal, "the scenario cannot run with fewer SQL commands");
        counts.Reads.Should().BeGreaterThanOrEqualTo(minReads);
        counts.Writes.Should().BeGreaterThanOrEqualTo(minWrites);
        counts.RateQueries.Should().BeGreaterThanOrEqualTo(minRates);
        counts.Locks.Should().BeGreaterThanOrEqualTo(minLocks);
    }

    private static void AssertNotAbove(SqlCounts counts, int total, int reads, int writes, int rates, int locks)
    {
        counts.Total.Should().BeLessThanOrEqualTo(total, "baseline of v0.21.0 (issue #174); lower the bound when it improves");
        counts.Reads.Should().BeLessThanOrEqualTo(reads);
        counts.Writes.Should().BeLessThanOrEqualTo(writes);
        counts.RateQueries.Should().BeLessThanOrEqualTo(rates);
        counts.Locks.Should().BeLessThanOrEqualTo(locks);
    }

    private async Task<McOperation> PostExpenseAsync(Arranged a) =>
        await MultiCurrencyWorld.ReadAsync<McOperation>(
            await a.World.PostOperationAsync(a.Wallet.Id, a.World.ExpenseTypeId, a.World.Eur, ExpenseAmount), HttpStatusCode.Created);

    private async Task<FundResponse> PostSpendingAsync(Arranged a)
    {
        var response = await Client.SpendAsync(a.EurFund.Id, a.Wallet.Id, a.World.ExpenseTypeId, ExpenseAmount);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<FundResponse>();
    }

    private async Task AssertAllThreeAccountsTouchedAsync(Arranged a, Guid operationId)
    {
        var operation = await MultiCurrencyWorld.ReadAsync<McOperation>(await Client.GetAsync($"/api/v1/operations/{operationId}"), HttpStatusCode.OK);
        operation.Postings.Select(p => p.AccountId).Distinct().Should().HaveCount(3, "the baseline scenario touches all three accounts");
    }

    // ---- S1: POST /operations, an expense spilled over three accounts ----

    [Fact]
    public async Task S1_ExpenseSpilledOverThreeAccounts()
    {
        var world = await WorldAsync();
        await PostExpenseAsync(await ArrangeWalletAsync(world, "Прогрев"));
        var a = await ArrangeWalletAsync(world, "Банк");

        McOperation expense = null!;
        var counts = await CountAsync(async () => expense = await PostExpenseAsync(a));

        Report("S1 POST /operations (spill over 3 accounts)", counts);
        await AssertAllThreeAccountsTouchedAsync(a, expense.Id);
        AssertMeasured(counts, minTotal: 10, minReads: 5, minWrites: 3, minRates: 1, minLocks: 1);
        // v0.21.0 (61160e4): 57 = 38 reads + 14 writes + 5 locks, 2 rate queries.
        // R1 (#174, request-scoped rate memo): 56 = 37 + 14 + 5, 2 rate queries (the primary currency is read once).
        AssertNotAbove(counts, total: 56, reads: 37, writes: 14, rates: 2, locks: 5);
    }

    // ---- S2: POST /funds/{id}/spendings, spilled over three accounts ----

    [Fact]
    public async Task S2_FundSpendingSpilledOverThreeAccounts()
    {
        var world = await WorldAsync();
        await PostSpendingAsync(await ArrangeWalletAsync(world, "Прогрев"));
        var a = await ArrangeWalletAsync(world, "Банк");

        FundResponse fund = null!;
        var counts = await CountAsync(async () => fund = await PostSpendingAsync(a));

        Report("S2 POST /funds/{id}/spendings (spill over 3 accounts)", counts);
        await AssertAllThreeAccountsTouchedAsync(a, fund.Spendings.Single(s => s.WalletId == a.Wallet.Id).OperationId);
        AssertMeasured(counts, minTotal: 10, minReads: 5, minWrites: 4, minRates: 1, minLocks: 1);
        // v0.21.0 (61160e4): 72 = 48 reads + 17 writes + 7 locks, 2 rate queries.
        // R1 (#174): 71 = 47 + 17 + 7, 2 rate queries.
        // #159 GPT_FIX 0201: 72 = 48 + 17 + 7 — one read of the processed payment facts (funds.payment_release_facts; the insert
        // goes in the same save batch).
        AssertNotAbove(counts, total: 72, reads: 48, writes: 17, rates: 2, locks: 7);
    }

    // ---- S3: GET /reporting/daily-finance on the same data ----

    [Fact]
    public async Task S3_DailyFinanceOnTheSameData()
    {
        var world = await WorldAsync();
        var a = await ArrangeWalletAsync(world, "Банк");
        await PostExpenseAsync(a);
        var spending = await ArrangeWalletAsync(world, "Второй");
        await PostSpendingAsync(spending);
        (await Client.GetAsync("/api/v1/reporting/daily-finance")).StatusCode.Should().Be(HttpStatusCode.OK, "warm-up");

        string body = null!;
        var counts = await CountAsync(async () =>
        {
            var response = await Client.GetAsync("/api/v1/reporting/daily-finance");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            body = await response.Content.ReadAsStringAsync();
        });
        AssertDailyFinanceSums(body);

        Report("S3 GET /reporting/daily-finance", counts);
        AssertMeasured(counts, minTotal: 10, minReads: 10, minWrites: 0, minRates: 1, minLocks: 0);
        // v0.21.0 (61160e4): 76 reads, 18 of them rate queries, the primary currency read 14 times.
        // R1 (#174): 57 reads, 12 rate queries, the primary currency read once; the same sums.
        AssertNotAbove(counts, total: 57, reads: 57, writes: 0, rates: 12, locks: 0);
    }

    /// <summary>
    /// S3 result on the fixture (two wallets of EUR 100 + USD 100 (= 80 EUR) + GBP 100 (= 125 EUR) = 305 EUR each, 250 EUR spent
    /// from each): the refactoring must keep these sums exactly, not only the HTTP status.
    /// </summary>
    private static void AssertDailyFinanceSums(string body)
    {
        using var json = System.Text.Json.JsonDocument.Parse(body);
        var root = json.RootElement;
        static decimal Amount(System.Text.Json.JsonElement money) =>
            decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);
        var balances = root.GetProperty("balances");
        var spending = root.GetProperty("spending");
        var actual = new
        {
            Total = Amount(balances.GetProperty("total")),
            Cash = Amount(balances.GetProperty("cash")),
            Reserved = Amount(balances.GetProperty("reserved")),
            Free = Amount(balances.GetProperty("free")),
            Deficit = Amount(balances.GetProperty("deficit")),
            Today = Amount(spending.GetProperty("today")),
            Week = Amount(spending.GetProperty("week")),
            Month = Amount(spending.GetProperty("month")),
            FreeEnd = Amount(root.GetProperty("freeEnd")),
            Available = Amount(root.GetProperty("availableToMonthEnd")),
        };
        actual.Should().BeEquivalentTo(new
        {
            Total = 110m, Cash = 110m, Reserved = 62m, Free = 48m, Deficit = 30m,
            Today = 500m, Week = 500m, Month = 500m, FreeEnd = 48m, Available = 48m,
        });
        balances.GetProperty("totalCoverage").GetProperty("status").GetString().Should().Be("Complete");
        balances.GetProperty("freeCoverage").GetProperty("status").GetString().Should().Be("Complete");
        root.GetProperty("conversion").GetProperty("status").GetString().Should().Be("Native");
    }

    // ---- S4: delete/restore of a linked payment (RestoreLinkedReserve / ReleaseLinkedReserve) ----

    [Fact]
    public async Task S4_DeleteAndRestoreOfALinkedPayment()
    {
        var world = await WorldAsync();
        var warm = await ArrangeWalletAsync(world, "Прогрев");
        var warmOperation = (await PostSpendingAsync(warm)).Spendings.Single().OperationId;
        (await Client.DeleteAsync($"/api/v1/operations/{warmOperation}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.PostAsync($"/api/v1/operations/{warmOperation}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var a = await ArrangeWalletAsync(world, "Банк");
        var operationId = (await PostSpendingAsync(a)).Spendings.Single(s => s.WalletId == a.Wallet.Id).OperationId;
        var reservedBefore = (await Client.GetFundAsync(a.EurFund.Id)).Reserved.Value();

        var delete = await CountAsync(async () =>
            (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent));
        var reservedAfterDelete = (await Client.GetFundAsync(a.EurFund.Id)).Reserved.Value();
        var restore = await CountAsync(async () =>
            (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK));

        Report("S4a DELETE /operations/{id} (RestoreLinkedReserve)", delete);
        Report("S4b POST /operations/{id}/restore (ReleaseLinkedReserve)", restore);
        reservedAfterDelete.Should().BeGreaterThan(reservedBefore, "deleting the linked payment gives the released reserve back");
        AssertMeasured(delete, minTotal: 10, minReads: 5, minWrites: 3, minRates: 0, minLocks: 1);
        AssertMeasured(restore, minTotal: 10, minReads: 5, minWrites: 3, minRates: 0, minLocks: 1);
        // Measured on v0.21.0 (61160e4): delete 59 = 38 reads + 16 writes + 5 locks; restore 62 = 41 + 16 + 5; no rate queries.
        AssertNotAbove(delete, total: 59, reads: 38, writes: 16, rates: 0, locks: 5);
        // #159 GPT_FIX 0201: one read of the processed payment facts each — delete 59 = 38 + 16 + 5 (58 on #159 before the fix),
        // restore 63 = 42 + 16 + 5.
        AssertNotAbove(restore, total: 63, reads: 42, writes: 16, rates: 0, locks: 5);
    }
}

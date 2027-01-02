using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// #159, ADR-0032 §4 and §5 example 3 on PostgreSQL through the API (contract #159/#160, matrix I1–I9; #174 clarifications 1–3):
/// the release of a linked payment by positions (addressed on the paying accounts, then general), the rate of the payment, the
/// manual rate or the rate on the operation date (never the current one), a missing rate refusing the whole write, the exact
/// restore once without the free-funds limit (the deficit is shown), the edit replacing the distribution atomically, a repeated
/// deletion or restore writing nothing, a loan payment over two funds, the race of a general reserve with an expense spill in both
/// lock orders, the spill after both kinds of reserves. General positions are written through ReserveFundCommand (the HTTP form
/// ships with #160/#161). World: USD primary, EUR→USD 1.10 (latest and on the dates of the operations), GBP→USD 1.25 latest only.
/// </summary>
public sealed class PaymentReleaseApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = MultiCurrencyWorld.Today;

    private sealed record WalletView(decimal Balance, decimal Reserved, decimal Free, decimal Deficit, decimal GeneralDeficit);

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        await world.SetLatestRateAsync(world.Gbp, world.Usd, 1.25m);
        await world.SetHistoricalRateAsync(world.Eur, world.Usd, Today.AddDays(-30), 1.10m);
        return world;
    }

    private async Task<Guid> NewFundAsync(Guid currencyId, string name) => (await Client.CreateFundAsync(currencyId, 100000m, name: name)).Id;

    /// <summary>ReserveFundCommand in its own scope (as a request): a general position when <paramref name="accountId"/> is null.</summary>
    private async Task ReserveAsync(Guid fundId, Guid walletId, Guid? accountId, Guid currencyId, decimal amount)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ReserveFundCommand(fundId, accountId, amount, walletId, currencyId));
    }

    private Task<HttpResponseMessage> SpendAsync(
        Guid fundId, Guid walletId, Guid typeId, decimal amount, Guid currencyId, decimal? manualRate = null, object[]? parts = null) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/spendings", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            SpendingDate = Today,
            CurrencyId = currencyId,
            ManualRate = manualRate?.ToString(CultureInfo.InvariantCulture),
            Parts = parts,
        });

    private async Task<Guid> SpendOkAsync(
        Guid fundId, Guid walletId, Guid typeId, decimal amount, Guid currencyId, decimal? manualRate = null, object[]? parts = null)
    {
        var response = await SpendAsync(fundId, walletId, typeId, amount, currencyId, manualRate, parts);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return Guid.Parse((await RowsAsync("SELECT operation_id FROM funds.fund_spendings WHERE fund_id = @f", ("f", fundId))).Single());
    }

    private async Task<HttpResponseMessage> EditAsync(Guid operationId, Guid walletId, Guid typeId, Guid currencyId, decimal amount) =>
        await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            CurrencyId = currencyId,
            Amount = amount,
            OperationDate = Today,
            AdjustmentMode = (string?)null,
        });

    private async Task<WalletView> ViewAsync(Guid walletId)
    {
        using var json = System.Text.Json.JsonDocument.Parse(await Client.GetStringAsync($"/api/v1/funds/wallet-reservations/{walletId}"));
        var root = json.RootElement;
        static decimal Amount(System.Text.Json.JsonElement e) =>
            e.ValueKind == System.Text.Json.JsonValueKind.Null ? 0m : decimal.Parse(e.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);
        return new WalletView(
            Amount(root.GetProperty("balance")), Amount(root.GetProperty("reserved")), Amount(root.GetProperty("free")),
            Amount(root.GetProperty("deficit")),
            root.TryGetProperty("generalDeficit", out var general) ? Amount(general) : 0m);
    }

    private async Task<List<string>> RowsAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount)
                .Select(i => reader.IsDBNull(i) ? "null" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    private Task<List<string>> PositionsAsync(Guid fundId) =>
        RowsAsync("SELECT wallet_id, coalesce(account_id::text, 'general'), currency_id, amount::numeric(20,4) FROM funds.fund_allocations WHERE fund_id = @f ORDER BY wallet_id, account_id NULLS LAST, currency_id", ("f", fundId));

    private Task<List<string>> JournalAsync(Guid fundId) =>
        RowsAsync("SELECT reason, amount::numeric(20,4), currency_id, coalesce(operation_id::text, '-') FROM funds.fund_reserve_entries WHERE fund_id = @f ORDER BY recorded_at, reason", ("f", fundId));

    private Task<List<string>> LinesAsync(Guid fundId) =>
        RowsAsync(
            """
            SELECT allocation_id, source_account_id, source_amount::numeric(20,4), amount::numeric(20,4), coalesce(round(rate, 6)::text, '-'), rate_kind
            FROM funds.fund_linked_releases WHERE fund_id = @f ORDER BY amount DESC, source_account_id
            """, ("f", fundId));

    private async Task<Guid> GeneralPositionAsync(Guid fundId, Guid walletId, Guid currencyId) =>
        Guid.Parse((await RowsAsync(
            "SELECT id FROM funds.fund_allocations WHERE fund_id = @f AND wallet_id = @w AND account_id IS NULL AND currency_id = @c",
            ("f", fundId), ("w", walletId), ("c", currencyId))).Single());

    // ---- I1/I2: §5 example 3 ----

    [Fact]
    public async Task I1_I2_DeleteAfterARateChange_RestoresTheNominalOnce_ShowsTheDeficit_AndTheRestoreUsesTheRateOnTheDate()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 340m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);

        var operation = await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 110m, world.Usd);
        (await PositionsAsync(fund)).Should().ContainSingle().Which.Should().Be($"{wallet.Id}|general|{world.Eur}|200.0000", "110 USD at 1.10 on the date = 100 EUR");

        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.15m);
        (await Client.DeleteAsync($"/api/v1/operations/{operation}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await PositionsAsync(fund)).Should().ContainSingle().Which.Should().Be($"{wallet.Id}|general|{world.Eur}|300.0000", "the nominal comes back exactly, not limited by the free funds");
        var view = await ViewAsync(wallet.Id);
        view.Balance.Should().Be(340m);
        view.GeneralDeficit.Should().Be(5m, "300 EUR at 1.15 = 345 USD against 340 USD");
        view.Free.Should().Be(-5m);
        var journal = await JournalAsync(fund);
        journal.Should().Equal(
            $"Reserve:Manual|300.0000|{world.Eur}|-",
            $"Release:LinkedPayment|-100.0000|{world.Eur}|{operation}",
            $"Reserve:LinkedPaymentDeleted|100.0000|{world.Eur}|{operation}");

        (await Client.DeleteAsync($"/api/v1/operations/{operation}")).IsSuccessStatusCode.Should().BeFalse("already deleted");
        (await JournalAsync(fund)).Should().Equal(journal, "a repeated deletion writes nothing");

        // I2: the restore at the current 1.15 releases by the rate on the operation date (1.10): 100 EUR, not 95.65.
        (await Client.PostAsync($"/api/v1/operations/{operation}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Eur}|200.0000");
        var afterRestore = await JournalAsync(fund);
        afterRestore.Should().HaveCount(4).And.EndWith($"Release:LinkedPayment|-100.0000|{world.Eur}|{operation}");

        (await Client.PostAsync($"/api/v1/operations/{operation}/restore", null)).IsSuccessStatusCode.Should().BeFalse("not deleted");
        (await JournalAsync(fund)).Should().Equal(afterRestore, "a repeated restore is a no-op");
        var position = await GeneralPositionAsync(fund, wallet.Id, world.Eur);
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Usd).Id}|110.0000|100.0000|0.909091|Historical");
    }

    // ---- I3: edit ----

    [Fact]
    public async Task I3_EditDecrease_CancelsAndReleasesAgainInOneTransaction_ThenIncrease()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);
        var operation = await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 110m, world.Usd);

        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 55m)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Eur}|250.0000");
        (await JournalAsync(fund)).Should().EndWith(new[]
        {
            $"Release:LinkedPayment|-50.0000|{world.Eur}|{operation}",
            $"Reserve:LinkedPaymentDeleted|100.0000|{world.Eur}|{operation}",
        }, "the old distribution is cancelled and the new one applied (ordered by reason within the same save)");
        var position = await GeneralPositionAsync(fund, wallet.Id, world.Eur);
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Usd).Id}|55.0000|50.0000|0.909091|Historical");

        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 220m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().ContainSingle().Which.Should().Be($"{wallet.Id}|general|{world.Eur}|100.0000", "220 USD = 200 EUR, planned after the virtual cancellation");
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Usd).Id}|220.0000|200.0000|0.909091|Historical");
    }

    [Fact]
    public async Task I3_EditMovingTheOperationToAnotherWallet_RestoresTheOldWalletAndReleasesInTheNewOne()
    {
        var world = await WorldAsync();
        var first = await world.CreateWalletAsync("Первый", (world.Usd, 1000m));
        var second = await world.CreateWalletAsync("Второй", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Usd, "Отпуск");
        await ReserveAsync(fund, first.Id, null, world.Usd, 300m);
        await ReserveAsync(fund, second.Id, null, world.Usd, 300m);
        var operation = await SpendOkAsync(fund, first.Id, world.ExpenseTypeId, 100m, world.Usd);

        (await EditAsync(operation, second.Id, world.ExpenseTypeId, world.Usd, 40m)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PositionsAsync(fund)).Should().BeEquivalentTo(
            $"{first.Id}|general|{world.Usd}|300.0000",
            $"{second.Id}|general|{world.Usd}|260.0000");
        (await RowsAsync("SELECT wallet_id, amount::numeric(20,4) FROM funds.fund_linked_releases WHERE fund_id = @f ORDER BY amount", ("f", fund)))
            .Should().Equal($"{first.Id}|0.0000", $"{second.Id}|40.0000");
    }

    // ---- I4: U2 through POST /funds/{id}/spendings ----

    [Fact]
    public async Task I4_U2_AddressedThenGeneral_TwoSourceLinesOfOneGeneralPositionMatchOneJournalAmount()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;
        var eurAccount = wallet.Account(world.Eur).Id;
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, usdAccount, world.Usd, 110m);
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 300m);

        var operation = await SpendOkAsync(
            fund, wallet.Id, world.ExpenseTypeId, 300m, world.Eur, parts: [MultiCurrencyWorld.Part(usdAccount, 220m, 200m)]);

        (await PositionsAsync(fund)).Should().BeEquivalentTo(
            $"{wallet.Id}|{usdAccount}|{world.Usd}|0.0000",
            $"{wallet.Id}|general|{world.Eur}|100.0000");
        var general = await GeneralPositionAsync(fund, wallet.Id, world.Eur);
        var addressed = Guid.Parse((await RowsAsync("SELECT id FROM funds.fund_allocations WHERE fund_id = @f AND account_id IS NOT NULL", ("f", fund))).Single());
        (await LinesAsync(fund)).Should().BeEquivalentTo(
            $"{addressed}|{usdAccount}|110.0000|110.0000|-|Same",
            $"{general}|{eurAccount}|100.0000|100.0000|-|Same",
            $"{general}|{usdAccount}|110.0000|100.0000|0.909091|Payment");
        (await RowsAsync(
            "SELECT allocation_id, amount::numeric(20,4), currency_id FROM funds.fund_reserve_entries WHERE operation_id = @o ORDER BY amount",
            ("o", operation))).Should().BeEquivalentTo(
            $"{general}|-200.0000|{world.Eur}",
            $"{addressed}|-110.0000|{world.Usd}");
        (await RowsAsync(
            """
            SELECT l.allocation_id FROM funds.fund_linked_releases l
            WHERE l.operation_id = @o
            GROUP BY l.allocation_id
            HAVING sum(l.amount) <> -(SELECT sum(e.amount) FROM funds.fund_reserve_entries e WHERE e.operation_id = @o AND e.allocation_id = l.allocation_id)
            """, ("o", operation))).Should().BeEmpty("the lines of each position add up to its journal amount");
        (await RowsAsync(
            """
            SELECT a.id FROM funds.fund_allocations a
            WHERE a.fund_id = @f AND a.amount <> (SELECT coalesce(sum(e.amount), 0) FROM funds.fund_reserve_entries e WHERE e.allocation_id = a.id)
            """, ("f", fund))).Should().BeEmpty("every nominal equals the sum of its journal");
    }

    // ---- I5: a missing rate ----

    [Fact]
    public async Task I5_MissingRate_409WithThePairAndTheAmount_NothingIsWritten()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Gbp, "Фунты");
        await ReserveAsync(fund, wallet.Id, null, world.Gbp, 50m);
        var journal = await JournalAsync(fund);

        var response = await SpendAsync(fund, wallet.Id, world.ExpenseTypeId, 100m, world.Usd);

        var problem = await MultiCurrencyWorld.ProblemAsync(response, HttpStatusCode.Conflict);
        problem.Type.Should().EndWith("fund-conflict");
        problem.Detail.Should().Contain("USD→GBP (100 USD)");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Usd).Should().Be(1000m, "the operation rolled back");
        (await RowsAsync("SELECT transaction_id FROM operations.postings WHERE wallet_id = @w", ("w", wallet.Id))).Should().BeEmpty();
        (await JournalAsync(fund)).Should().Equal(journal);
        (await LinesAsync(fund)).Should().BeEmpty();
        (await RowsAsync("SELECT operation_id FROM funds.fund_spendings WHERE fund_id = @f", ("f", fund))).Should().BeEmpty();
    }

    // ---- I6: the manual rate of the spending ----

    [Fact]
    public async Task I6_ManualRate_IsUsedForTheRelease()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 100m));
        var fund = await NewFundAsync(world.Gbp, "Фунты");
        await ReserveAsync(fund, wallet.Id, null, world.Gbp, 50m);

        await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 40m, world.Eur, manualRate: 1.2m);

        var position = await GeneralPositionAsync(fund, wallet.Id, world.Gbp);
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Eur).Id}|40.0000|48.0000|1.200000|Manual");
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Gbp}|2.0000");
    }

    // ---- I7: a loan payment over two funds ----

    [Fact]
    public async Task I7_LoanPayment_ReleasesTheLinkedFundsOldestFirst_OtherFundsAndWalletsUntouched()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var other = await world.CreateWalletAsync("Другой", (world.Usd, 500m));
        var loan = await Client.CreateLoanAsync("Банк", world.Usd, 500m);
        var older = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id, name: "Первый")).Id;
        var newer = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id, name: "Второй")).Id;
        var unrelated = await NewFundAsync(world.Usd, "Другое");
        await ReserveAsync(older, wallet.Id, null, world.Usd, 30m);
        await ReserveAsync(older, other.Id, null, world.Usd, 40m);
        await ReserveAsync(newer, wallet.Id, null, world.Usd, 200m);
        await ReserveAsync(unrelated, wallet.Id, null, world.Usd, 50m);

        (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 150m)).IsSuccessStatusCode.Should().BeTrue();

        (await PositionsAsync(older)).Should().BeEquivalentTo(
            $"{wallet.Id}|general|{world.Usd}|0.0000",
            $"{other.Id}|general|{world.Usd}|40.0000");
        (await PositionsAsync(newer)).Should().Equal($"{wallet.Id}|general|{world.Usd}|80.0000");
        (await PositionsAsync(unrelated)).Should().Equal($"{wallet.Id}|general|{world.Usd}|50.0000");
    }

    // ---- I8: the race of a general reserve with an expense spill ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task I8_GeneralReserveAndExpenseSpill_InEitherLockOrder_TheSpillNeverTakesTheReserve_CoverageAgrees(bool reserveFirst)
    {
        // USD 100 (primary) + EUR 100 at 1.10. A general reserve of 80 EUR and an expense of 150 USD (100 from USD, 50 USD to
        // spill). Reserve first: the spill takes only the 20 EUR left free. Expense first: the spill takes 45.45 EUR and the reserve
        // no longer fits (refused).
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 100m), (world.Eur, 100m));
        var fund = await NewFundAsync(world.Eur, "Общий");

        async Task<bool> Reserve()
        {
            try
            {
                await ReserveAsync(fund, wallet.Id, null, world.Eur, 80m);
                return true;
            }
            catch (FundInsufficientFreeFundsException)
            {
                return false;
            }
        }

        async Task<bool> Expense() =>
            (await world.PostOperationAsync(wallet.Id, world.ExpenseTypeId, world.Usd, 150m)).StatusCode == HttpStatusCode.Created;

        await using var barrier = await Fixture.OpenConnectionAsync();
        await using var barrierTx = await barrier.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@w, 0))", barrier, barrierTx))
        {
            take.Parameters.AddWithValue("w", wallet.Id.ToString());
            await take.ExecuteNonQueryAsync();
        }

        async Task WaitForWaitersAsync(int count)
        {
            await using var probe = await Fixture.OpenConnectionAsync();
            for (var i = 0; i < 200; i++)
            {
                await using var command = new NpgsqlCommand(
                    """
                    SELECT count(*) FROM pg_locks
                    WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                    """, probe);
                if ((long)(await command.ExecuteScalarAsync())! >= count)
                {
                    return;
                }

                await Task.Delay(25);
            }

            throw new TimeoutException($"{count} command(s) did not queue on the wallet lock");
        }

        Task<bool> reserve, expense;
        try
        {
            if (reserveFirst)
            {
                reserve = Task.Run(Reserve);
                await WaitForWaitersAsync(1);
                expense = Task.Run(Expense);
            }
            else
            {
                expense = Task.Run(Expense);
                await WaitForWaitersAsync(1);
                reserve = Task.Run(Reserve);
            }

            await WaitForWaitersAsync(2);
        }
        finally
        {
            await barrierTx.RollbackAsync();
        }

        (await expense).Should().BeTrue("an expense is never refused for reserves: the rest takes account C into the negative");
        (await reserve).Should().Be(reserveFirst, "the reserve written second would not be covered");
        var spill = (await RowsAsync(
            "SELECT p.amount::numeric(20,4) FROM operations.postings p WHERE p.wallet_id = @w AND p.role = 'Spill'",
            ("w", wallet.Id))).Single();
        spill.Should().Be(reserveFirst ? "-20.0000" : "-45.4545", "the spill takes only what the reserve left free");
        var view = await ViewAsync(wallet.Id);
        view.GeneralDeficit.Should().Be(0m, "the coverage agrees with both writes");
        (await PositionsAsync(fund)).Should().Equal(reserveFirst ? [$"{wallet.Id}|general|{world.Eur}|80.0000"] : []);
    }

    // ---- I9: the spill after both kinds of reserves ----

    [Fact]
    public async Task I9_SpillOfAnExpenseAndAfterATransfer_TakesOnlyTheFreeLeftByAddressedAndGeneralReserves_ExplicitPartsPass()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 100m), (world.Eur, 100m), (world.Gbp, 100m));
        var gbpAccount = wallet.Account(world.Gbp).Id;
        var eurAccount = wallet.Account(world.Eur).Id;
        await ReserveAsync(await NewFundAsync(world.Gbp, "Адресный"), wallet.Id, gbpAccount, world.Gbp, 60m);
        await ReserveAsync(await NewFundAsync(world.Eur, "Общий"), wallet.Id, null, world.Eur, 80m);

        // Expense 200 USD: 100 from USD; GBP free 40 (= 50 USD), EUR free 20 (= 22 USD); the rest takes USD into the negative.
        var expense = await world.ExpenseAsync(wallet.Id, world.Usd, 200m);
        expense.Parts.Select(p => (p.AccountId, p.Amount.Value)).Should().BeEquivalentTo(new[] { (gbpAccount, -40m), (eurAccount, -20m) });

        // A transfer of 20 EUR out of the EUR account (a transfer has no spill): the general reserve is now covered by nothing
        // there; the next expense spills nothing from EUR.
        (await world.PostTransferAsync(eurAccount, 0.5m, targetAccountId: wallet.Account(world.Usd).Id, targetAmount: 0.55m))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var next = await world.ExpenseAsync(wallet.Id, world.Usd, 10m);
        next.Parts.Should().BeEmpty("no account has free funds left after both kinds of reserves");

        // Explicit parts (М20) still pass.
        var explicitParts = await world.ExpenseAsync(wallet.Id, world.Usd, 11m, [MultiCurrencyWorld.Part(eurAccount, 10m, 11m)]);
        explicitParts.Parts.Single().Amount.Value.Should().Be(-10m);
    }

    // ---- Repeat by the payment facts as a whole (critic GPT_FIX 0201 of #174) ----

    private async Task<HttpResponseMessage> EditDescriptionAsync(Guid operationId, Guid walletId, Guid typeId, Guid currencyId, decimal amount, string description) =>
        await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            CurrencyId = currencyId,
            Amount = amount,
            OperationDate = Today,
            AdjustmentMode = (string?)null,
            Description = description,
        });

    /// <summary>The repeat of the payment event through the real ReleaseLinkedReserveCommand handler (its own scope and transaction).</summary>
    private async Task<decimal> RepeatPaymentAsync(Guid? fundId, Guid? loanId, Guid operationId, Guid walletId)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var id = new LupexWallet.SharedKernel.OperationId(operationId);
        var fact = (await scope.ServiceProvider.GetRequiredService<LupexWallet.Debts.Application.PaymentFactsReader>().ReadAsync([id], default)).Find(id)!;
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ReleaseLinkedReserveCommand(
            fundId, loanId, new PaymentReleaseContext(id, new LupexWallet.SharedKernel.WalletId(walletId), fact.CurrencyId, fact.OperationDate, fact.Postings)));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(0)]
    public async Task PartlyOrNotReleasedPayment_TopUpAndRateChange_ThenRepeatOrDescriptionEdit_NominalsAndJournalUnchanged(int reserved)
    {
        // 110 USD = 100 EUR paid; the fund holds 30 EUR (or nothing): 30 (or 0) released, the rest of the payment uncovered.
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        if (reserved > 0)
        {
            await ReserveAsync(fund, wallet.Id, null, world.Eur, reserved);
        }

        var operation = await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 110m, world.Usd);
        (await RowsAsync("SELECT is_released FROM funds.payment_release_facts WHERE operation_id = @o", ("o", operation)))
            .Should().Equal(["True"], "the payment is processed even when it released nothing");
        var lines = await LinesAsync(fund);
        lines.Should().HaveCount(reserved > 0 ? 1 : 0);

        // A top-up of the reserve and another rate (on the date and now).
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 100m);
        await world.SetHistoricalRateAsync(world.Eur, world.Usd, Today, 1.25m);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.25m);
        var positions = await PositionsAsync(fund);
        positions.Should().Equal($"{wallet.Id}|general|{world.Eur}|100.0000");
        var journal = await JournalAsync(fund);

        (await RepeatPaymentAsync(fund, null, operation, wallet.Id)).Should().Be(0m, "a repeated payment event");
        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 110m, "Отель")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsync($"/api/v1/operations/{operation}/restore", null)).IsSuccessStatusCode
            .Should().BeFalse("a restore of a live operation is refused at the input");

        (await PositionsAsync(fund)).Should().Equal(positions);
        (await JournalAsync(fund)).Should().Equal(journal);
        (await LinesAsync(fund)).Should().Equal(lines);
    }

    [Fact]
    public async Task LoanPaymentOverTwoFunds30And70_DescriptionEditIsANoOp_DecreaseTo30ReleasesAtMost30()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var loan = await Client.CreateLoanAsync("Банк", world.Usd, 500m);
        var older = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id, name: "Первый")).Id;
        var newer = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id, name: "Второй")).Id;
        await ReserveAsync(older, wallet.Id, null, world.Usd, 30m);
        await ReserveAsync(newer, wallet.Id, null, world.Usd, 70m);
        (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 100m)).IsSuccessStatusCode.Should().BeTrue();
        var operation = Guid.Parse((await RowsAsync("SELECT DISTINCT operation_id FROM funds.fund_linked_releases WHERE fund_id = @f", ("f", older))).Single());
        await ReserveAsync(older, wallet.Id, null, world.Usd, 50m);
        await ReserveAsync(newer, wallet.Id, null, world.Usd, 50m);
        var journals = (await JournalAsync(older)).Concat(await JournalAsync(newer)).ToList();

        (await RepeatPaymentAsync(null, loan.Id, operation, wallet.Id)).Should().Be(0m);
        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 100m, "Платёж")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await JournalAsync(older)).Concat(await JournalAsync(newer)).Should().Equal(journals, "the repeat touches neither fund");
        (await PositionsAsync(older)).Should().Equal($"{wallet.Id}|general|{world.Usd}|50.0000");
        (await PositionsAsync(newer)).Should().Equal($"{wallet.Id}|general|{world.Usd}|50.0000");

        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 30m)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await RowsAsync("SELECT sum(source_amount)::numeric(20,4) FROM funds.fund_linked_releases WHERE operation_id = @o AND amount <> 0", ("o", operation)))
            .Should().Equal(["30.0000"], "the whole payment is planned once over both funds");
        (await PositionsAsync(older)).Should().ContainSingle().Which.Should().Be($"{wallet.Id}|general|{world.Usd}|50.0000", "80 − 30");
        (await PositionsAsync(newer)).Should().ContainSingle().Which.Should().Be($"{wallet.Id}|general|{world.Usd}|120.0000", "its 70 came back");
    }

    [Fact]
    public async Task PaymentThatReleasedNothing_DeleteThenRestore_DistributesOnce_ARepeatedRestoreIsRefused()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Usd, "Отпуск");
        var operation = await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 100m, world.Usd);
        (await Client.DeleteAsync($"/api/v1/operations/{operation}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowsAsync("SELECT is_released FROM funds.payment_release_facts WHERE operation_id = @o", ("o", operation))).Should().Equal(["False"]);
        await ReserveAsync(fund, wallet.Id, null, world.Usd, 40m);

        (await Client.PostAsync($"/api/v1/operations/{operation}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Usd}|0.0000");
        var journal = await JournalAsync(fund);

        (await Client.PostAsync($"/api/v1/operations/{operation}/restore", null)).IsSuccessStatusCode.Should().BeFalse("not deleted");
        (await RepeatPaymentAsync(fund, null, operation, wallet.Id)).Should().Be(0m);
        (await JournalAsync(fund)).Should().Equal(journal);
    }

    // ---- Without a processed-facts row (critic GPT_PASS/GPT_FIX 0201 of #159): the historical fallback ----

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private Task<List<string>> FactRowsAsync(Guid operationId) =>
        RowsAsync("SELECT fingerprint, is_released FROM funds.payment_release_facts WHERE operation_id = @o", ("o", operationId));

    [Fact]
    public async Task Legacy_PartlyReleasedPaymentWithoutAFactsRow_DescriptionEditWritesNothing_AmountEditReleasesOnce()
    {
        // A payment processed before the migration PaymentReleaseLines: 110 USD = 100 EUR paid, the fund held 30 EUR — 30
        // released, the rest uncovered. The state before the migration = the lines and the journal without a facts row.
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 30m);
        var operation = await SpendOkAsync(fund, wallet.Id, world.ExpenseTypeId, 110m, world.Usd);
        await ExecuteAsync("DELETE FROM funds.payment_release_facts WHERE operation_id = @o", ("o", operation));
        (await FactRowsAsync(operation)).Should().BeEmpty();
        var position = await GeneralPositionAsync(fund, wallet.Id, world.Eur);
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Usd).Id}|33.0000|30.0000|0.909091|Historical");

        // The reserve is topped up: the fund could now take the uncovered 70 EUR of the old payment.
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 100m);
        var positions = await PositionsAsync(fund);
        positions.Should().Equal($"{wallet.Id}|general|{world.Eur}|100.0000");
        var journal = await JournalAsync(fund);
        var lines = await LinesAsync(fund);

        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 110m, "Отель")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 110m, "Отель у моря")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PositionsAsync(fund)).Should().Equal(positions, "an edit of the description only releases nothing new");
        (await JournalAsync(fund)).Should().Equal(journal);
        (await LinesAsync(fund)).Should().Equal(lines);
        (await FactRowsAsync(operation)).Should().BeEmpty("nothing is written for a description-only edit");

        // A real amount edit is still processed: the old 30 come back, 55 USD = 50 EUR is planned from 100 + 30 — once.
        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 55m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Eur}|80.0000");
        (await LinesAsync(fund)).Should().Equal($"{position}|{wallet.Account(world.Usd).Id}|55.0000|50.0000|0.909091|Historical");
        var afterEdit = await JournalAsync(fund);
        afterEdit.Should().HaveCount(journal.Count + 2).And.EndWith(new[]
        {
            $"Release:LinkedPayment|-50.0000|{world.Eur}|{operation}",
            $"Reserve:LinkedPaymentDeleted|30.0000|{world.Eur}|{operation}",
        });
        (await FactRowsAsync(operation)).Should().ContainSingle().Which.Should().EndWith("|True", "the edit is processed from now on");

        // The same amount again and another description: nothing new.
        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 55m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 55m, "Снова")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Eur}|80.0000");
        (await JournalAsync(fund)).Should().Equal(afterEdit);
    }

    [Fact]
    public async Task LoanPaymentMadeBeforeAnyFundWasLinked_DescriptionEditWritesNothing_AmountEditReleasesOnce()
    {
        // A loan payment when no fund was linked to the loan: nothing was released and no facts row was written. A fund is
        // linked to the loan later and reserves 200 USD.
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var loan = await Client.CreateLoanAsync("Банк", world.Usd, 500m);
        (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 100m)).IsSuccessStatusCode.Should().BeTrue();
        var operation = Guid.Parse((await RowsAsync("SELECT operation_id FROM debts.loan_payments WHERE loan_id = @l", ("l", loan.Id))).Single());
        (await FactRowsAsync(operation)).Should().BeEmpty("no fund was linked — nothing to process");

        var fund = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id, name: "Позже")).Id;
        await ReserveAsync(fund, wallet.Id, null, world.Usd, 200m);
        var positions = await PositionsAsync(fund);
        var journal = await JournalAsync(fund);

        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 100m, "Платёж")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PositionsAsync(fund)).Should().Equal(positions).And.Equal($"{wallet.Id}|general|{world.Usd}|200.0000");
        (await JournalAsync(fund)).Should().Equal(journal, "a description-only edit never creates a release");
        (await LinesAsync(fund)).Should().BeEmpty();
        (await FactRowsAsync(operation)).Should().BeEmpty();

        // A real amount edit is processed over the funds linked now (ADR-0032 §4: an edit applies the new distribution) — once.
        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 60m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Usd}|140.0000");
        var afterEdit = await JournalAsync(fund);
        afterEdit.Should().Equal(journal.Append($"Release:LinkedPayment|-60.0000|{world.Usd}|{operation}"));

        (await EditAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 60m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await EditDescriptionAsync(operation, wallet.Id, world.ExpenseTypeId, world.Usd, 60m, "Платёж 2")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Usd}|140.0000");
        (await JournalAsync(fund)).Should().Equal(afterEdit);
    }

    // ---- R8 at the API level ----

    [Fact]
    public async Task DeleteOfALoanPayment_WithTheWalletShortOfFreeFunds_RestoresTheWholeNominal()
    {
        // The old R8 scenario (only the free part came back) with the new expected result: ADR-0032 §4 restores exactly once.
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 300m));
        var loan = await Client.CreateLoanAsync("Банк", world.Usd, 500m);
        var fund = (await Fixture.CreateLegacyLoanFundAsync(Client, world.Usd, 1000m, loan.Id)).Id;
        await ReserveAsync(fund, wallet.Id, null, world.Usd, 200m);
        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 150m)).ReadAsync<LoanResponse>();
        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Usd}|50.0000");
        var operation = Guid.Parse((await RowsAsync("SELECT DISTINCT operation_id FROM funds.fund_linked_releases WHERE fund_id = @f", ("f", fund))).Single());
        paid.Id.Should().Be(loan.Id);
        // The wallet spends its money elsewhere: after the deletion it has 300 − 200 = 100 USD for a reserve of 200.
        await world.ExpenseAsync(wallet.Id, world.Usd, 200m);

        (await Client.DeleteAsync($"/api/v1/operations/{operation}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await PositionsAsync(fund)).Should().Equal($"{wallet.Id}|general|{world.Usd}|200.0000");
        (await ViewAsync(wallet.Id)).GeneralDeficit.Should().Be(100m, "formerly only the free part would have come back");
    }
}

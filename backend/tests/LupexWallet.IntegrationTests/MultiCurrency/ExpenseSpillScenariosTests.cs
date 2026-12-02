using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.BalanceHistory;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.MultiCurrency;

/// <summary>
/// Stage 2 end to end through the API: an expense spilled over the accounts of a multi-currency wallet (ADR-0012 §2,
/// М1, М6, М7, М9, М10, М18; ADR-0013 §5). Balances are read back from GET /wallets/{id}, the per-account invariant from
/// the tables. Rates: USD→EUR 0.8, GBP→EUR 1.25 (see <see cref="MultiCurrencyWorld"/>).
/// </summary>
public sealed class ExpenseSpillScenariosTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    [Fact]
    public async Task OwnersExample_Expense150Eur_TakesAllOfEurAndSpills50EurFromUsdAtTheCurrentRate()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 150m);

        expense.AccountId.Should().Be(wallet.Account(world.Eur).Id, "account C is the account of the operation currency");
        var part = expense.Parts.Should().ContainSingle(p => p.AccountId == usdAccount).Subject;
        part.Amount.Value.Should().Be(-62.5m, "50 EUR at EUR→USD 1.25, signed in the account currency");
        part.Amount.CurrencyId.Should().Be(world.Usd);
        part.CoveredAmount.Value.Should().Be(50m);
        part.RateValue.Should().Be(1.25m);
        part.IsManualRate.Should().BeFalse();

        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(0m, "−100 EUR from the EUR account");
        after.Balance(world.Usd).Should().Be(37.5m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after the spill");

        (await Client.DeleteAsync($"/api/v1/operations/{expense.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deleted = await world.GetWalletAsync(wallet.Id);
        deleted.Balance(world.Eur).Should().Be(100m, "deleting the operation returns every part");
        deleted.Balance(world.Usd).Should().Be(100m);

        (await Client.PostAsync($"/api/v1/operations/{expense.Id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await world.GetWalletAsync(wallet.Id);
        restored.Balance(world.Eur).Should().Be(0m, "the stored parts are applied again, not recomputed");
        restored.Balance(world.Usd).Should().Be(37.5m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after delete and restore");
    }

    [Fact]
    public async Task SpilledExpense_CascadesSnapshotsOfEveryTouchedAccount_IsAuditedOnce_AndAnEditRecomputesTheParts()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;
        var date = Today.AddDays(-2);

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 150m, date: date);

        var usdHistory = await Client.GetFromJsonAsync<BalanceSnapshotPageResponse>(
            $"/api/v1/wallets/{wallet.Id}/balance-history?from={date:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&accountId={usdAccount}&limit=100");
        usdHistory!.Data.Select(s => decimal.Parse(s.Balance.Amount, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal(new[] { 37.5m, 37.5m, 37.5m }, "ADR-0013 §8: the account a part was taken from is cascaded too");
        var onDate = await Client.GetFromJsonAsync<WalletBalanceResponse>(
            $"/api/v1/wallets/{wallet.Id}/balance?accountId={wallet.Account(world.Eur).Id}&date={date.AddDays(-1):yyyy-MM-dd}");
        decimal.Parse(onDate!.Balance.Amount, System.Globalization.CultureInfo.InvariantCulture).Should().Be(100m, "before the expense");
        (await Client.GetAuditEntriesAsync("Operation", expense.Id)).Count(e => e.Action == "Created")
            .Should().Be(1, "ADR-0013 §5: the operation with its parts is one audit record");

        var patch = await Client.PatchAsJsonAsync($"/api/v1/operations/{expense.Id}", new
        {
            WalletId = wallet.Id, OperationTypeId = world.ExpenseTypeId, Amount = "120", OperationDate = date, CurrencyId = world.Eur,
        });
        var edited = await ReadAsync<McOperation>(patch, HttpStatusCode.OK);

        edited.Parts.Single(p => p.AccountId == usdAccount).CoveredAmount.Value
            .Should().Be(20m, "К3: recomputed from the current balances without the operation's own effect: 120 − 100 EUR");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(0m);
        after.Balance(world.Usd).Should().Be(75m);
        var usdAfter = await Client.GetFromJsonAsync<BalanceSnapshotPageResponse>(
            $"/api/v1/wallets/{wallet.Id}/balance-history?from={date:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&accountId={usdAccount}&limit=100");
        usdAfter!.Data.Select(s => decimal.Parse(s.Balance.Amount, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal(new[] { 75m, 75m, 75m }, "the edit cascades the account of the part");
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after editing a spilled expense");
    }

    [Fact]
    public async Task Proposal_WithOperationDate_LeavesOutAnAccountStartingLater()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 10m));
        var usdAccount = await world.AddAccountAsync(wallet.Id, world.Usd, 100m, start: Today);

        async Task<List<Guid?>> ProposedAccountsAsync(object request)
        {
            var proposal = await ReadAsync<System.Text.Json.JsonElement>(
                await Client.PostAsJsonAsync("/api/v1/operations/expense-split", request), HttpStatusCode.OK);
            return proposal.GetProperty("parts").EnumerateArray()
                .Select(p => p.GetProperty("accountId").ValueKind == System.Text.Json.JsonValueKind.Null ? (Guid?)null : p.GetProperty("accountId").GetGuid())
                .ToList();
        }

        (await ProposedAccountsAsync(new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "50", OperationDate = Today.AddDays(-1) }))
            .Should().Equal([wallet.Id], "review W3 N4: the USD account starts after the expense date");
        (await ProposedAccountsAsync(new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "50", OperationDate = Today }))
            .Should().Equal([wallet.Id, usdAccount]);
    }

    [Fact]
    public async Task OwnersExample_EditedRate_IsStoredAsManualAndApplied()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;

        var proposal = await ReadAsync<System.Text.Json.JsonElement>(
            await Client.PostAsJsonAsync("/api/v1/operations/expense-split", new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "150" }),
            HttpStatusCode.OK);
        var proposed = proposal.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("accountId").ValueKind != System.Text.Json.JsonValueKind.Null
            && p.GetProperty("accountId").GetGuid() == usdAccount);
        decimal.Parse(proposed.GetProperty("amount").GetProperty("amount").GetString()!, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(-62.5m, "the proposal uses the current rate; signed, in the account currency");

        // М7: the user's bank charged 60 USD for the 50 EUR (rate 1.2 instead of 1.25).
        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 150m, [Part(usdAccount, 60m, 50m)]);

        var part = expense.Parts.Single(p => p.AccountId == usdAccount);
        part.RateValue.Should().Be(1.2m);
        part.IsManualRate.Should().BeTrue();
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(0m);
        after.Balance(world.Usd).Should().Be(40m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after an explicit part");
    }

    [Fact]
    public async Task ExplicitPartAboveTheFreeFunds_IsAccepted_AndTakesTheAccountNegative()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;
        var fund = await Client.CreateFundAsync(world.Eur, 1000m, name: "Отпуск");
        await ReserveAsync(fund.Id, usdAccount, 50m);

        // М20 (К12 = «Разрешить»): free USD is 50 (100 − 50 reserved), the user's bank took 130 USD for 50 EUR (rate 2.6).
        // The limit of free funds (М10) is only for the automatic spill; an explicit part above it is saved.
        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 150m, [Part(usdAccount, 130m, 50m)]);

        var part = expense.Parts.Single(p => p.AccountId == usdAccount);
        part.Amount.Value.Should().Be(-130m);
        part.IsManualRate.Should().BeTrue();
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(0m);
        after.Balance(world.Usd).Should().Be(-30m, "an explicit part may take the account below zero");
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after a part above the free funds");
    }

    [Fact]
    public async Task NotEnoughAnywhere_OtherAccountsAreEmptied_AndTheRestTakesTheOwnAccountNegative()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 300m);

        expense.Parts.Single(p => p.AccountId == wallet.Account(world.Usd).Id).CoveredAmount.Value.Should().Be(80m, "all 100 USD = 80 EUR");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Usd).Should().Be(0m);
        after.Balance(world.Eur).Should().Be(-120m, "М6: 300 − 100 own − 80 spilled goes into the negative on account C");
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task Spill_IsOrderedByFreeFundsConvertedToTheOperationCurrency_NotByTheRawAmount()
    {
        var world = await WorldAsync();
        // 120 USD = 96 EUR, 100 GBP = 125 EUR: by raw amount USD would come first, converted — GBP.
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 0m), (world.Usd, 120m), (world.Gbp, 100m));

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 150m);

        var spilled = expense.Parts.Where(p => p.AccountId != expense.AccountId).ToList();
        spilled.Select(p => p.AccountId).Should().Equal(wallet.Account(world.Gbp).Id, wallet.Account(world.Usd).Id);
        spilled[0].CoveredAmount.Value.Should().Be(125m, "GBP is exhausted first");
        spilled[1].CoveredAmount.Value.Should().Be(25m);
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Gbp).Should().Be(0m);
        after.Balance(world.Usd).Should().Be(88.75m, "25 EUR at 1.25");
        after.Balance(world.Eur).Should().Be(0m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task FundReserves_LimitTheSpillFromOtherAccounts_ButNotTheOwnAccount()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var fund = await Client.CreateFundAsync(world.Eur, 1000m, name: "Отпуск");
        await ReserveAsync(fund.Id, wallet.Account(world.Usd).Id, 50m);
        await ReserveAsync(fund.Id, wallet.Account(world.Eur).Id, 60m);

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 200m);

        expense.Parts.Single(p => p.AccountId == wallet.Account(world.Usd).Id).Amount.Value
            .Should().Be(-50m, "М10, К2 = Б: only the free 50 USD (balance − reserve) of another account");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Usd).Should().Be(50m, "the reserved 50 USD stay");
        after.Balance(world.Eur).Should().Be(-60m, "account C spends its whole positive balance (ADR-0012 §2 п.1), 200 − 100 − 40");
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task ArchivedAccounts_DoNotSpill_ExplicitPartFromThemIsRejected_AndAnOperationInTheirCurrencyUnarchives()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 0m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;
        (await world.ArchiveAccountAsync(wallet.Id, usdAccount)).StatusCode.Should().Be(HttpStatusCode.OK);

        var explicitPart = await world.PostOperationAsync(wallet.Id, world.ExpenseTypeId, world.Eur, 50m, [Part(usdAccount, 62.5m, 50m)]);
        (await ProblemAsync(explicitPart, HttpStatusCode.BadRequest)).Type.Should().EndWith("/invalid-parts");

        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 50m);

        expense.Parts.Should().NotContain(p => p.AccountId == usdAccount, "К10/М18: archived accounts are not in the spill queue");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(-50m);
        after.Account(world.Usd).Should().Match<McAccount>(a => a.IsArchived && a.CurrentBalance.Value == 100m);

        // М18 (К10 = Б): a new operation in the currency of the archived account lands on it and unarchives it.
        var usdExpense = await world.ExpenseAsync(wallet.Id, world.Usd, 10m);
        usdExpense.AccountId.Should().Be(usdAccount);
        var unarchived = await world.GetWalletAsync(wallet.Id);
        unarchived.Account(world.Usd).Should().Match<McAccount>(a => !a.IsArchived && a.CurrentBalance.Value == 90m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task ExpenseInACurrencyAbsentFromTheWallet_CreatesTheAccount_SpillsAndTheShortfallIsNegativeOnTheNewAccount()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));

        var expense = await world.ExpenseAsync(wallet.Id, world.Gbp, 100m);

        var after = await world.GetWalletAsync(wallet.Id);
        after.Accounts.Should().HaveCount(2, "М9, К1: the GBP account is created automatically");
        var gbp = after.Account(world.Gbp);
        expense.AccountId.Should().Be(gbp.Id);
        gbp.InitialBalance.Value.Should().Be(0m);
        gbp.AccountingStartDate.Should().Be(Today.AddDays(-10), "К4: an automatic account takes the wallet's start date");
        expense.Parts.Single(p => p.AccountId == wallet.Account(world.Eur).Id).CoveredAmount.Value
            .Should().Be(80m, "all 100 EUR at GBP→EUR 1.25 cover 80 GBP");
        after.Balance(world.Eur).Should().Be(0m);
        gbp.CurrentBalance.Value.Should().Be(-20m, "М9: the shortfall goes negative on the new account");
        (await Client.GetAuditEntriesAsync("Wallet", wallet.Id)).Should().Contain(e => e.Action == "AccountAdded");
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task ExpenseWithoutARate_IsRateRequired_UnlessThePartsAreSentExplicitly()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 10m), (world.Usd, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;

        var refused = await world.PostOperationAsync(wallet.Id, world.ExpenseTypeId, world.Eur, 50m);
        (await ProblemAsync(refused, HttpStatusCode.BadRequest)).Type.Should().EndWith("/rate-required");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(10m, "nothing was written");

        var explicitParts = await world.ExpenseAsync(wallet.Id, world.Eur, 50m, [Part(usdAccount, 44m, 40m)]);

        explicitParts.Parts.Single(p => p.AccountId == usdAccount).IsManualRate.Should().BeTrue("there is no current rate to compare with");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Usd).Should().Be(56m);
        after.Balance(world.Eur).Should().Be(0m);
    }

    private async Task ReserveAsync(Guid fundId, Guid accountId, decimal amount)
    {
        var response = await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve", new { AccountId = accountId, Amount = amount.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }
}

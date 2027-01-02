using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.BalanceHistory;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.MultiCurrency;

/// <summary>
/// Stage 2 end to end through the API across modules: the wallet balance and its history in the display currency
/// (ADR-0012 §4, §5, М4, М13, М14; ADR-0013 §4, §6, §8), a fund reserving the money of an account in another currency
/// (М3, М8), a loan payment from a wallet without the loan currency (М17, К9) and the execution of a plan whose
/// currency has to be spilled (ADR-0012 «Последствия», Planning). Rates: USD→EUR 0.8, GBP→EUR 1.25.
/// </summary>
public sealed class DisplayCurrencyAndModulesScenariosTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static decimal Parse(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    /// <summary>
    /// ADR-0032 §1 (#156): the wallet currency is the currency of its primary account — a currency without an account gets an
    /// empty account (today's start) first, then that account becomes primary (the deprecated displayCurrencyId selects it).
    /// </summary>
    private async Task<McWallet> PatchDisplayCurrencyAsync(MultiCurrencyWorld world, McWallet wallet, Guid displayCurrencyId)
    {
        if (wallet.Accounts.All(a => a.CurrencyId != displayCurrencyId))
        {
            await world.AddAccountAsync(wallet.Id, displayCurrencyId, 0m);
        }

        var response = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = "Банк", wallet.WalletTypeId, IncludeInTotal = true, DisplayOrder = 0, DisplayCurrencyId = displayCurrencyId,
        });
        return await ReadAsync<McWallet>(response, HttpStatusCode.OK);
    }

    /// <summary>
    /// The first wallet is primary and fixes the primary currency EUR, so the display currency of the wallet under test
    /// can change without changing the primary currency (rates go through the current primary only, review W3 R5).
    /// </summary>
    private static Task<McWallet> PrimaryEurWalletAsync(MultiCurrencyWorld world) => world.CreateWalletAsync("Основной", (world.Eur, 0m));

    [Fact]
    public async Task WalletBalance_IsTheSumOfItsAccountsInTheDisplayCurrency_AtTheCurrentAndCrossRates()
    {
        var world = await WorldAsync();
        await PrimaryEurWalletAsync(world);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));

        wallet.DisplayCurrencyId.Should().Be(world.Eur);
        wallet.CurrentBalance.Value.Should().Be(180m, "М4: 100 EUR + 100 USD × 0.8");
        wallet.CurrentBalance.CurrencyId.Should().Be(world.Eur);
        wallet.BalanceRatesAsOfDate.Should().Be(Today);
        wallet.ExcludedAccountIds.Should().BeEmpty();

        var inUsd = await PatchDisplayCurrencyAsync(world, wallet, world.Usd);
        inUsd.CurrentBalance.Value.Should().Be(225m, "100 EUR × 1.25 (inverse of the stored quote) + 100 USD");

        // ADR-0032 §1: the GBP account (empty) becomes primary; GBP pairs are cross rates through the primary EUR.
        var inGbp = await PatchDisplayCurrencyAsync(world, wallet, world.Gbp);
        inGbp.CurrentBalance.Value.Should().Be(144m, "100 EUR × 0.8 + 100 USD × 0.64 (0.8 / 1.25)");
        inGbp.Accounts.Select(a => a.CurrentBalance.Value).Should().Equal(new[] { 100m, 100m, 0m }, "account balances stay in their currencies");

        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.9m);
        (await world.GetWalletAsync(wallet.Id)).CurrentBalance.Value
            .Should().Be(152m, "ADR-0012 «Последствия»: the balance follows the rate without any operation (80 + 100 × 0.72)");
    }

    [Fact]
    public async Task PrimaryCurrencyChanged_QuotesToTheFormerPrimaryAreNotUsed_UntilTheRefresh()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m)); // primary: EUR

        // The primary wallet now shows GBP: GBP is the primary currency; the stored quotes still target EUR.
        var inGbp = await PatchDisplayCurrencyAsync(world, wallet, world.Gbp);

        inGbp.ExcludedAccountIds.Should().BeEquivalentTo(
            new[] { wallet.Account(world.Eur).Id, wallet.Account(world.Usd).Id },
            "review W3 R5: no rate through the former primary EUR; the accounts are listed, not converted at stale rates");
        inGbp.CurrentBalance.Value.Should().Be(0m);

        // The refresh stores quotes to GBP (simulated): conversions work again.
        await world.SetLatestRateAsync(world.Eur, world.Gbp, 0.8m);
        await world.SetLatestRateAsync(world.Usd, world.Gbp, 0.64m);
        (await world.GetWalletAsync(wallet.Id)).CurrentBalance.Value.Should().Be(144m);
    }

    [Fact]
    public async Task DisplayBalanceHistory_ConvertsEveryAccountAtTheRateOfEachDate()
    {
        var world = await WorldAsync();
        var d3 = Today.AddDays(-3);
        var d2 = Today.AddDays(-2);
        await PrimaryEurWalletAsync(world);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        await world.IncomeAsync(wallet.Id, world.Usd, 50m, d2);
        await world.SetHistoricalRateAsync(world.Usd, world.Eur, d3, 0.5m);
        await world.SetHistoricalRateAsync(world.Usd, world.Eur, d2, 0.6m);
        await world.SetHistoricalRateAsync(world.Usd, world.Eur, Today.AddDays(-1), 0.7m);

        var page = await Client.GetFromJsonAsync<WalletDisplayBalancePointPageResponse>(
            $"/api/v1/wallets/{wallet.Id}/display-balance-history?from={d3:yyyy-MM-dd}&to={Today:yyyy-MM-dd}");

        page!.DisplayCurrencyId.Should().Be(world.Eur);
        var points = page.Data.ToDictionary(p => p.Date, p => Parse(p.Balance.Amount));
        points[d3].Should().Be(150m, "М13: 100 EUR + 100 USD × 0.5 (rate of that date)");
        points[d2].Should().Be(190m, "100 EUR + 150 USD × 0.6");
        points[Today.AddDays(-1)].Should().Be(205m, "100 EUR + 150 USD × 0.7");
        points[Today].Should().Be(205m, "no rate for today yet — the last one known on that date");
        page.Data.Single(p => p.Date == Today).RatesAsOfDate.Should().Be(Today.AddDays(-1));
        page.Data.Should().OnlyContain(p => p.ExcludedAccountIds.Count == 0);

        // The chart is computed on request: another display currency gives another chart (nothing stored, ADR-0013 §8).
        await world.SetHistoricalRateAsync(world.Gbp, world.Eur, d3, 1.25m);
        await PatchDisplayCurrencyAsync(world, await world.GetWalletAsync(wallet.Id), world.Gbp);
        var inGbp = await Client.GetFromJsonAsync<WalletDisplayBalancePointPageResponse>(
            $"/api/v1/wallets/{wallet.Id}/display-balance-history?from={d3:yyyy-MM-dd}&to={d3:yyyy-MM-dd}");
        Parse(inGbp!.Data.Single().Balance.Amount).Should().Be(120m, "150 EUR on that date × 0.8 (EUR→GBP, cross through the history)");
    }

    [Fact]
    public async Task Fund_ReservesAnAccountInAnotherCurrency_ProgressFollowsTheCurrentRate_SpendingWithAManualRateReleasesIt()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 200m));
        var usd = wallet.Account(world.Usd).Id;
        var fund = await Client.CreateFundAsync(world.Eur, 200m, name: "Отпуск");

        var reserve = await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = usd, Amount = "100" });
        var reserved = await ReadAsync<FundResponse>(reserve, HttpStatusCode.OK);

        var allocation = reserved.Allocations.Single();
        allocation.AccountId.Should().Be(usd);
        allocation.Amount.Should().Be(new MoneyResponse("100", world.Usd), "М3: the reserve is in the account currency");
        allocation.ConvertedAmount!.Value().Should().Be(80m);
        reserved.Reserved.Value().Should().Be(80m);
        Parse(reserved.Progress).Should().Be(0.4m);

        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.9m);
        var later = await Client.GetFundAsync(fund.Id);
        later.Reserved.Value().Should().Be(90m, "М3: the progress follows the current rate");
        Parse(later.Progress).Should().Be(0.45m);

        // A spending in USD with the user's rate (М8): released from the USD reserve in the account currency (В9).
        var spend = await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/spendings", new
        {
            WalletId = wallet.Id,
            OperationTypeId = world.ExpenseTypeId,
            Amount = "40",
            SpendingDate = Today,
            CurrencyId = world.Usd,
            ManualRate = "0.85",
        });
        var spent = await ReadAsync<FundResponse>(spend, HttpStatusCode.Created);

        var spending = spent.Spendings.Single();
        spending.AccountId.Should().Be(usd);
        spending.ConvertedAmount!.Value().Should().Be(34m, "40 USD × the manual 0.85");
        spent.Spent.Value().Should().Be(34m);
        spent.Allocations.Single().Amount.Value().Should().Be(60m, "100 − 40 USD released on the paying account");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Usd).Should().Be(160m);

        (await Client.DeleteAsync($"/api/v1/operations/{spending.OperationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await Client.GetFundAsync(fund.Id);
        afterDelete.Allocations.Single().Amount.Value().Should().Be(100m, "the released reserve comes back");
        afterDelete.Spent.Value().Should().Be(0m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task LoanPayment_FromAWalletWithoutTheLoanCurrency_IsAnExpenseThatCreatesTheAccountAndSpills()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var creditor = "Банк";
        var loan = await Client.CreateLoanAsync(creditor, world.Gbp, 1000m);

        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 40m))
            .ReadAsync<LoanResponse>();

        paid.PaidAmount.Value().Should().Be(40m, "В14: the loan is paid in its own currency");
        var payment = paid.Payments.Single();
        var operation = await Client.GetFromJsonAsync<McOperation>($"/api/v1/operations/{payment.OperationId}");
        var after = await world.GetWalletAsync(wallet.Id);
        operation!.AccountId.Should().Be(after.Account(world.Gbp).Id, "М17, К9: the GBP account is created as for any expense (М9)");
        operation.Amount.Should().Be(new McMoney("40", world.Gbp));
        operation.Parts.Single(p => p.AccountId == wallet.Account(world.Eur).Id).Amount.Value.Should().Be(-50m, "40 GBP × 1.25");
        after.Balance(world.Gbp).Should().Be(0m);
        after.Balance(world.Eur).Should().Be(50m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task PlanExecution_RecordsTheOperationOnTheAccountOfThePlanCurrency_WithSpillParts()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 20m));
        var created = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = world.ExpenseTypeId,
            Amount = "50",
            CurrencyId = world.Usd,
            WalletId = wallet.Id,
            Description = "Подписка",
            StartDate = Today,
        });
        var plan = await ReadAsync<System.Text.Json.JsonElement>(created, HttpStatusCode.Created);
        var planId = plan.GetProperty("id").GetGuid();

        var executed = await Client.PostAsync($"/api/v1/planned-transactions/{planId}/occurrences/{Today:yyyy-MM-dd}/execute", null);
        var result = await ReadAsync<System.Text.Json.JsonElement>(executed, HttpStatusCode.Created);

        var operation = await Client.GetFromJsonAsync<McOperation>($"/api/v1/operations/{result.GetProperty("operationId").GetGuid()}");
        operation!.AccountId.Should().Be(wallet.Account(world.Usd).Id);
        operation.Parts.Single(p => p.AccountId == wallet.Account(world.Eur).Id).Should().Match<McPart>(
            p => p.CoveredAmount.Value == 30m && p.Amount.Value == -24m, "20 USD from the own account, 30 USD spilled at USD→EUR 0.8");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Usd).Should().Be(0m);
        after.Balance(world.Eur).Should().Be(76m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }
}

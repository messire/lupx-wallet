using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.MultiCurrency;

/// <summary>
/// ADR-0032 §1 (#156): changing the primary account of a wallet moves no money and rewrites no history — account balances,
/// the operations and the per-account balance history stay as they were; only the wallet currency (= the currency of the
/// primary account) changes. New operations follow the new primary account by default.
/// </summary>
public sealed class PrimaryAccountChangeScenariosTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<string> OperationsJsonAsync(Guid walletId) =>
        (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/operations?walletId={walletId}&limit=100")).GetProperty("data").GetRawText();

    private async Task<string> AccountHistoryJsonAsync(Guid walletId) =>
        (await Client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/wallets/{walletId}/balance-history?from={Today.AddDays(-10):yyyy-MM-dd}&to={Today:yyyy-MM-dd}&limit=100"))
        .GetProperty("data").GetRawText();

    /// <summary>
    /// The API has no server-side default currency: <c>POST /operations</c> without <c>currencyId</c> is 400 currency-required
    /// (ADR-0014 §7). The default is chosen by the client — <c>defaultOperationCurrencyId</c> in the Angular operation form:
    /// with several active accounts, the active account in the wallet's <c>displayCurrencyId</c>, which is always the currency of
    /// the primary account. So the test checks the wallet DTO after the change and posts with that currency.
    /// </summary>
    [Fact]
    public async Task ChangePrimaryAccountToEur_KeepsBalancesOperationsAndHistory_AndNewOperationsDefaultToEur()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        // The first wallet is the primary wallet and fixes the primary currency EUR (rates are quoted to it).
        await world.CreateWalletAsync("Основной", (world.Eur, 0m));
        var wallet = await world.CreateWalletAsync("Банк", (world.Usd, 1000m), (world.Eur, 500m));
        var usdAccount = wallet.Account(world.Usd).Id;
        var eurAccount = wallet.Account(world.Eur).Id;
        wallet.Id.Should().Be(usdAccount, "the first account (USD) is the primary one");

        await world.ExpenseAsync(wallet.Id, world.Usd, 100m, date: Today.AddDays(-3));
        await world.IncomeAsync(wallet.Id, world.Eur, 50m, date: Today.AddDays(-2));
        await world.ExpenseAsync(wallet.Id, world.Eur, 20m, date: Today.AddDays(-1));

        var before = await world.GetWalletAsync(wallet.Id);
        before.DisplayCurrencyId.Should().Be(world.Usd);
        before.Balance(world.Usd).Should().Be(900m);
        before.Balance(world.Eur).Should().Be(530m);
        var operationsBefore = await OperationsJsonAsync(wallet.Id);
        var historyBefore = await AccountHistoryJsonAsync(wallet.Id);

        var patch = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = "Банк", wallet.WalletTypeId, IncludeInTotal = true, DisplayOrder = 0, PrimaryAccountId = eurAccount,
        });
        var patched = await patch.Content.ReadFromJsonAsync<JsonElement>();
        patch.StatusCode.Should().Be(HttpStatusCode.OK, patched.GetRawText());
        patched.GetProperty("primaryAccountId").GetGuid().Should().Be(eurAccount);
        patched.GetProperty("displayCurrencyId").GetGuid().Should().Be(world.Eur);

        var after = await world.GetWalletAsync(wallet.Id);
        after.DisplayCurrencyId.Should().Be(world.Eur);
        after.Balance(world.Usd).Should().Be(900m);
        after.Balance(world.Eur).Should().Be(530m);
        after.Accounts.Should().BeEquivalentTo(before.Accounts, "no money moves between the accounts");
        (await OperationsJsonAsync(wallet.Id)).Should().Be(operationsBefore, "the operations are not rewritten");
        (await AccountHistoryJsonAsync(wallet.Id)).Should().Be(historyBefore, "the per-account balance history is not rewritten");

        // No server default: a missing currency is rejected, nothing is recorded.
        var withoutCurrency = await world.PostOperationAsync(wallet.Id, world.ExpenseTypeId, null, 10m);
        (await ProblemAsync(withoutCurrency, HttpStatusCode.BadRequest)).Type.Should().EndWith("/currency-required");

        // Default currency of the client = the wallet currency = the currency of the new primary account (EUR).
        var byDefault = await world.ExpenseAsync(wallet.Id, after.DisplayCurrencyId, 10m);
        byDefault.AccountId.Should().Be(eurAccount);
        byDefault.Amount.CurrencyId.Should().Be(world.Eur);
        byDefault.Amount.Value.Should().Be(10m);

        // An explicit currency still lands on the account of that currency.
        var explicitUsd = await world.ExpenseAsync(wallet.Id, world.Usd, 30m);
        explicitUsd.AccountId.Should().Be(usdAccount);
        explicitUsd.Amount.CurrencyId.Should().Be(world.Usd);

        var final = await world.GetWalletAsync(wallet.Id);
        final.Balance(world.Eur).Should().Be(520m);
        final.Balance(world.Usd).Should().Be(870m);
    }
}

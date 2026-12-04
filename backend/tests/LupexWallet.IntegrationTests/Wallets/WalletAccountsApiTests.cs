using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// Accounts of a wallet over HTTP (ADR-0012 §1, М1, М14, М16; К4, К8, К10; ADR-0013 §4, §9): add, duplicate
/// currency, delete without operations, the last account, archive, display currency, and the Wallet shape
/// (accounts[], displayCurrencyId, excludedAccountIds). Scenarios with operations on accounts need Operations'
/// IAccountHistorySource with real data and are W2.
/// </summary>
public sealed class WalletAccountsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static string NewCode() => "A" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<JsonElement> GetWalletAsync(Guid walletId)
    {
        var response = await Client.GetAsync($"/api/v1/wallets/{walletId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<(HttpResponseMessage Response, JsonElement Body)> AddAccountAsync(Guid walletId, string code, decimal initial, DateOnly? start = null)
    {
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/wallets/{walletId}/accounts",
            new { CurrencyCode = code, InitialBalanceAmount = initial.ToString(System.Globalization.CultureInfo.InvariantCulture), AccountingStartDate = start });
        var text = await response.Content.ReadAsStringAsync();
        return (response, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task NewWallet_HasOneAccountWithTheWalletId_AndNoDeprecatedSingleAccountFields()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 150m);

        var body = await GetWalletAsync(wallet.Id);

        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(wallet.CurrencyId);
        body.GetProperty("currentBalance").GetProperty("amount").GetString().Should().Be("150");
        body.TryGetProperty("currencyId", out _).Should().BeFalse("ADR-0014 §7: the deprecated wallet currency is removed");
        body.TryGetProperty("initialBalance", out _).Should().BeFalse("ADR-0014 §7: the initial balance belongs to the account");
        body.GetProperty("balanceRatesAsOfDate").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("excludedAccountIds").GetArrayLength().Should().Be(0);
        var account = body.GetProperty("accounts").EnumerateArray().Should().ContainSingle().Subject;
        account.GetProperty("id").GetGuid().Should().Be(wallet.Id, "ADR-0013 §2: the first account reuses the wallet id");
        account.GetProperty("walletId").GetGuid().Should().Be(wallet.Id);
        account.GetProperty("currencyId").GetGuid().Should().Be(wallet.CurrencyId);
        account.GetProperty("initialBalance").GetProperty("amount").GetString().Should().Be("150");
        account.GetProperty("hasHistory").GetBoolean().Should().BeFalse();
        account.GetProperty("isArchived").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task AddAccount_NewCurrency_Returns201_AndWalletListsItAsExcludedWithoutRate()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 100m);
        var code = NewCode();
        await Client.CreateCurrencyAsync(code, "Тест");

        var (response, account) = await AddAccountAsync(wallet.Id, code, 25m, new DateOnly(2026, 3, 1));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location!.ToString().Should().Be($"/api/v1/wallets/{wallet.Id}");
        account.GetProperty("initialBalance").GetProperty("amount").GetString().Should().Be("25");
        account.GetProperty("accountingStartDate").GetString().Should().Be("2026-03-01");

        var body = await GetWalletAsync(wallet.Id);
        body.GetProperty("accounts").GetArrayLength().Should().Be(2);
        body.GetProperty("currentBalance").GetProperty("amount").GetString().Should().Be("100", "the new account has no rate yet");
        body.GetProperty("excludedAccountIds").EnumerateArray().Select(e => e.GetGuid())
            .Should().Equal(account.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task AddAccount_ExistingCurrency_Is409AccountCurrencyExists_UnknownCode_Is400()
    {
        await AuthenticateAsync();
        var code = NewCode();
        await Client.CreateCurrencyAsync(code, "Тест");
        var wallet = await Client.CreateWalletAsync(currencyCode: code);

        var (duplicate, problem) = await AddAccountAsync(wallet.Id, code, 0m);
        var (unknown, _) = await AddAccountAsync(wallet.Id, "ZZ" + Guid.NewGuid().ToString("N")[..6], 0m);
        var (noWallet, _) = await AddAccountAsync(Guid.NewGuid(), code, 0m);

        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        problem.GetProperty("type").GetString().Should().Be("https://lupexwallet/errors/account-currency-exists");
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        noWallet.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteAccount_WithoutOperations_Is204_LastAccount_Is409()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var code = NewCode();
        await Client.CreateCurrencyAsync(code, "Тест");
        var (_, account) = await AddAccountAsync(wallet.Id, code, 0m);
        var accountId = account.GetProperty("id").GetGuid();

        (await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{accountId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{accountId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var last = await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}");
        last.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await last.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString()
            .Should().Be("https://lupexwallet/errors/account-is-last");
        (await GetWalletAsync(wallet.Id)).GetProperty("accounts").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task ArchiveAccount_ArchivesItKeepsItInTheBalance_AndTheLastActiveCannotBeArchived()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10m);
        var code = NewCode();
        await Client.CreateCurrencyAsync(code, "Тест");
        var (_, account) = await AddAccountAsync(wallet.Id, code, 5m);
        var accountId = account.GetProperty("id").GetGuid();

        var archive = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{accountId}/archive", null);
        var again = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{accountId}/archive", null);
        var lastActive = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}/archive", null);

        archive.StatusCode.Should().Be(HttpStatusCode.OK);
        (await archive.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isArchived").GetBoolean().Should().BeTrue();
        again.StatusCode.Should().Be(HttpStatusCode.OK, "repeated archiving — 200 without changes");
        lastActive.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await lastActive.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString()
            .Should().Be("https://lupexwallet/errors/account-is-last");

        var accounts = (await GetWalletAsync(wallet.Id)).GetProperty("accounts").EnumerateArray().ToList();
        accounts.Should().HaveCount(2, "К8: an archived account stays in the wallet");
        accounts[1].GetProperty("isArchived").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task PatchDisplayCurrency_ChangesIt_KeepsTheAccountCurrency_AndTheCurrencyPutIsGone()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10m);
        var code = NewCode();
        var other = await Client.CreateCurrencyAsync(code, "Тест");

        var patch = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = "Кошелёк", wallet.WalletTypeId, IncludeInTotal = true, DisplayOrder = 0, DisplayCurrencyId = other.Id,
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(other.Id);
        body.GetProperty("accounts").EnumerateArray().Should().ContainSingle().Subject
            .GetProperty("currencyId").GetGuid().Should().Be(wallet.CurrencyId, "ADR-0014 §7: the account currency is immutable");
        body.GetProperty("excludedAccountIds").GetArrayLength().Should().Be(1, "no rate between the two test currencies");

        var put = await Client.PutAsJsonAsync($"/api/v1/wallets/{wallet.Id}/currency", new { CurrencyId = other.Id });
        put.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task PatchDisplayCurrency_Inactive_Is400()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();

        var patch = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = "Кошелёк", wallet.WalletTypeId, IncludeInTotal = true, DisplayOrder = 0, DisplayCurrencyId = Guid.NewGuid(),
        });

        patch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

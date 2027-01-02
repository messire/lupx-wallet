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

    // ---- ADR-0032 §1 (#156): the primary account ----

    private Task<HttpResponseMessage> PatchAsync(Guid walletId, Guid walletTypeId, object extra)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Кошелёк", ["walletTypeId"] = walletTypeId, ["includeInTotal"] = true, ["displayOrder"] = 0,
        };
        foreach (var property in extra.GetType().GetProperties())
        {
            body[char.ToLowerInvariant(property.Name[0]) + property.Name[1..]] = property.GetValue(extra);
        }

        return Client.PatchAsJsonAsync($"/api/v1/wallets/{walletId}", body);
    }

    private async Task<(Guid AccountId, Guid CurrencyId)> AddOtherAccountAsync(Guid walletId, decimal initial = 0m)
    {
        var code = NewCode();
        var currency = await Client.CreateCurrencyAsync(code, "Тест");
        var (response, account) = await AddAccountAsync(walletId, code, initial);
        response.StatusCode.Should().Be(HttpStatusCode.Created, account.ToString());
        return (account.GetProperty("id").GetGuid(), currency.Id);
    }

    private static Dictionary<Guid, string> Balances(JsonElement wallet) =>
        wallet.GetProperty("accounts").EnumerateArray().ToDictionary(
            a => a.GetProperty("id").GetGuid(), a => a.GetProperty("currentBalance").GetProperty("amount").GetString()!);

    [Fact]
    public async Task NewWallet_PrimaryAccountIsTheFirstAccount()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10m);

        var body = await GetWalletAsync(wallet.Id);

        body.GetProperty("primaryAccountId").GetGuid().Should().Be(wallet.Id);
        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(wallet.CurrencyId);
    }

    [Fact]
    public async Task PatchPrimaryAccount_ChangesTheWalletCurrency_KeepsBalances_AndTheCurrencyPutIsGone()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10m);
        var (otherAccount, otherCurrency) = await AddOtherAccountAsync(wallet.Id, 7m);
        var before = Balances(await GetWalletAsync(wallet.Id));

        var patch = await PatchAsync(wallet.Id, wallet.WalletTypeId, new { PrimaryAccountId = otherAccount });

        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("primaryAccountId").GetGuid().Should().Be(otherAccount);
        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(otherCurrency);
        Balances(body).Should().Equal(before, "ADR-0032 §1: no money moves");
        body.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("currencyId").GetGuid())
            .Should().Contain(wallet.CurrencyId, "ADR-0014 §7: the account currency is immutable");

        var put = await Client.PutAsJsonAsync($"/api/v1/wallets/{wallet.Id}/currency", new { CurrencyId = otherCurrency });
        put.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task PatchDeprecatedDisplayCurrency_SelectsTheAccountOfThatCurrency()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var (otherAccount, otherCurrency) = await AddOtherAccountAsync(wallet.Id);

        var patch = await PatchAsync(wallet.Id, wallet.WalletTypeId, new { DisplayCurrencyId = otherCurrency });

        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        (await patch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("primaryAccountId").GetGuid().Should().Be(otherAccount);
    }

    [Fact]
    public async Task PatchDisplayCurrency_WithoutAnActiveAccount_Is400()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var other = await Client.CreateCurrencyAsync(NewCode(), "Тест");

        (await PatchAsync(wallet.Id, wallet.WalletTypeId, new { DisplayCurrencyId = other.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PatchAsync(wallet.Id, wallet.WalletTypeId, new { DisplayCurrencyId = Guid.NewGuid() })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetWalletAsync(wallet.Id)).GetProperty("displayCurrencyId").GetGuid().Should().Be(wallet.CurrencyId);
    }

    [Fact]
    public async Task PatchPrimaryAccount_ForeignOrArchived_Is400()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var foreign = await Client.CreateWalletAsync();
        var (archived, _) = await AddOtherAccountAsync(wallet.Id);
        (await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{archived}/archive", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var foreignPatch = await PatchAsync(wallet.Id, wallet.WalletTypeId, new { PrimaryAccountId = foreign.Id });
        var archivedPatch = await PatchAsync(wallet.Id, wallet.WalletTypeId, new { PrimaryAccountId = archived });

        foreignPatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        archivedPatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetWalletAsync(wallet.Id)).GetProperty("primaryAccountId").GetGuid().Should().Be(wallet.Id);
    }

    [Fact]
    public async Task ArchiveOrDeletePrimaryAccount_WithoutReplacement_Is409_WithReplacement_Succeeds()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var (second, secondCurrency) = await AddOtherAccountAsync(wallet.Id);
        var (third, _) = await AddOtherAccountAsync(wallet.Id);

        var archive = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}/archive", null);
        var delete = await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}");
        archive.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await archive.Content.ReadAsStringAsync()).Should().Contain("primary-account-replacement-required");
        delete.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var archivedReplacement = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{third}/archive", null);
        archivedReplacement.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}/archive?newPrimaryAccountId={third}", null))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "an archived account cannot become primary");

        var replaced = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{wallet.Id}/archive?newPrimaryAccountId={second}", null);
        replaced.StatusCode.Should().Be(HttpStatusCode.OK, await replaced.Content.ReadAsStringAsync());
        var body = await GetWalletAsync(wallet.Id);
        body.GetProperty("primaryAccountId").GetGuid().Should().Be(second);
        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(secondCurrency);

        var (fourth, _) = await AddOtherAccountAsync(wallet.Id);
        (await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{second}?newPrimaryAccountId={fourth}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetWalletAsync(wallet.Id)).GetProperty("primaryAccountId").GetGuid().Should().Be(fourth);
    }

    [Fact]
    public async Task ConcurrentPrimaryChanges_LeaveExactlyOneActivePrimaryAccount()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var (second, _) = await AddOtherAccountAsync(wallet.Id);
        var (third, _) = await AddOtherAccountAsync(wallet.Id);

        // Switch to `second` while archiving it with `third` as the replacement, and switch to `third` at the same time.
        var responses = await Task.WhenAll(
            PatchAsync(wallet.Id, wallet.WalletTypeId, new { PrimaryAccountId = second }),
            Client.PostAsync($"/api/v1/wallets/{wallet.Id}/accounts/{second}/archive?newPrimaryAccountId={third}", null),
            PatchAsync(wallet.Id, wallet.WalletTypeId, new { PrimaryAccountId = third }));

        responses.Select(r => r.StatusCode).Should().OnlyContain(code => code == HttpStatusCode.OK || code == HttpStatusCode.BadRequest);
        var body = await GetWalletAsync(wallet.Id);
        var primary = body.GetProperty("primaryAccountId").GetGuid();
        var primaryAccount = body.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == primary);
        primaryAccount.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        body.GetProperty("displayCurrencyId").GetGuid().Should().Be(primaryAccount.GetProperty("currencyId").GetGuid());
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT count(*) FROM wallets.wallets w JOIN wallets.accounts a ON a.id = w.primary_account_id
            WHERE w.id = @w AND a.wallet_id = w.id AND NOT a.is_archived AND a.currency_id = w.display_currency_id
            """;
        command.Parameters.AddWithValue("w", wallet.Id);
        ((long)(await command.ExecuteScalarAsync())!).Should().Be(1);
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// К10 = Б (owner's answer 2026-12-02, ADR-0012 М18) end to end: a new operation or a transfer in the currency of an
/// archived account is written to that account and returns it from the archive (event AccountUnarchived, audited as
/// "AccountUnarchived" of the wallet); restoring a deleted operation does not.
/// </summary>
public sealed class ArchivedAccountApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static string NewCode() => "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<(Guid AccountId, Guid CurrencyId)> AddAccountAsync(Guid walletId)
    {
        var code = NewCode();
        var currency = await Client.CreateCurrencyAsync(code, "Тест К10");
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/wallets/{walletId}/accounts",
            new { CurrencyCode = code, InitialBalanceAmount = "0", AccountingStartDate = Today.AddDays(-10) });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), currency.Id);
    }

    private async Task<Guid> CreateOperationAsync(Guid walletId, Guid typeId, decimal amount, Guid currencyId)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            Amount = amount,
            OperationDate = Today,
            CurrencyId = currencyId,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task ArchiveAsync(Guid walletId, Guid accountId)
    {
        var response = await Client.PostAsync($"/api/v1/wallets/{walletId}/accounts/{accountId}/archive", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private async Task<(bool IsArchived, decimal Balance)> GetAccountAsync(Guid walletId, Guid accountId)
    {
        var wallet = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/wallets/{walletId}");
        var account = wallet.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == accountId);
        return (
            account.GetProperty("isArchived").GetBoolean(),
            decimal.Parse(account.GetProperty("currentBalance").GetProperty("amount").GetString()!, CultureInfo.InvariantCulture));
    }

    private async Task<int> UnarchivedEntriesAsync(Guid walletId) =>
        (await Client.GetAuditEntriesAsync("Wallet", walletId)).Count(e => e.Action == "AccountUnarchived");

    [Fact]
    public async Task NewOperationInTheCurrencyOfAnArchivedAccount_UnarchivesIt_RestoringADeletedOneDoesNot()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: Today.AddDays(-10));
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income", "Доход К10");
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Расход К10");
        var (accountId, currencyId) = await AddAccountAsync(wallet.Id);
        await CreateOperationAsync(wallet.Id, incomeTypeId, 50m, currencyId);
        await ArchiveAsync(wallet.Id, accountId);

        var expenseId = await CreateOperationAsync(wallet.Id, expenseTypeId, 10m, currencyId);

        var afterNew = await GetAccountAsync(wallet.Id, accountId);
        afterNew.IsArchived.Should().BeFalse("К10 = Б: a new operation in its currency returns the account from the archive");
        afterNew.Balance.Should().Be(40m, "the expense is written to that account (М1: one account per currency)");
        (await UnarchivedEntriesAsync(wallet.Id)).Should().Be(1);

        await ArchiveAsync(wallet.Id, accountId);
        (await Client.DeleteAsync($"/api/v1/operations/{expenseId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.PostAsync($"/api/v1/operations/{expenseId}/restore", null)).EnsureSuccessStatusCode();

        var afterRestore = await GetAccountAsync(wallet.Id, accountId);
        afterRestore.IsArchived.Should().BeTrue("restoring an operation brings nothing new to the account");
        afterRestore.Balance.Should().Be(40m);
        (await UnarchivedEntriesAsync(wallet.Id)).Should().Be(1);
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after К10 unarchive, delete and restore");
    }

    [Fact]
    public async Task TransferIntoTheCurrencyOfAnArchivedAccount_UnarchivesIt()
    {
        await AuthenticateAsync();
        var target = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: Today.AddDays(-10), name: "Получатель");
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income", "Доход К10");
        await Client.CreateOperationTypeIdAsync("Transfer");
        var (archivedId, currencyId) = await AddAccountAsync(target.Id);
        await CreateOperationAsync(target.Id, incomeTypeId, 5m, currencyId);
        await ArchiveAsync(target.Id, archivedId);
        var source = await Client.CreateWalletAsync(
            initialBalanceAmount: 200m, accountingStartDate: Today.AddDays(-10), name: "Источник", currencyId: currencyId);

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            TargetCurrencyId = currencyId,
            Amount = 30m,
            TransferDate = Today,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("targetAccountId").GetGuid()
            .Should().Be(archivedId, "М1: the archived account is the only account of its currency");
        var account = await GetAccountAsync(target.Id, archivedId);
        account.IsArchived.Should().BeFalse("К10 = Б: a transfer in its currency returns the account from the archive");
        account.Balance.Should().Be(35m);
        (await UnarchivedEntriesAsync(target.Id)).Should().Be(1);
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.BalanceHistory;

public sealed record WalletBalanceResponse(
    Guid WalletId, Guid? AccountId, DateOnly Date, BalanceMoneyResponse Balance, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds);
public sealed record WalletDisplayBalancePointResponse(
    DateOnly Date, BalanceMoneyResponse Balance, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds);
public sealed record WalletDisplayBalancePointPageResponse(
    Guid WalletId, Guid DisplayCurrencyId, IReadOnlyList<WalletDisplayBalancePointResponse> Data, BalanceCursorPageMeta Pagination);

/// <summary>
/// Snapshots per account (ADR-0012 М13, ADR-0013 §8) through the API: the cascade touches only the account of the
/// operation; GET …/balance and …/balance-history with accountId; GET …/display-balance-history (К5) leaves an
/// account without a rate out of the point; an account removed without history takes its snapshots with it (К8).
/// Needs the stage 2 Wallets and Operations (accounts, currencyId of an operation) — runs green from W1.5 on.
/// </summary>
public sealed class AccountSnapshotsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static decimal Amount(BalanceMoneyResponse money) => decimal.Parse(money.Amount, CultureInfo.InvariantCulture);

    private async Task<(Guid WalletId, Guid FirstAccountId, Guid FirstCurrencyId)> CreateWalletAsync(decimal initialBalance, DateOnly start)
    {
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: initialBalance, accountingStartDate: start);
        var body = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/wallets/{wallet.Id}");
        var firstAccount = body.GetProperty("accounts")[0].GetProperty("id").GetGuid();
        return (wallet.Id, firstAccount, wallet.CurrencyId);
    }

    private async Task<(Guid AccountId, Guid CurrencyId)> AddAccountAsync(Guid walletId, decimal initialBalance, DateOnly start)
    {
        var currency = await Client.CreateCurrencyAsync("A" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Валюта счёта");
        var response = await Client.PostAsJsonAsync($"/api/v1/wallets/{walletId}/accounts", new
        {
            CurrencyCode = currency.Code,
            InitialBalanceAmount = initialBalance.ToString(CultureInfo.InvariantCulture),
            AccountingStartDate = start,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), currency.Id);
    }

    private async Task CreateIncomeAsync(Guid walletId, Guid currencyId, decimal amount, DateOnly date)
    {
        var typeId = await Client.CreateOperationTypeIdAsync("Income");
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            OperationDate = date,
            CurrencyId = currencyId,
        });
        response.EnsureSuccessStatusCode();
    }

    private async Task<IReadOnlyList<BalanceSnapshotResponse>> GetAccountHistoryAsync(Guid walletId, Guid? accountId, DateOnly from)
    {
        var url = $"/api/v1/wallets/{walletId}/balance-history?from={from:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&limit=100";
        if (accountId is { } id)
        {
            url += $"&accountId={id}";
        }

        return (await Client.GetFromJsonAsync<BalanceSnapshotPageResponse>(url))!.Data;
    }

    [Fact]
    public async Task OperationOnOneAccount_CascadesOnlyThatAccount_AndItsBalanceOnADateIsInItsCurrency()
    {
        await AuthenticateAsync();
        var start = Today.AddDays(-10);
        var (walletId, firstAccount, _) = await CreateWalletAsync(1000m, start);
        var (secondAccount, secondCurrency) = await AddAccountAsync(walletId, 50m, start);
        var date = Today.AddDays(-2);

        await CreateIncomeAsync(walletId, secondCurrency, 25m, date);

        var second = await GetAccountHistoryAsync(walletId, secondAccount, start);
        second.Should().HaveCount(3).And.OnlyContain(s => s.AccountId == secondAccount && Amount(s.Balance) == 75m);
        second.Should().OnlyContain(s => s.Balance.CurrencyId == secondCurrency);
        (await GetAccountHistoryAsync(walletId, firstAccount, start)).Should().BeEmpty("the first account was not touched");

        var all = await GetAccountHistoryAsync(walletId, null, start);
        all.Should().HaveCount(3, "without accountId — snapshots of every account of the wallet");

        var onDate = await Client.GetFromJsonAsync<BalanceSnapshotResponse>(
            $"/api/v1/wallets/{walletId}/balance?accountId={secondAccount}&date={date.AddDays(-1):yyyy-MM-dd}");
        onDate!.AccountId.Should().Be(secondAccount);
        Amount(onDate.Balance).Should().Be(50m);
    }

    [Fact]
    public async Task DisplayBalanceHistory_AccountWithoutRate_IsLeftOutOfEveryPointAndListed()
    {
        await AuthenticateAsync();
        var start = Today.AddDays(-2);
        var (walletId, _, displayCurrency) = await CreateWalletAsync(1000m, start);
        var (secondAccount, _) = await AddAccountAsync(walletId, 50m, start);

        var page = await Client.GetFromJsonAsync<WalletDisplayBalancePointPageResponse>(
            $"/api/v1/wallets/{walletId}/display-balance-history?from={start.AddDays(-5):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");

        page!.DisplayCurrencyId.Should().Be(displayCurrency);
        page.Data.Select(p => p.Date).Should().Equal(start, start.AddDays(1), Today);
        page.Data.Should().OnlyContain(p =>
            Amount(p.Balance) == 1000m && p.ExcludedAccountIds.SequenceEqual(new[] { secondAccount }) && p.RatesAsOfDate == null);

        var wallet = await Client.GetFromJsonAsync<WalletBalanceResponse>($"/api/v1/wallets/{walletId}/balance?date={Today:yyyy-MM-dd}");
        wallet!.AccountId.Should().BeNull();
        Amount(wallet.Balance).Should().Be(1000m);
        wallet.ExcludedAccountIds.Should().Equal(secondAccount);
    }

    [Fact]
    public async Task DisplayBalanceHistory_FromAfterTo_IsBadRequest_UnknownWallet_IsNotFound()
    {
        await AuthenticateAsync();
        var (walletId, _, _) = await CreateWalletAsync(0m, Today.AddDays(-1));

        (await Client.GetAsync($"/api/v1/wallets/{walletId}/display-balance-history?from={Today:yyyy-MM-dd}&to={Today.AddDays(-1):yyyy-MM-dd}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.GetAsync($"/api/v1/wallets/{Guid.NewGuid()}/display-balance-history?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RemovingAnAccountWithoutHistory_RemovesItsSnapshotsOnly()
    {
        await AuthenticateAsync();
        var start = Today.AddDays(-1);
        var (walletId, firstAccount, _) = await CreateWalletAsync(10m, start);
        var (secondAccount, _) = await AddAccountAsync(walletId, 5m, start);
        await Fixture.BackfillSnapshotsAsync(walletId);
        (await GetAccountHistoryAsync(walletId, secondAccount, start)).Should().HaveCount(2);

        var response = await Client.DeleteAsync($"/api/v1/wallets/{walletId}/accounts/{secondAccount}");
        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());

        var remaining = await GetAccountHistoryAsync(walletId, null, start);
        remaining.Should().HaveCount(2).And.OnlyContain(s => s.AccountId == firstAccount);
    }
}

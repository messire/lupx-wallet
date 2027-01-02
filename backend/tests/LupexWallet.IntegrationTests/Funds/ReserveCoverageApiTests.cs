using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// #158, ADR-0032 §3 and §5 on PostgreSQL through the API: the single coverage in GET /funds/wallet-reservations, the fund
/// card, the reserve check under the wallet lock (general vs addressed, parallel reserves), the expense spill and
/// /reporting/free-funds (+ /reporting/daily-finance for the legacy write; the financial plan behind daily-finance takes general
/// positions with #160). General positions and positions in another currency are written through ReserveFundCommand (the HTTP
/// form of the new write ships with #160/#161). World: USD primary, EUR→USD 1.10.
/// </summary>
public sealed class ReserveCoverageApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record Money(string Amount, Guid CurrencyId)
    {
        public decimal Value => decimal.Parse(Amount, CultureInfo.InvariantCulture);
    }

    private sealed record AccountRow(Guid AccountId, Guid CurrencyId, Money Balance, Money Reserved, Money Free, Money Deficit);

    private sealed record MissingRate(Guid FromCurrencyId, Guid ToCurrencyId, Money Amount);

    private sealed record WalletRow(
        Guid WalletId, Guid CurrencyId, Money Balance, Money Reserved, Money Free, Money Deficit, List<AccountRow> Accounts,
        Money? GeneralDeficit, List<MissingRate> MissingRates)
    {
        public AccountRow Account(Guid currencyId) => Accounts.Single(a => a.CurrencyId == currencyId);
    }

    private sealed record Part(Guid AccountId, Money Amount, Money PositionAmount);

    private sealed record Position(Guid Id, Guid WalletId, Guid? AccountId, Money Amount, Money Deficit, List<Part> Coverage, List<MissingRate> MissingRates);

    private sealed record Fund(Guid Id, Money Reserved, Money Deficit, List<Position> Allocations);

    private async Task<MultiCurrencyWorld> WorldAsync(decimal? eurUsd = 1.10m)
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        if (eurUsd is { } rate)
        {
            await world.SetLatestRateAsync(world.Eur, world.Usd, rate);
        }

        return world;
    }

    private async Task<WalletRow> ReservationsAsync(Guid walletId) =>
        (await Client.GetFromJsonAsync<WalletRow>($"/api/v1/funds/wallet-reservations/{walletId}"))!;

    private async Task<Fund> FundAsync(Guid fundId) => (await Client.GetFromJsonAsync<Fund>($"/api/v1/funds/{fundId}"))!;

    private async Task<Guid> NewFundAsync(Guid currencyId, string name) => (await Client.CreateFundAsync(currencyId, 100000m, name: name)).Id;

    /// <summary>ReserveFundCommand in its own scope (as a request): a general position when <paramref name="accountId"/> is null.</summary>
    private async Task ReserveAsync(Guid fundId, Guid walletId, Guid? accountId, Guid currencyId, decimal amount)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ReserveFundCommand(fundId, accountId, amount, walletId, currencyId));
    }

    private Task<HttpResponseMessage> PostReserveAsync(Guid fundId, Guid accountId, decimal amount) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve", new { AccountId = accountId, Amount = amount.ToString(CultureInfo.InvariantCulture) });

    private async Task<long> JournalRowsAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM funds.fund_reserve_entries", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    // ---- §5, example 2 ----

    [Fact]
    public async Task Example2_GeneralThenAddressed_CoverageAndAvailable670()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 500m));
        var general = await NewFundAsync(world.Eur, "Общий");
        var addressed = await NewFundAsync(world.Eur, "Адресный");

        await ReserveAsync(general, wallet.Id, null, world.Eur, 700m);
        var afterGeneral = await ReservationsAsync(wallet.Id);
        afterGeneral.CurrencyId.Should().Be(world.Usd);
        afterGeneral.Account(world.Eur).Reserved.Value.Should().Be(500m);
        afterGeneral.Account(world.Usd).Reserved.Value.Should().Be(220m);
        afterGeneral.Free.Value.Should().Be(780m);

        (await PostReserveAsync(addressed, wallet.Account(world.Eur).Id, 100m)).StatusCode.Should().Be(HttpStatusCode.OK, "the legacy request");

        var after = await ReservationsAsync(wallet.Id);
        after.Balance.Value.Should().Be(1550m);
        after.Reserved.Value.Should().Be(880m, "the full value of 800 EUR, once");
        after.Free.Value.Should().Be(670m);
        after.Deficit.Value.Should().Be(0m);
        after.Account(world.Usd).Reserved.Value.Should().Be(330m);
        after.Account(world.Eur).Free.Value.Should().Be(0m);

        var position = (await FundAsync(general)).Allocations.Single();
        position.AccountId.Should().BeNull();
        position.Coverage.Select(p => (p.AccountId, p.Amount.Value, p.PositionAmount.Value)).Should().BeEquivalentTo(new[]
        {
            (wallet.Account(world.Eur).Id, 400m, 400m),
            (wallet.Account(world.Usd).Id, 330m, 300m),
        });
    }

    // ---- §5, examples 1 and 3: a rate change changes the available amount and the deficit, not the journal ----

    [Fact]
    public async Task RateChange_ChangesAvailable_WithoutJournalEntries_TheDeficitIsShownInFull()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 340m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, wallet.Account(world.Usd).Id, world.Eur, 300m);
        (await ReservationsAsync(wallet.Id)).Free.Value.Should().Be(10m);
        var journal = await JournalRowsAsync();

        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.15m);

        var after = await ReservationsAsync(wallet.Id);
        after.Reserved.Value.Should().Be(345m);
        after.Free.Value.Should().Be(-5m);
        after.Deficit.Value.Should().Be(5m);
        var card = await FundAsync(fund);
        card.Allocations.Single().Amount.Value.Should().Be(300m, "the nominal does not change");
        card.Allocations.Single().Deficit.Value.Should().Be(4.35m);
        (await JournalRowsAsync()).Should().Be(journal, "a revaluation is not a contribution, spending or release");
    }

    // ---- the check under the wallet lock ----

    [Fact]
    public async Task Addressed_ThatWouldUncoverAGeneralPosition_IsRefused()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 100m), (world.Eur, 500m));
        await ReserveAsync(await NewFundAsync(world.Eur, "Общий"), wallet.Id, null, world.Eur, 550m);

        var response = await PostReserveAsync(await NewFundAsync(world.Eur, "Адресный"), wallet.Account(world.Eur).Id, 100m);

        var problem = await MultiCurrencyWorld.ProblemAsync(response, HttpStatusCode.Conflict);
        problem.Type.Should().Be("https://lupexwallet/errors/fund-insufficient-free-funds");
        problem.Detail.Should().Contain("40.9");
    }

    [Fact]
    public async Task ParallelGeneralAndAddressedReserves_DoNotSpendTheSameMoney()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var generalFund = await NewFundAsync(world.Usd, "Общий");
        var addressedFund = await NewFundAsync(world.Usd, "Адресный");

        var general = Task.Run(async () =>
        {
            try
            {
                await ReserveAsync(generalFund, wallet.Id, null, world.Usd, 600m);
                return true;
            }
            catch (FundInsufficientFreeFundsException)
            {
                return false;
            }
        });
        var addressed = Task.Run(async () => (await PostReserveAsync(addressedFund, wallet.Account(world.Usd).Id, 600m)).IsSuccessStatusCode);
        var results = await Task.WhenAll(general, addressed);

        results.Count(ok => ok).Should().Be(1, "the second reserve sees the first one under the wallet lock");
        var after = await ReservationsAsync(wallet.Id);
        after.Reserved.Value.Should().Be(600m);
        after.Deficit.Value.Should().Be(0m);
    }

    [Fact]
    public async Task MissingRate_RefusesTheIncrease_AndTheViewReportsThePair()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        var fund = await NewFundAsync(world.Eur, "Отпуск");
        await ReserveAsync(fund, wallet.Id, null, world.Eur, 100m);

        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            await using var delete = new NpgsqlCommand("DELETE FROM exchange_rates.latest_exchange_rates", connection);
            await delete.ExecuteNonQueryAsync();
        }

        var refused = () => ReserveAsync(fund, wallet.Id, null, world.Eur, 1m);
        await refused.Should().ThrowAsync<FundReserveRateMissingException>();

        var view = await ReservationsAsync(wallet.Id);
        view.MissingRates.Should().ContainSingle(m => m.FromCurrencyId == world.Eur && m.ToCurrencyId == world.Usd && m.Amount.Value == 100m);
        var position = (await FundAsync(fund)).Allocations.Single();
        position.MissingRates.Should().ContainSingle(m => m.Amount.Value == 100m);
        position.Amount.Value.Should().Be(100m, "the reserve is not taken as zero or 1:1");

        // A release needs no rate (ADR-0032 §3).
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ReleaseFundCommand(fund, Guid.Empty, 40m, position.Id));
        (await FundAsync(fund)).Allocations.Single().Amount.Value.Should().Be(60m);
    }

    // ---- consumers: spill, Reporting ----

    [Fact]
    public async Task ExpenseSpill_TakesOnlyTheFreePartLeftByAGeneralReserve()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 100m), (world.Eur, 100m));
        await ReserveAsync(await NewFundAsync(world.Eur, "Общий"), wallet.Id, null, world.Eur, 80m);

        var operation = await world.ExpenseAsync(wallet.Id, world.Usd, 150m);

        var part = operation.Parts.Single();
        part.AccountId.Should().Be(wallet.Account(world.Eur).Id);
        part.Amount.Value.Should().Be(-20m, "100 EUR − 80 EUR of the general reserve covered by the EUR account (a debit)");
    }

    [Fact]
    public async Task Reporting_FreeFunds_SeesTheGeneralReserveOnce()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 500m));
        await ReserveAsync(await NewFundAsync(world.Eur, "Общий"), wallet.Id, null, world.Eur, 700m);

        using var free = JsonDocument.Parse(await Client.GetStringAsync("/api/v1/reporting/free-funds"));
        var row = free.RootElement.GetProperty("wallets").EnumerateArray().Single(w => w.GetProperty("walletId").GetGuid() == wallet.Id);
        Amount(row.GetProperty("reserved")).Should().Be(770m);
        Amount(row.GetProperty("free")).Should().Be(780m);
        Amount(row.GetProperty("deficit")).Should().Be(0m);
        var accounts = row.GetProperty("accounts").EnumerateArray().ToDictionary(a => a.GetProperty("accountId").GetGuid());
        Amount(accounts[wallet.Account(world.Eur).Id].GetProperty("reserved")).Should().Be(500m);
        Amount(accounts[wallet.Account(world.Usd).Id].GetProperty("reserved")).Should().Be(220m);
    }

    [Fact]
    public async Task Reporting_LegacyAddressedReserve_FreeFundsAndDailyFinanceAgree()
    {
        // The legacy write (addressed, account currency) through the new coverage: both reports unchanged and equal.
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m));
        (await PostReserveAsync(await NewFundAsync(world.Usd, "Адресный"), wallet.Account(world.Usd).Id, 300m)).EnsureSuccessStatusCode();

        using var free = JsonDocument.Parse(await Client.GetStringAsync("/api/v1/reporting/free-funds"));
        var row = free.RootElement.GetProperty("wallets").EnumerateArray().Single(w => w.GetProperty("walletId").GetGuid() == wallet.Id);
        Amount(row.GetProperty("reserved")).Should().Be(300m);
        Amount(row.GetProperty("free")).Should().Be(700m);

        using var daily = JsonDocument.Parse(await Client.GetStringAsync("/api/v1/reporting/daily-finance"));
        var balances = daily.RootElement.GetProperty("balances");
        Amount(balances.GetProperty("reserved")).Should().Be(300m);
        Amount(balances.GetProperty("free")).Should().Be(700m);
    }

    private static decimal Amount(JsonElement money) =>
        decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);
}

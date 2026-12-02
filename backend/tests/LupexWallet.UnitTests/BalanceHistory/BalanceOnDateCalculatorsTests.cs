using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Read side of the balance history (ADR-0013 §8; К4, К5): AccountBalanceOnDateCalculator (account balance on a date:
/// 0 before the account's accounting start, snapshot, otherwise InitialBalance + deltas with spill parts),
/// WalletDisplayBalanceCalculator (wallet point in the display currency at the rate of that date; account without a
/// rate excluded; account before its start contributes 0 without a rate) and IWalletBalanceOnDateLookup.
/// </summary>
public sealed class BalanceOnDateCalculatorsTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly WalletId _walletId = WalletId.New();

    public BalanceOnDateCalculatorsTests()
    {
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());
        _rates.GetHistoricalRatesAsync(
                Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var rates = new Dictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>();
                for (var date = call.ArgAt<DateOnly>(2); date <= call.ArgAt<DateOnly>(3); date = date.AddDays(1))
                {
                    if (_rateTable.TryGetValue((call.ArgAt<CurrencyId>(0), call.ArgAt<CurrencyId>(1), date), out var rate))
                    {
                        rates[date] = rate;
                    }
                }

                return (IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>)rates;
            });
    }

    private AccountBalanceOnDateCalculator BalanceCalculator() => new(_repository, _operationsLookup);

    private WalletDisplayBalanceCalculator DisplayCalculator() => new(BalanceCalculator(), _rates);

    private readonly Dictionary<(CurrencyId From, CurrencyId To, DateOnly Date), (decimal Rate, DateOnly RatesAsOfDate)> _rateTable = [];

    private void Rate(CurrencyId from, CurrencyId to, DateOnly date, decimal rate, DateOnly? asOf = null) =>
        _rateTable[(from, to, date)] = (rate, asOf ?? date);

    // ---- AccountBalanceOnDateCalculator ----

    [Fact]
    public async Task AccountBalance_BeforeTheAccountsStartDate_IsZeroWithoutReadingHistory()
    {
        var account = Account(_walletId, Usd, initialBalance: 500m, accountingStartDate: Today);

        var balance = await BalanceCalculator().GetAsync(account, Today.AddDays(-1), CancellationToken.None);

        balance.Should().Be(0m);
        await _repository.DidNotReceive().GetAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
        await _operationsLookup.DidNotReceive()
            .GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AccountBalance_MaterializedSnapshot_IsReturned()
    {
        var account = Account(_walletId, Usd);
        _repository.GetAsync(account.Id, Today, Arg.Any<CancellationToken>()).Returns(Snapshot(account, Today, 77m));

        (await BalanceCalculator().GetAsync(account, Today, CancellationToken.None)).Should().Be(77m);
    }

    [Fact]
    public async Task AccountBalance_NoSnapshot_IsInitialPlusAccountDeltasIncludingSpillParts()
    {
        var account = Account(_walletId, Usd, initialBalance: 100m);
        _operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, Today, Arg.Any<CancellationToken>())
            .Returns(Deltas((Today.AddDays(-3), 100m), (Today.AddDays(-1), -110m)));

        (await BalanceCalculator().GetAsync(account, Today, CancellationToken.None)).Should().Be(90m);
    }

    [Fact]
    public async Task AccountBalanceRange_MixesSnapshotsAndOnTheFlyValues_AndZeroBeforeStart()
    {
        var account = Account(_walletId, Usd, initialBalance: 10m, accountingStartDate: Today.AddDays(-2));
        _repository.GetRangeAsync(account.Id, Today.AddDays(-2), Today, Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot> { Snapshot(account, Today.AddDays(-2), 10m) });
        _operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, Today, Arg.Any<CancellationToken>())
            .Returns(Deltas((Today.AddDays(-1), 5m), (Today, -1m)));

        var balances = await BalanceCalculator().GetRangeAsync(account, Today.AddDays(-3), Today, CancellationToken.None);

        balances.Should().BeEquivalentTo(new Dictionary<DateOnly, decimal>
        {
            [Today.AddDays(-3)] = 0m,
            [Today.AddDays(-2)] = 10m,
            [Today.AddDays(-1)] = 15m,
            [Today] = 14m,
        });
    }

    // ---- WalletDisplayBalanceCalculator ----

    [Fact]
    public async Task DisplayPoint_ConvertsEachAccountAtTheRateOfThatDate()
    {
        // Display currency EUR; USD balance 100 on both days, the USD→EUR rate changes from 0.9 to 0.8.
        var eur = Account(_walletId, Eur, initialBalance: 50m);
        var usd = Account(_walletId, Usd, initialBalance: 100m);
        var yesterday = Today.AddDays(-1);
        Rate(Usd, Eur, yesterday, 0.9m);
        Rate(Usd, Eur, Today, 0.8m);

        var points = await DisplayCalculator().CalculateAsync([eur, usd], Eur, yesterday, Today, CancellationToken.None);

        points.Should().HaveCount(2);
        points[0].Should().BeEquivalentTo(new WalletDisplayBalancePointDto(yesterday, 140m, yesterday, []));
        points[1].Should().BeEquivalentTo(new WalletDisplayBalancePointDto(Today, 130m, Today, []));
    }

    [Fact]
    public async Task DisplayPoints_LoadTheRatesOfTheRangeOncePerCurrency()
    {
        var usd1 = Account(_walletId, Usd, initialBalance: 100m, accountingStartDate: Today.AddDays(-30));
        var gbp = Account(_walletId, Gbp, initialBalance: 10m, accountingStartDate: Today.AddDays(-30));
        var from = Today.AddDays(-20);

        var points = await DisplayCalculator().CalculateAsync([usd1, gbp], Eur, from, Today, CancellationToken.None);

        points.Should().HaveCount(21);
        await _rates.Received(1).GetHistoricalRatesAsync(Usd, Eur, from, Today, Arg.Any<CancellationToken>());
        await _rates.Received(1).GetHistoricalRatesAsync(Gbp, Eur, from, Today, Arg.Any<CancellationToken>());
        await _rates.DidNotReceiveWithAnyArgs().GetHistoricalRateAsync(default, default, default, default);
    }

    [Fact]
    public async Task DisplayPoint_AccountWithoutRateOnTheDate_IsExcludedAndListed()
    {
        var eur = Account(_walletId, Eur, initialBalance: 50m);
        var gbp = Account(_walletId, Gbp, initialBalance: 30m);

        var point = (await DisplayCalculator().CalculateAsync([eur, gbp], Eur, Today, Today, CancellationToken.None)).Single();

        point.BalanceAmount.Should().Be(50m);
        point.ExcludedAccountIds.Should().Equal(gbp.Id.Value);
        point.RatesAsOfDate.Should().BeNull("no conversion was applied");
    }

    [Fact]
    public async Task DisplayPoint_AccountBeforeItsStartDate_ContributesZeroAndNeedsNoRate()
    {
        var eur = Account(_walletId, Eur, initialBalance: 50m, accountingStartDate: Today.AddDays(-5));
        var usd = Account(_walletId, Usd, initialBalance: 100m, accountingStartDate: Today);

        var point = (await DisplayCalculator().CalculateAsync([eur, usd], Eur, Today.AddDays(-1), Today.AddDays(-1), CancellationToken.None)).Single();

        point.BalanceAmount.Should().Be(50m);
        point.ExcludedAccountIds.Should().BeEmpty("an account before its accounting start is not 'without a rate'");
        await _rates.DidNotReceive().GetHistoricalRatesAsync(Usd, Eur, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DisplayPoint_RatesAsOfDate_IsTheEarliestAppliedRateDate()
    {
        var usd = Account(_walletId, Usd, initialBalance: 10m);
        var gbp = Account(_walletId, Gbp, initialBalance: 10m);
        Rate(Usd, Eur, Today, 1m, asOf: Today.AddDays(-1));
        Rate(Gbp, Eur, Today, 2m, asOf: Today.AddDays(-3));

        var point = (await DisplayCalculator().CalculateAsync([usd, gbp], Eur, Today, Today, CancellationToken.None)).Single();

        point.BalanceAmount.Should().Be(30m);
        point.RatesAsOfDate.Should().Be(Today.AddDays(-3));
    }

    [Fact]
    public async Task ConvertLatest_UsesLatestRates_SameCurrencyNeedsNone()
    {
        var eurId = AccountId.New();
        var usdId = AccountId.New();
        _rates.GetLatestRateWithDateAsync(Usd, Eur, Arg.Any<CancellationToken>()).Returns((0.5m, Today.AddDays(-2)));

        var point = await DisplayCalculator().ConvertLatestAsync(
            [new AccountAmount(eurId, Eur, 10m), new AccountAmount(usdId, Usd, 100m)], Eur, Today, CancellationToken.None);

        point.Should().BeEquivalentTo(new WalletDisplayBalancePointDto(Today, 60m, Today.AddDays(-2), []));
    }

    // ---- IWalletBalanceOnDateLookup ----

    [Fact]
    public async Task Lookup_GetAccountBalanceOnDate_UnknownAccount_IsNull()
    {
        var accountId = AccountId.New();
        _walletGateway.GetAccountAsync(accountId, Arg.Any<CancellationToken>()).Returns((AccountBalanceInfo?)null);

        var lookup = new WalletBalanceOnDateLookup(_walletGateway, BalanceCalculator());

        (await lookup.GetAccountBalanceOnDateAsync(accountId, Today, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Lookup_GetAccountBalanceOnDate_UsesTheAccountAlgorithm()
    {
        var account = Account(_walletId, Usd, initialBalance: 100m, accountingStartDate: Today.AddDays(-1));
        _walletGateway.GetAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        _operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, Today, Arg.Any<CancellationToken>())
            .Returns(Deltas((Today, -40m)));
        var lookup = new WalletBalanceOnDateLookup(_walletGateway, BalanceCalculator());

        (await lookup.GetAccountBalanceOnDateAsync(account.Id, Today, CancellationToken.None)).Should().Be(60m);
        (await lookup.GetAccountBalanceOnDateAsync(account.Id, Today.AddDays(-2), CancellationToken.None)).Should().Be(0m);
    }
}

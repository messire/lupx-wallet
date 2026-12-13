using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Queries of the BalanceHistory API (docs/api/openapi.yaml; ADR-0013 §8): GET …/balance with and without accountId,
/// GET …/balance-history with accountId, GET …/display-balance-history (К5) — range, paging, display currency;
/// the snapshot cursor (date + account, legacy date-only cursors).
/// </summary>
public sealed class BalanceHistoryQueriesTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletTotalsSource _walletTotals = Substitute.For<IWalletTotalsSource>();

    private readonly WalletId _walletId = WalletId.New();
    private readonly AccountBalanceInfo _eur;
    private readonly AccountBalanceInfo _usd;

    public BalanceHistoryQueriesTests()
    {
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());
        _rates.GetHistoricalRatesAsync(Usd, Eur, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var rates = new Dictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>();
                for (var date = call.ArgAt<DateOnly>(2); date <= call.ArgAt<DateOnly>(3); date = date.AddDays(1))
                {
                    rates[date] = (0.5m, Today.AddDays(-30));
                }

                return (IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>)rates;
            });
        _rates.GetLatestRateWithDateAsync(Usd, Eur, Arg.Any<CancellationToken>()).Returns((0.8m, Today));

        _eur = Account(_walletId, Eur, initialBalance: 100m, currentBalance: 120m, accountingStartDate: Today.AddDays(-10));
        _usd = Account(_walletId, Usd, initialBalance: 40m, currentBalance: 50m, accountingStartDate: Today.AddDays(-3));
        _walletGateway.GetAccountAsync(_eur.Id, Arg.Any<CancellationToken>()).Returns(_eur);
        _walletGateway.GetAccountAsync(_usd.Id, Arg.Any<CancellationToken>()).Returns(_usd);
        _walletGateway.GetAccountsAsync(_walletId, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { _eur, _usd });
        _walletTotals.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(new List<WalletAccountsTotalInfo>
        {
            new(_walletId, Eur, IncludeInTotal: true, IsPrimary: true, IsArchived: false,
            [
                new AccountTotalInfo(_eur.Id, Eur, 120m, IsArchived: false),
                new AccountTotalInfo(_usd.Id, Usd, 50m, IsArchived: false),
            ]),
        });
    }

    private AccountBalanceOnDateCalculator BalanceCalculator() => new(_repository, _operationsLookup);

    private WalletDisplayBalanceCalculator DisplayCalculator() => new(BalanceCalculator(), _rates);

    private GetWalletBalanceQueryHandler BalanceHandler() =>
        new(_walletGateway, _walletTotals, BalanceCalculator(), DisplayCalculator(), TestBusinessDate.Utc);

    private ListWalletDisplayBalanceHistoryQueryHandler DisplayHandler() => new(_walletGateway, _walletTotals, DisplayCalculator(), TestBusinessDate.Utc);

    // ---- GET /wallets/{id}/balance ----

    [Fact]
    public async Task Balance_WithAccount_NoDate_IsTheAccountsCurrentBalanceInItsCurrency()
    {
        var dto = await BalanceHandler().Handle(new GetWalletBalanceQuery(_walletId.Value, null, _usd.Id.Value), CancellationToken.None);

        dto.Should().BeEquivalentTo(new BalanceSnapshotDto(_walletId.Value, _usd.Id.Value, Today, 50m, Usd.Value));
    }

    [Fact]
    public async Task Balance_WithAccountOfAnotherWallet_IsNotFound()
    {
        var foreign = Account(WalletId.New(), Usd);
        _walletGateway.GetAccountAsync(foreign.Id, Arg.Any<CancellationToken>()).Returns(foreign);

        var dto = await BalanceHandler().Handle(new GetWalletBalanceQuery(_walletId.Value, Today, foreign.Id.Value), CancellationToken.None);

        dto.Should().BeNull();
    }

    [Fact]
    public async Task Balance_WithoutAccount_NoDate_IsTheWalletInDisplayCurrencyAtLatestRates()
    {
        var dto = await BalanceHandler().Handle(new GetWalletBalanceQuery(_walletId.Value, null), CancellationToken.None);

        dto.Should().BeEquivalentTo(new BalanceSnapshotDto(_walletId.Value, null, Today, 160m, Eur.Value, Today, []), "120 + 50 × 0.8");
    }

    [Fact]
    public async Task Balance_WithoutAccount_OnDate_UsesTheHistoricalRateOfThatDate()
    {
        var date = Today.AddDays(-1);

        var dto = await BalanceHandler().Handle(new GetWalletBalanceQuery(_walletId.Value, date), CancellationToken.None);

        dto!.AccountId.Should().BeNull();
        dto.BalanceAmount.Should().Be(120m, "EUR 100 + USD 40 × 0.5");
        dto.CurrencyId.Should().Be(Eur.Value);
        dto.RatesAsOfDate.Should().Be(Today.AddDays(-30));
        await _rates.Received(1).GetHistoricalRatesAsync(Usd, Eur, date, date, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Balance_WithoutAccount_UnknownWallet_IsNotFound()
    {
        var dto = await BalanceHandler().Handle(new GetWalletBalanceQuery(Guid.NewGuid(), null), CancellationToken.None);

        dto.Should().BeNull();
    }

    // ---- GET /wallets/{id}/balance-history ----

    [Fact]
    public async Task History_WithAccountOfAnotherWallet_IsNotFound()
    {
        var foreign = Account(WalletId.New(), Usd);
        _walletGateway.GetAccountAsync(foreign.Id, Arg.Any<CancellationToken>()).Returns(foreign);

        var page = await new ListWalletBalanceHistoryQueryHandler(_repository, _walletGateway).Handle(
            new ListWalletBalanceHistoryQuery(_walletId.Value, Today, Today, null, 20, foreign.Id.Value), CancellationToken.None);

        page.Should().BeNull();
    }

    [Fact]
    public async Task History_PassesTheAccountFilterAndIssuesADateAndAccountCursor()
    {
        var snapshot = Snapshot(_usd, Today, 1m);
        _repository.ListAsync(_walletId, _usd.Id, Today.AddDays(-1), Today, null, 1, Arg.Any<CancellationToken>())
            .Returns(new BalanceSnapshotPageResult([snapshot], HasMore: true));

        var page = await new ListWalletBalanceHistoryQueryHandler(_repository, _walletGateway).Handle(
            new ListWalletBalanceHistoryQuery(_walletId.Value, Today.AddDays(-1), Today, null, 1, _usd.Id.Value), CancellationToken.None);

        page!.Data.Should().ContainSingle().Which.AccountId.Should().Be(_usd.Id.Value);
        BalanceSnapshotCursor.TryDecode(page.NextCursor).Should().Be(new BalanceSnapshotCursor(Today, _usd.Id));
    }

    [Fact]
    public async Task History_UnknownWallet_IsNotFound()
    {
        _walletGateway.GetAccountsAsync(Arg.Is<WalletId>(w => w != _walletId), Arg.Any<CancellationToken>())
            .Returns(new List<AccountBalanceInfo>());

        var page = await new ListWalletBalanceHistoryQueryHandler(_repository, _walletGateway).Handle(
            new ListWalletBalanceHistoryQuery(Guid.NewGuid(), Today, Today, null, 20), CancellationToken.None);

        page.Should().BeNull();
    }

    // ---- GET /wallets/{id}/display-balance-history (К5) ----

    [Fact]
    public async Task DisplayHistory_StartsAtTheEarliestAccountStart_EndsToday_InDisplayCurrency()
    {
        var page = await DisplayHandler().Handle(
            new ListWalletDisplayBalanceHistoryQuery(_walletId.Value, Today.AddYears(-1), Today.AddYears(1), null, 100),
            CancellationToken.None);

        page!.DisplayCurrencyId.Should().Be(Eur.Value);
        page.Data.Select(p => p.Date).Should().Equal(Enumerable.Range(0, 11).Select(i => Today.AddDays(-10 + i)));
        page.Data[0].BalanceAmount.Should().Be(100m, "only EUR exists 10 days ago; USD starts 3 days ago");
        page.Data[^1].BalanceAmount.Should().Be(120m, "EUR 100 + USD 40 × 0.5");
        page.HasMore.Should().BeFalse();
        page.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task DisplayHistory_PagesByDateWithACursor()
    {
        var first = await DisplayHandler().Handle(
            new ListWalletDisplayBalanceHistoryQuery(_walletId.Value, Today.AddDays(-4), Today, null, 3), CancellationToken.None);

        first!.Data.Select(p => p.Date).Should().Equal(Today.AddDays(-4), Today.AddDays(-3), Today.AddDays(-2));
        first.HasMore.Should().BeTrue();

        var second = await DisplayHandler().Handle(
            new ListWalletDisplayBalanceHistoryQuery(_walletId.Value, Today.AddDays(-4), Today, first.NextCursor, 3), CancellationToken.None);

        second!.Data.Select(p => p.Date).Should().Equal(Today.AddDays(-1), Today);
        second.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task DisplayHistory_UnknownWallet_IsNotFound()
    {
        var page = await DisplayHandler().Handle(
            new ListWalletDisplayBalanceHistoryQuery(Guid.NewGuid(), Today, Today, null, 20), CancellationToken.None);

        page.Should().BeNull();
    }

    // ---- Cursor ----

    [Fact]
    public void Cursor_RoundTripsDateAndAccount_AndReadsALegacyDateOnlyCursor()
    {
        var accountId = AccountId.New();
        BalanceSnapshotCursor.TryDecode(new BalanceSnapshotCursor(Today, accountId).Encode())
            .Should().Be(new BalanceSnapshotCursor(Today, accountId));

        var legacy = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{Today:O}"));
        BalanceSnapshotCursor.TryDecode(legacy).Should().Be(new BalanceSnapshotCursor(Today, null));

        BalanceSnapshotCursor.TryDecode("not-base64!").Should().BeNull();
    }
}

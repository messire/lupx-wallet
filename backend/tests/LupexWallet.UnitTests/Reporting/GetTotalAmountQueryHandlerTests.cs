using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Reporting.ReportingWalletBuilder;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// GetTotalAmountQueryHandler на фейках портов (без БД/HTTP). Этап 2 (ADR-0012, ADR-0013): сумма
/// считается по счетам кошельков «в общей сумме», включая архивные счета (К8), каждый — по курсу
/// своей валюты к валюте отображения основного кошелька (кросс-курс даёт ExchangeRates). Счёт без
/// курса исключается с причиной (excludedAccounts), кошелёк без единого учтённого счёта — ещё и в
/// excludedWallets (ADR-0004 §9: основной путь, не 409 и не курс 1:1).
/// </summary>
public sealed class GetTotalAmountQueryHandlerTests
{
    private static readonly CurrencyId Primary = new(Guid.NewGuid());
    private static readonly CurrencyId Secondary = new(Guid.NewGuid());
    private static readonly CurrencyId Third = new(Guid.NewGuid());
    private static readonly WalletId PrimaryWalletId = WalletId.New();
    private static readonly WalletId SecondaryWalletId = WalletId.New();
    private static readonly AccountId PrimaryAccount = AccountId.OfMigratedWallet(PrimaryWalletId);
    private static readonly AccountId SecondaryAccount = AccountId.OfMigratedWallet(SecondaryWalletId);
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IWalletTotalsSource _walletTotalsSource = Substitute.For<IWalletTotalsSource>();
    private readonly IWalletBalanceOnDateLookup _balanceOnDateLookup = Substitute.For<IWalletBalanceOnDateLookup>();
    private readonly IExchangeRateLookup _exchangeRateLookup = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencyLookup = Substitute.For<ICurrencyLookup>();
    private readonly IFundReservationsLookup _reservations = Substitute.For<IFundReservationsLookup>();

    public GetTotalAmountQueryHandlerTests()
    {
        _currencyLookup.GetAsync(Secondary, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Secondary, "USD"));
        _currencyLookup.GetAsync(Third, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Third, "GBP"));
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private GetTotalAmountQueryHandler CreateHandler() =>
        new(_walletTotalsSource, _balanceOnDateLookup, _exchangeRateLookup, _currencyLookup, _reservations, TestBusinessDate.Utc);

    private void SetupWallets(params WalletAccountsTotalInfo[] wallets) =>
        _walletTotalsSource.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(wallets);

    /// <summary>Two migrated single-account wallets: the pre-stage-2 picture.</summary>
    private void SetupWallets(decimal primaryBalance, decimal secondaryBalance, bool secondaryIncludedInTotal = true) =>
        SetupWallets(
            SingleAccountWallet(PrimaryWalletId, Primary, primaryBalance, includeInTotal: true, isPrimary: true),
            SingleAccountWallet(SecondaryWalletId, Secondary, secondaryBalance, secondaryIncludedInTotal, isPrimary: false));

    private void SetupLatestRate(CurrencyId from, decimal? rate, DateOnly? date = null) =>
        _exchangeRateLookup.GetLatestRateWithDateAsync(from, Primary, Arg.Any<CancellationToken>())
            .Returns(rate is { } r ? ((decimal Rate, DateOnly RatesAsOfDate)?)(r, date ?? Today) : null);

    [Fact]
    public async Task Handle_NoPrimaryWallet_ReturnsNull()
    {
        SetupWallets();

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Handle_AccountInPrimaryCurrency_DoesNotCallExchangeRateLookup()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 0m, secondaryIncludedInTotal: false);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result.Should().NotBeNull();
        result!.Amount.Should().Be(100m);
        result.CurrencyId.Should().Be(Primary.Value);
        await _exchangeRateLookup.DidNotReceiveWithAnyArgs().GetLatestRateWithDateAsync(default, default, default);
    }

    [Fact]
    public async Task Handle_SecondaryCurrencyWithRate_ConvertsAndSums()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m);
        SetupLatestRate(Secondary, 0.9m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m + 30m * 0.9m);
        result.ExcludedWallets.Should().BeEmpty();
        result.ExcludedAccounts.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PrimaryCurrencyIsDisplayCurrencyOfPrimaryWallet_NotItsAccountCurrency()
    {
        // ADR-0012 §4, question 10: the primary wallet's only account is in Secondary, but the wallet is
        // displayed in Primary — the total is in Primary.
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true, Account(Secondary, 10m)));
        SetupLatestRate(Secondary, 2m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.CurrencyId.Should().Be(Primary.Value);
        result.Amount.Should().Be(20m);
    }

    [Fact]
    public async Task Handle_MultiCurrencyWallet_SumsEveryAccountByItsOwnRate()
    {
        // One wallet with three accounts; the rate for Third is a cross rate resolved by ExchangeRates (ADR-0013 §6) —
        // Reporting simply asks for the pair.
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true,
            Account(Primary, 100m), Account(Secondary, 100m), Account(Third, 10m)));
        SetupLatestRate(Secondary, 0.9m);
        SetupLatestRate(Third, 1.2m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m + 90m + 12m);
        result.ActualAmount.Should().Be(202m);
        result.ExcludedAccounts.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ArchivedAccount_IsStillCounted()
    {
        // К8: an archived account is hidden from selection, but its balance stays in the total.
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true,
            Account(Primary, 100m), Account(Secondary, 50m, archived: true)));
        SetupLatestRate(Secondary, 2m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(200m);
    }

    [Fact]
    public async Task Handle_OneAccountOfWalletWithoutRate_AccountExcludedWalletNot()
    {
        var gbp = Account(Third, 10m);
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true, Account(Primary, 100m), gbp));
        SetupLatestRate(Third, null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m);
        result.ExcludedAccounts.Should().ContainSingle().Which.Should().Be(
            new ExcludedAccountDto(PrimaryWalletId.Value, gbp.AccountId.Value, Third.Value, "Курс валюты GBP недоступен."));
        result.ExcludedWallets.Should().BeEmpty("the wallet still contributes its other account");
    }

    [Fact]
    public async Task Handle_SameCurrencyOnSeveralAccounts_RateIsLookedUpOnce()
    {
        SetupWallets(
            Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true, Account(Primary, 1m), Account(Secondary, 10m)),
            Wallet(SecondaryWalletId, Secondary, includeInTotal: true, isPrimary: false, Account(Secondary, 20m)));
        SetupLatestRate(Secondary, 0.5m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(1m + 15m);
        await _exchangeRateLookup.Received(1).GetLatestRateWithDateAsync(Secondary, Primary, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Current_StaleLatestRate_RatesAsOfDateIsTheRateDateNotToday()
    {
        // Review v0.4.0, R9: the refresh failed, the latest rates are three days old — the same date free-funds shows.
        var rateDate = Today.AddDays(-3);
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m);
        SetupLatestRate(Secondary, 0.9m, rateDate);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.RatesAsOfDate.Should().Be(rateDate);
        result.Amount.Should().Be(100m + 30m * 0.9m);
    }

    [Fact]
    public async Task Handle_SecondaryCurrencyWithoutRate_ExcludesAccountAndWalletWithReasonAndSumsOnlyPrimary()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m);
        SetupLatestRate(Secondary, null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m, "счёт без курса исключается из суммы (решение по риску №6), а не блокирует ответ 409 и не считается по курсу 1:1");
        result.ExcludedAccounts.Should().ContainSingle(a =>
            a.AccountId == SecondaryAccount.Value && a.WalletId == SecondaryWalletId.Value && a.CurrencyId == Secondary.Value);
        result.ExcludedWallets.Should().ContainSingle(w => w.WalletId == SecondaryWalletId.Value && w.Reason == "Курс валюты USD недоступен.",
            "the migrated single-account wallet keeps the pre-stage-2 compatibility entry and text");
    }

    [Fact]
    public async Task Handle_WalletWithAllAccountsWithoutRate_ReasonsAreJoined()
    {
        SetupWallets(
            SingleAccountWallet(PrimaryWalletId, Primary, 1m, includeInTotal: true, isPrimary: true),
            Wallet(SecondaryWalletId, Secondary, includeInTotal: true, isPrimary: false, Account(Secondary, 1m), Account(Third, 1m)));
        SetupLatestRate(Secondary, null);
        SetupLatestRate(Third, null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.ExcludedAccounts.Should().HaveCount(2);
        result.ExcludedWallets.Should().ContainSingle().Which.Reason.Should().Be("Курс валюты USD недоступен. Курс валюты GBP недоступен.");
    }

    [Fact]
    public async Task Handle_HistoricalDateWithoutRate_ExcludesWithCurrencyCodeAndDateInReason()
    {
        var date = new DateOnly(2026, 1, 1);
        SetupWallets(primaryBalance: 0m, secondaryBalance: 0m);
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(Arg.Any<AccountId>(), date, Arg.Any<CancellationToken>()).Returns(10m);
        _exchangeRateLookup.GetHistoricalRateAsync(Secondary, Primary, date, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(date), CancellationToken.None);

        result!.ExcludedAccounts.Should().ContainSingle().Which.Reason.Should().Be("Курс валюты USD на дату 2026-01-01 недоступен.");
        result.ExcludedWallets.Should().ContainSingle().Which.Reason.Should().Be("Курс валюты USD на дату 2026-01-01 недоступен.");
    }

    [Fact]
    public async Task Handle_HistoricalBalanceNotFound_AccountExcludedWithReason()
    {
        var date = new DateOnly(2026, 1, 1);
        SetupWallets(primaryBalance: 0m, secondaryBalance: 0m, secondaryIncludedInTotal: false);
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(PrimaryAccount, date, Arg.Any<CancellationToken>()).Returns((decimal?)null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(date), CancellationToken.None);

        result!.Amount.Should().Be(0m);
        result.ExcludedAccounts.Should().ContainSingle().Which.Reason.Should().Be("Не удалось получить баланс счёта на указанную дату.");
    }

    [Fact]
    public async Task Handle_CurrencyCodeNotResolved_ReasonFallsBackToTheCurrencyId()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m);
        _currencyLookup.GetAsync(Secondary, Arg.Any<CancellationToken>()).Returns((CurrencyLookupResult?)null);
        SetupLatestRate(Secondary, null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.ExcludedWallets.Should().ContainSingle().Which.Reason.Should().Be($"Курс валюты {Secondary.Value} недоступен.");
    }

    [Fact]
    public async Task Handle_NotIncludedInTotal_IsSkippedEntirelyAndNeverExcluded()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m, secondaryIncludedInTotal: false);
        SetupLatestRate(Secondary, null);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m);
        result.ExcludedWallets.Should().BeEmpty("кошелек не включен в общую сумму — он не «исключен из-за отсутствия курса», а изначально не участвует");
        result.ExcludedAccounts.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_HistoricalDate_UsesAccountBalanceOnDateAndHistoricalRate()
    {
        var date = new DateOnly(2026, 1, 1);
        var usd = Account(Secondary, 0m);
        SetupWallets(
            SingleAccountWallet(PrimaryWalletId, Primary, 0m, includeInTotal: true, isPrimary: true),
            Wallet(SecondaryWalletId, Secondary, includeInTotal: true, isPrimary: false, usd));
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(PrimaryAccount, date, Arg.Any<CancellationToken>()).Returns(50m);
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(usd.AccountId, date, Arg.Any<CancellationToken>()).Returns(20m);
        _exchangeRateLookup.GetHistoricalRateAsync(Secondary, Primary, date, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)(0.8m, date.AddDays(-1)));

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(date), CancellationToken.None);

        result!.Amount.Should().Be(50m + 20m * 0.8m);
        result.Date.Should().Be(date);
        result.RatesAsOfDate.Should().Be(date.AddDays(-1));
    }

    [Fact]
    public async Task Handle_DateBeforeAccountingStart_AccountBalanceIsZero_TotalIsZero()
    {
        var date = new DateOnly(2020, 1, 1);
        SetupWallets(primaryBalance: 0m, secondaryBalance: 0m);
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(Arg.Any<AccountId>(), date, Arg.Any<CancellationToken>()).Returns(0m);
        _exchangeRateLookup.GetHistoricalRateAsync(Secondary, Primary, date, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)(1m, date));

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(date), CancellationToken.None);

        result!.Amount.Should().Be(0m);
        result.ExcludedWallets.Should().BeEmpty();
    }

    // ---- ADR-0010 §7, B9: reserves of active funds reduce the current total (per account, ADR-0012 М3) ----

    [Fact]
    public async Task Handle_Current_WithReservesPerAccount_AmountIsFreeAndActualIsShownNextToIt()
    {
        var usd = Account(Secondary, 30m);
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true,
            Account(Primary, 100m, id: PrimaryAccount), usd));
        SetupLatestRate(Secondary, 0.5m);
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns(
        [
            new AccountReservation(PrimaryWalletId, PrimaryAccount, Primary, 40m),
            new AccountReservation(PrimaryWalletId, usd.AccountId, Secondary, 10m),
        ]);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.ActualAmount.Should().Be(100m + 30m * 0.5m);
        result.ReservedAmount.Should().Be(40m + 10m * 0.5m, "a USD reserve is converted by the USD account rate");
        result.FreeAmount.Should().Be(115m - 45m);
        result.Amount.Should().Be(result.FreeAmount!.Value, "B9: the headline total is the free amount");
    }

    [Fact]
    public async Task Handle_Current_ReserveOnAccountWithoutRate_IsLeftOutWithTheAccount()
    {
        var gbp = Account(Third, 30m);
        SetupWallets(Wallet(PrimaryWalletId, Primary, includeInTotal: true, isPrimary: true, Account(Primary, 100m), gbp));
        SetupLatestRate(Third, null);
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns(
            [new AccountReservation(PrimaryWalletId, gbp.AccountId, Third, 10m)]);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.ActualAmount.Should().Be(100m);
        result.ReservedAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_Current_ReserveOnWalletOutsideTotal_DoesNotReduceTheTotal()
    {
        SetupWallets(primaryBalance: 100m, secondaryBalance: 30m, secondaryIncludedInTotal: false);
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns(
            [new AccountReservation(SecondaryWalletId, SecondaryAccount, Secondary, 10m)]);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(Date: null), CancellationToken.None);

        result!.Amount.Should().Be(100m);
        result.ReservedAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_Historical_HasNoReserve_AmountIsActual()
    {
        var date = new DateOnly(2026, 1, 1);
        SetupWallets(primaryBalance: 0m, secondaryBalance: 0m, secondaryIncludedInTotal: false);
        _balanceOnDateLookup.GetAccountBalanceOnDateAsync(PrimaryAccount, date, Arg.Any<CancellationToken>()).Returns(70m);

        var result = await CreateHandler().Handle(new GetTotalAmountQuery(date), CancellationToken.None);

        result!.Amount.Should().Be(70m);
        result.ActualAmount.Should().Be(70m);
        result.ReservedAmount.Should().BeNull();
        result.FreeAmount.Should().BeNull();
        await _reservations.DidNotReceive().GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>());
    }
}

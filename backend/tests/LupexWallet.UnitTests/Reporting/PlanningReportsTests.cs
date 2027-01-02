using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Reporting.ReportingWalletBuilder;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// ADR-0010 §7 reports on mocked ports: cash-flow forecast (calculator and handler), free funds,
/// upcoming payments and the debts summary in the primary currency.
/// </summary>
public sealed class PlanningReportsTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Xyz = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId UsdWallet = WalletId.New();
    private static readonly WalletId Hidden = WalletId.New();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly DateOnly RateDate = Today.AddDays(-2);

    private readonly IWalletTotalsSource _wallets = Substitute.For<IWalletTotalsSource>();
    private readonly IPlannedOccurrencesSource _planned = Substitute.For<IPlannedOccurrencesSource>();
    private readonly IDebtObligationsLookup _debts = Substitute.For<IDebtObligationsLookup>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencies = Substitute.For<ICurrencyLookup>();
    private readonly IFundReservationsLookup _reservations = Substitute.For<IFundReservationsLookup>();

    public PlanningReportsTests()
    {
        SetupWallets(
            SingleAccountWallet(Main, Eur, 1000m, includeInTotal: true, isPrimary: true),
            SingleAccountWallet(UsdWallet, Usd, 100m, includeInTotal: true, isPrimary: false),
            SingleAccountWallet(Hidden, Eur, 500m, includeInTotal: false, isPrimary: false));
        _rates.GetLatestRateWithDateAsync(Usd, Eur, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)(0.5m, RateDate));
        _currencies.GetAsync(Xyz, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Xyz, "XYZ"));
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([]);
        _debts.ListUnpaidScheduleItemsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([]);
        _debts.ListOpenObligationsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private void SetupWallets(params WalletAccountsTotalInfo[] wallets) =>
        _wallets.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(wallets);

    private static ExpectedPlannedOccurrence Planned(DateOnly date, decimal signedAmount, CurrencyId? currency = null, WalletId? wallet = null) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), currency ?? Eur, wallet, signedAmount, IsOverdue: date < Today);

    private static int _position;

    private static UnpaidLoanScheduleItem LoanItem(DateOnly due, decimal outstanding, CurrencyId? currency = null) =>
        new(Guid.NewGuid(), "Кредит", "Банк", currency ?? Eur, due, outstanding, 0m, outstanding,
            due < Today ? "Overdue" : "Expected", due < Today, _position++);

    // ---- CashFlowForecastCalculator ----

    private static ForecastMovementDto Move(DateOnly date, decimal converted) =>
        new(MovementKinds.PlannedExpense, date, date, false, converted, Guid.Empty, converted, null, null, null, null);

    [Fact]
    public void Calculator_AppliesMovementsInDateOrder_AndMarksNegativePeriods()
    {
        var to = Today.AddDays(60);
        var projection = CashFlowForecastCalculator.Project(Today, to, 100m,
        [
            Move(Today.AddDays(10), -150m),
            Move(Today.AddDays(20), 80m),
            Move(Today.AddDays(40), -50m),
            Move(Today.AddDays(5), 0m),
        ]);

        projection.Days.Select(d => d.Date).Should().Equal(Today, Today.AddDays(5), Today.AddDays(10), Today.AddDays(20), Today.AddDays(40));
        projection.Days.Select(d => d.ExpectedBalance).Should().Equal(100m, 100m, -50m, 30m, -20m);
        projection.FirstNegativeDate.Should().Be(Today.AddDays(10));
        projection.MinBalance.Should().Be(-50m);
        projection.MinBalanceDate.Should().Be(Today.AddDays(10));
        projection.NegativePeriods.Should().Equal(
            new NegativePeriodDto(Today.AddDays(10), Today.AddDays(19)),
            new NegativePeriodDto(Today.AddDays(40), to));
        projection.EndBalance.Should().Be(-20m);
    }

    [Fact]
    public void Calculator_NoMovements_OnlyTodayAndNoNegative()
    {
        var projection = CashFlowForecastCalculator.Project(Today, Today.AddMonths(1), 10m, []);

        projection.Days.Should().ContainSingle().Which.ExpectedBalance.Should().Be(10m);
        projection.FirstNegativeDate.Should().BeNull();
        projection.NegativePeriods.Should().BeEmpty();
    }

    [Fact]
    public void Calculator_MovementsOutsideTheHorizon_AreIgnored()
    {
        var projection = CashFlowForecastCalculator.Project(Today, Today.AddDays(10), 10m, [Move(Today.AddDays(11), -100m)]);

        projection.EndBalance.Should().Be(10m);
    }

    // ---- GetCashFlowForecastQuery ----

    private GetCashFlowForecastQueryHandler ForecastHandler() => new(_wallets, _planned, _debts, _rates, _currencies, TestBusinessDate.Utc);

    [Fact]
    public async Task Forecast_StartIsIncludedWalletsConvertedByLatestRate()
    {
        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(3), CancellationToken.None);

        result!.StartBalance.Should().Be(1000m + 100m * 0.5m, "the wallet outside the total is not counted");
        result.CurrencyId.Should().Be(Eur.Value);
        result.To.Should().Be(Today.AddMonths(3));
        result.RatesAsOfDate.Should().Be(RateDate);
        result.Rates.Should().ContainSingle(r => r.FromCurrencyId == Usd.Value && r.Rate == 0.5m && r.Source == "Frankfurter");
        result.Assumptions.Should().Contain(a => a.Contains("будущие изменения курсов не учитываются"));
    }

    [Fact]
    public async Task Forecast_OverdueItemsLandOnToday_AndPlannedOfHiddenWalletIsSkipped()
    {
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
        [
            Planned(Today.AddDays(-3), -100m),
            Planned(Today.AddDays(5), -999m, wallet: Hidden),
            Planned(Today.AddDays(7), 40m, currency: Usd),
        ]);
        _debts.ListUnpaidScheduleItemsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
            [LoanItem(Today.AddDays(-10), 200m), LoanItem(Today.AddDays(20), 900m)]);

        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(1), CancellationToken.None);

        var today = result!.Days.Single(d => d.Date == Today);
        today.Movements.Should().HaveCount(2).And.OnlyContain(m => m.IsOverdue && m.OriginalDate < Today);
        today.ExpectedBalance.Should().Be(1050m - 300m);
        result.Days.Should().NotContain(d => d.Date == Today.AddDays(5));
        result.Days.Single(d => d.Date == Today.AddDays(7)).Movements.Single().ConvertedAmount.Should().Be(20m);
        result.Days.Single(d => d.Date == Today.AddDays(20)).ExpectedBalance.Should().Be(750m + 20m - 900m);
        result.FirstNegativeDate.Should().Be(Today.AddDays(20));
        result.MinBalance.Should().Be(-130m);
    }

    [Fact]
    public async Task Forecast_MovementWithoutRate_IsLeftOutAndReported()
    {
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
            [Planned(Today.AddDays(2), -10m, currency: Xyz)]);

        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(3), CancellationToken.None);

        result!.Days.Should().ContainSingle();
        result.MissingRates.Should().ContainSingle(m => m.CurrencyId == Xyz.Value && m.ItemCount == 1 && m.Reason == "Курс валюты XYZ недоступен.");
    }

    // ---- GetFreeFundsQuery ----

    [Fact]
    public async Task FreeFunds_PerWalletAndSummary_WithDeficit()
    {
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns(
        [
            new AccountReservation(Main, AccountId.OfMigratedWallet(Main), Eur, 1200m),
            new AccountReservation(UsdWallet, AccountId.OfMigratedWallet(UsdWallet), Usd, 40m),
        ]);

        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        var main = result!.Wallets.Single(w => w.WalletId == Main.Value);
        main.Free.Should().Be(-200m);
        main.Deficit.Should().Be(200m);
        result.Wallets.Single(w => w.WalletId == UsdWallet.Value).Free.Should().Be(60m);
        result.ActualAmount.Should().Be(1050m);
        result.ReservedAmount.Should().Be(1200m + 20m);
        result.FreeAmount.Should().Be(1050m - 1220m);
        result.DeficitAmount.Should().Be(200m);
        result.Wallets.Should().HaveCount(3, "all wallets are listed, the summary covers only the included ones");
    }

    [Fact]
    public async Task FreeFunds_MigratedWallet_HasOneAccountRowInDisplayCurrency()
    {
        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        var usd = result!.Wallets.Single(w => w.WalletId == UsdWallet.Value);
        usd.DisplayCurrencyId.Should().Be(Usd.Value);
        usd.Balance.Should().Be(100m, "a single-account wallet keeps its pre-stage-2 amounts in its own currency");
        usd.Accounts.Should().ContainSingle().Which.Should().Be(
            new AccountFreeFundsDto(UsdWallet.Value, Usd.Value, false, 100m, 0m, 100m, 0m));
        usd.ExcludedAccountIds.Should().BeEmpty();
    }

    [Fact]
    public async Task FreeFunds_PerAccount_WalletInDisplayCurrency_SurplusDoesNotCoverAnotherAccountsDeficit()
    {
        // Main: EUR 100 with a 300 EUR reserve, USD 1000 (archived, К8: still counted) with a 100 USD reserve.
        var eurAccount = Account(Eur, 100m);
        var usdAccount = Account(Usd, 1000m, archived: true);
        SetupWallets(Wallet(Main, Eur, includeInTotal: true, isPrimary: true, eurAccount, usdAccount));
        _reservations.GetReservedByAccountAsync(Arg.Any<IReadOnlyList<WalletAccountsTotalInfo>>(), Arg.Any<CancellationToken>()).Returns(
        [
            new AccountReservation(Main, eurAccount.AccountId, Eur, 300m),
            new AccountReservation(Main, usdAccount.AccountId, Usd, 100m),
        ]);

        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        var main = result!.Wallets.Single();
        main.Accounts.Should().Equal(
            new AccountFreeFundsDto(eurAccount.AccountId.Value, Eur.Value, false, 100m, 300m, -200m, 200m),
            new AccountFreeFundsDto(usdAccount.AccountId.Value, Usd.Value, true, 1000m, 100m, 900m, 0m));
        main.DisplayCurrencyId.Should().Be(Eur.Value);
        main.Balance.Should().Be(100m + 500m);
        main.Reserved.Should().Be(300m + 50m);
        main.Free.Should().Be(600m - 350m);
        main.Deficit.Should().Be(200m, "reserves are per account: the USD surplus does not cover the EUR shortage");
        result.DeficitAmount.Should().Be(200m);
        result.FreeAmount.Should().Be(250m);
    }

    [Fact]
    public async Task FreeFunds_WalletDisplayCurrencyDiffersFromPrimary_WalletRowUsesItsOwnDisplayCurrency()
    {
        SetupWallets(
            SingleAccountWallet(Main, Eur, 10m, includeInTotal: true, isPrimary: true),
            Wallet(UsdWallet, Usd, includeInTotal: true, isPrimary: false, Account(Eur, 10m), Account(Usd, 5m)));
        _rates.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)(2m, RateDate));

        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        var wallet = result!.Wallets.Single(w => w.WalletId == UsdWallet.Value);
        wallet.DisplayCurrencyId.Should().Be(Usd.Value);
        wallet.Balance.Should().Be(10m * 2m + 5m);
        result.ActualAmount.Should().Be(10m + 10m + 5m * 0.5m, "the summary is in the primary currency");
        result.Rates.Should().ContainSingle(r => r.FromCurrencyId == Usd.Value && r.ToCurrencyId == Eur.Value,
            "only the rates the summary applied are reported");
    }

    [Fact]
    public async Task FreeFunds_AccountWithoutRate_ExcludedFromWalletSumsAndSummaryWithReason()
    {
        var xyz = Account(Xyz, 7m);
        SetupWallets(Wallet(Main, Eur, includeInTotal: true, isPrimary: true, Account(Eur, 100m), xyz));

        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        var main = result!.Wallets.Single();
        main.Balance.Should().Be(100m);
        main.Accounts.Should().HaveCount(2, "the account is still listed in its own currency");
        main.ExcludedAccountIds.Should().Equal(xyz.AccountId.Value);
        result.ActualAmount.Should().Be(100m);
        result.ExcludedAccounts.Should().ContainSingle().Which.Should().Be(
            new ExcludedAccountDto(Main.Value, xyz.AccountId.Value, Xyz.Value, "Курс валюты XYZ недоступен."));
        result.ExcludedWallets.Should().BeEmpty();
    }

    [Fact]
    public async Task FreeFunds_WalletWhoseOnlyAccountHasNoRate_IsAlsoInExcludedWallets()
    {
        SetupWallets(
            SingleAccountWallet(Main, Eur, 100m, includeInTotal: true, isPrimary: true),
            SingleAccountWallet(UsdWallet, Xyz, 7m, includeInTotal: true, isPrimary: false));

        var result = await new GetFreeFundsQueryHandler(_wallets, _reservations, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetFreeFundsQuery(), CancellationToken.None);

        result!.ExcludedWallets.Should().ContainSingle(w => w.WalletId == UsdWallet.Value && w.Reason == "Курс валюты XYZ недоступен.");
        result.Wallets.Single(w => w.WalletId == UsdWallet.Value).Balance.Should().Be(7m, "in its own display currency no rate is needed");
    }

    // ---- GetCashFlowForecastQuery over accounts (ADR-0012) ----

    [Fact]
    public async Task Forecast_StartIsSumOfAccountsIncludingArchived()
    {
        SetupWallets(Wallet(Main, Eur, includeInTotal: true, isPrimary: true,
            Account(Eur, 100m), Account(Usd, 100m, archived: true)));

        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(3), CancellationToken.None);

        result!.StartBalance.Should().Be(100m + 50m);
        result.ExcludedWallets.Should().BeEmpty();
        result.MissingRates.Should().BeEmpty();
    }

    [Fact]
    public async Task Forecast_AccountWithoutRateInCountedWallet_IsReportedInMissingRates_PlannedOfWalletStays()
    {
        SetupWallets(Wallet(Main, Eur, includeInTotal: true, isPrimary: true, Account(Eur, 100m), Account(Xyz, 5m)));
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
            [Planned(Today.AddDays(2), -10m, wallet: Main)]);

        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(3), CancellationToken.None);

        result!.StartBalance.Should().Be(100m);
        result.ExcludedWallets.Should().BeEmpty();
        result.MissingRates.Should().ContainSingle(m => m.CurrencyId == Xyz.Value && m.ItemCount == 1);
        result.EndBalance.Should().Be(90m);
    }

    [Fact]
    public async Task Forecast_WalletWithoutAnyRatedAccount_IsExcludedAndItsPlannedSkipped()
    {
        SetupWallets(
            SingleAccountWallet(Main, Eur, 100m, includeInTotal: true, isPrimary: true),
            SingleAccountWallet(UsdWallet, Xyz, 5m, includeInTotal: true, isPrimary: false));
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
            [Planned(Today.AddDays(2), -10m, wallet: UsdWallet)]);

        var result = await ForecastHandler().Handle(new GetCashFlowForecastQuery(3), CancellationToken.None);

        result!.ExcludedWallets.Should().ContainSingle(w => w.WalletId == UsdWallet.Value && w.Reason == "Курс валюты XYZ недоступен.");
        result.MissingRates.Should().BeEmpty("a fully excluded wallet is reported once, as before stage 2");
        result.EndBalance.Should().Be(100m);
    }

    [Fact]
    public async Task Reports_CalculationCurrencyIsDisplayCurrencyOfPrimaryWallet()
    {
        SetupWallets(Wallet(Main, Usd, includeInTotal: true, isPrimary: true, Account(Eur, 10m)));
        _rates.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>())
            .Returns(((decimal Rate, DateOnly RatesAsOfDate)?)(2m, RateDate));

        var forecast = await ForecastHandler().Handle(new GetCashFlowForecastQuery(1), CancellationToken.None);
        var upcoming = await new GetUpcomingPaymentsQueryHandler(_wallets, _planned, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetUpcomingPaymentsQuery(), CancellationToken.None);
        var debts = await new GetDebtsSummaryQueryHandler(_wallets, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetDebtsSummaryQuery(), CancellationToken.None);

        forecast!.CurrencyId.Should().Be(Usd.Value);
        forecast.StartBalance.Should().Be(20m);
        upcoming!.CurrencyId.Should().Be(Usd.Value);
        debts!.CurrencyId.Should().Be(Usd.Value);
    }

    // ---- GetUpcomingPaymentsQuery ----

    [Fact]
    public async Task Upcoming_ExpensesAndLoanItems_IncomesExcluded_OverdueIncluded()
    {
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(
        [
            Planned(Today.AddDays(-1), -30m),
            Planned(Today.AddDays(3), 500m),
            Planned(Today.AddDays(4), -20m, currency: Usd),
        ]);
        _debts.ListUnpaidScheduleItemsAsync(Today.AddDays(30), Arg.Any<CancellationToken>()).Returns([LoanItem(Today.AddDays(10), 100m)]);

        var result = await new GetUpcomingPaymentsQueryHandler(_wallets, _planned, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetUpcomingPaymentsQuery(), CancellationToken.None);

        result!.Items.Select(i => i.Kind).Should().Equal(MovementKinds.PlannedExpense, MovementKinds.PlannedExpense, MovementKinds.LoanPayment);
        result.Items[0].IsOverdue.Should().BeTrue();
        result.Items[1].ConvertedAmount.Should().Be(10m);
        result.TotalAmount.Should().Be(30m + 10m + 100m);
        result.OverdueAmount.Should().Be(30m);
        result.To.Should().Be(Today.AddDays(30));
        await _planned.Received(1).ListExpectedAsync(
            Today.AddDays(-GetUpcomingPaymentsQuery.OverdueLookbackDays), Today.AddDays(30), Arg.Any<CancellationToken>());
    }

    // ---- GetDebtsSummaryQuery ----

    [Fact]
    public async Task DebtsSummary_OnlyLoans_ConvertsToPrimary_ItemsWithoutRateOutOfTotal()
    {
        _debts.ListOpenObligationsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new OpenObligation(Guid.NewGuid(), "Ипотека", "Банк", Eur, 1000m),
            new OpenObligation(Guid.NewGuid(), "Авто", "Банк", Usd, 50m),
            new OpenObligation(Guid.NewGuid(), "Рассрочка", "Магазин", Xyz, 7m),
        ]);

        var result = await new GetDebtsSummaryQueryHandler(_wallets, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetDebtsSummaryQuery(), CancellationToken.None);

        result!.TotalLoanRemainingAmount.Should().Be(1025m);
        result.LoanCount.Should().Be(3);
        result.Loans.Select(l => l.Name).Should().Equal("Ипотека", "Авто", "Рассрочка");
        result.Loans.Single(l => l.Name == "Рассрочка").ConvertedAmount.Should().BeNull();
        result.MissingRates.Should().ContainSingle(m => m.CurrencyId == Xyz.Value);
        result.RatesAsOfDate.Should().Be(RateDate);
    }
}

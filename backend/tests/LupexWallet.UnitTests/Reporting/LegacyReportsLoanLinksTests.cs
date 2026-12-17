using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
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
/// Release blocker #95, defect 1 (ADR-0020 §2, ADR-0022 §3): the legacy <c>cash-flow-forecast</c> and <c>upcoming-payments</c>
/// apply the shared plan ↔ loan attribution (<see cref="LoanLinkAttribution"/>) — Loan 1000 + Confirmed plan 1000 is one
/// payment of 1000; Rejected/Independent are independent flows; Pending keeps both and is partial only where both take part.
/// </summary>
public sealed class LegacyReportsLoanLinksTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Hidden = WalletId.New();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IWalletTotalsSource _wallets = Substitute.For<IWalletTotalsSource>();
    private readonly IPlannedOccurrencesSource _planned = Substitute.For<IPlannedOccurrencesSource>();
    private readonly IDebtObligationsLookup _debts = Substitute.For<IDebtObligationsLookup>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencies = Substitute.For<ICurrencyLookup>();

    public LegacyReportsLoanLinksTests()
    {
        _wallets.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            SingleAccountWallet(Main, Eur, 5000m, includeInTotal: true, isPrimary: true),
            SingleAccountWallet(Hidden, Eur, 500m, includeInTotal: false, isPrimary: false),
        ]);
    }

    private static ExpectedPlannedOccurrence Plan(
        DateOnly date, decimal remaining, LoanId? loan = null, PlanScheduleLoanLinkState? state = null, WalletId? wallet = null,
        PlannedTransactionId? id = null) =>
        new(id ?? PlannedTransactionId.New(), date, date, OperationTypeId.New(), Eur, wallet, -remaining, date < Today)
        {
            LoanId = loan,
            LoanLinkState = state,
        };

    private static int _position;

    private static UnpaidLoanScheduleItem LoanItem(LoanId loan, DateOnly due, decimal outstanding, string name = "Ипотека") =>
        new(loan.Value, name, Guid.NewGuid(), "Банк", Eur, due, outstanding, 0m, outstanding, due < Today ? "Overdue" : "Expected", due < Today, _position++);

    private void Given(IReadOnlyList<ExpectedPlannedOccurrence> planned, IReadOnlyList<UnpaidLoanScheduleItem> loans)
    {
        _planned.ListExpectedAsync(Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(planned);
        _debts.ListUnpaidScheduleItemsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(loans);
    }

    private Task<CashFlowForecastDto?> ForecastAsync() =>
        new GetCashFlowForecastQueryHandler(_wallets, _planned, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetCashFlowForecastQuery(1), CancellationToken.None);

    private Task<UpcomingPaymentsDto?> UpcomingAsync() =>
        new GetUpcomingPaymentsQueryHandler(_wallets, _planned, _debts, _rates, _currencies, TestBusinessDate.Utc)
            .Handle(new GetUpcomingPaymentsQuery(), CancellationToken.None);

    [Fact]
    public async Task Confirmed_plan_and_loan_1000_are_one_payment_of_1000_in_forecast_and_upcoming()
    {
        var loan = LoanId.New();
        Given([Plan(Today.AddDays(10), 1000m, loan, PlanScheduleLoanLinkState.Confirmed)], [LoanItem(loan, Today.AddDays(10), 1000m)]);

        var forecast = await ForecastAsync();
        var upcoming = await UpcomingAsync();

        forecast!.Days.SelectMany(d => d.Movements).Should().ContainSingle()
            .Which.Kind.Should().Be(MovementKinds.LoanPayment);
        forecast.EndBalance.Should().Be(4000m);
        forecast.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
        forecast.Assumptions.Should().NotContain(a => a.Contains("нельзя связать"));
        upcoming!.Items.Should().ContainSingle().Which.Kind.Should().Be(MovementKinds.LoanPayment);
        upcoming.TotalAmount.Should().Be(1000m);
        upcoming.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public async Task Confirmed_partially_executed_plan_remaining_is_not_a_second_payment()
    {
        // The plan was partly executed by a loan payment (allowed for Confirmed): its remaining 600 is still not a flow.
        var loan = LoanId.New();
        Given(
            [Plan(Today.AddDays(-2), 600m, loan, PlanScheduleLoanLinkState.Confirmed)],
            [LoanItem(loan, Today.AddDays(-2), 600m)]);

        var forecast = await ForecastAsync();
        var upcoming = await UpcomingAsync();

        forecast!.EndBalance.Should().Be(4400m);
        upcoming!.TotalAmount.Should().Be(600m);
        upcoming.OverdueAmount.Should().Be(600m);
    }

    [Theory]
    [InlineData(PlanScheduleLoanLinkState.Rejected)]
    [InlineData(PlanScheduleLoanLinkState.Independent)]
    public async Task Rejected_or_independent_link_keeps_two_independent_payments(PlanScheduleLoanLinkState state)
    {
        var loan = LoanId.New();
        Given([Plan(Today.AddDays(10), 1000m, loan, state)], [LoanItem(loan, Today.AddDays(10), 1000m)]);

        var forecast = await ForecastAsync();
        var upcoming = await UpcomingAsync();

        forecast!.EndBalance.Should().Be(3000m);
        forecast.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
        upcoming!.TotalAmount.Should().Be(2000m);
        upcoming.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public async Task Pending_link_keeps_both_payments_and_is_partial_where_both_take_part()
    {
        var loan = LoanId.New();
        Given([Plan(Today.AddDays(10), 1000m, loan, PlanScheduleLoanLinkState.Pending)], [LoanItem(loan, Today.AddDays(12), 1000m)]);

        var forecast = await ForecastAsync();
        var upcoming = await UpcomingAsync();

        forecast!.EndBalance.Should().Be(3000m);
        forecast.Coverage.Status.Should().Be(PlanCoverageStatus.Partial);
        forecast.Coverage.Reasons.Should().Equal("Возможный дубль кредита «Ипотека»");
        upcoming!.TotalAmount.Should().Be(2000m);
        upcoming.Coverage.Reasons.Should().Equal("Возможный дубль кредита «Ипотека»");
    }

    [Fact]
    public async Task Pending_link_without_a_loan_payment_in_the_window_is_complete()
    {
        var loan = LoanId.New();
        Given([Plan(Today.AddDays(10), 1000m, loan, PlanScheduleLoanLinkState.Pending)], []);

        (await ForecastAsync())!.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
        (await UpcomingAsync())!.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public async Task Pending_plan_of_a_wallet_outside_the_forecast_scope_does_not_make_the_forecast_partial()
    {
        var loan = LoanId.New();
        Given(
            [Plan(Today.AddDays(10), 1000m, loan, PlanScheduleLoanLinkState.Pending, wallet: Hidden)],
            [LoanItem(loan, Today.AddDays(12), 1000m)]);

        var forecast = await ForecastAsync();

        forecast!.EndBalance.Should().Be(4000m, "the plan of a wallet outside the total is not in the forecast");
        forecast.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }
}

using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Release blocker #95 (ADR-0020 §2–§4, ADR-0022): numeric oracles of the DoD on the pure <see cref="FinancialPlanCalculator"/>
/// (asOf 2026-12-12, calculation currency USD, EUR 1.10, XTS without a rate):
/// defect 2 — an excluded (not chosen) budget without a rate does not make the forecast partial;
/// defect 3 — a future reserve is released by a later linked payment in one chronological simulation by date, fund and account;
/// defect 4 — a Surplus contribution is bounded by the obligation-before-income checkpoints of R2 over the whole horizon.
/// </summary>
public sealed class FinancialPlanForecastConsistencyTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Second = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly AccountId SecondCash = AccountId.New();
    private static readonly AccountId EurCash = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 12);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanAccountInput Account(decimal balance, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, balance, 0m, D(1, 1, 2020));

    private static PlanFundInput Fund(string name, decimal remaining = 10000m, int createdDay = 1, LoanId? loan = null) =>
        new(FundId.New(), name, Usd, remaining, remaining, loan, new DateTimeOffset(2026, 1, createdDay, 0, 0, 0, TimeSpan.Zero));

    private static PlanOccurrenceInput Expense(
        DateOnly date, decimal amount, FundId? fund = null, WalletId? wallet = null, CurrencyId? currency = null, bool walletless = false,
        OperationTypeId? type = null) =>
        new(PlannedTransactionId.New(), date, date, type ?? OperationTypeId.New(), PlanDirection.Expense, currency ?? Usd,
            walletless ? null : wallet ?? Main, false, PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, [])
        {
            FundId = fund,
        };

    private static PlanOccurrenceInput Income(DateOnly date, decimal amount) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Income, Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static PlanReserveOccurrenceInput Reserve(
        PlanFundInput fund, DateOnly date, decimal amount, AccountId? account = null, WalletId? wallet = null, CurrencyId? currency = null) =>
        new(Guid.NewGuid(), fund.FundId, account ?? Cash, wallet ?? Main, currency ?? Usd, date, amount,
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

    private static PlanReserveOccurrenceInput Surplus(PlanFundInput fund, DateOnly date, int priority = 0) =>
        new(fund.FundId.Value, fund.FundId, Cash, Main, Usd, date, null, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero))
        {
            IsSurplus = true, IsStrategy = true, Strategy = "Surplus", Priority = priority,
        };

    private static PlanBudgetInput Budget(decimal limit, CurrencyId currency, BudgetId? id = null) =>
        new(id ?? BudgetId.New(), D(12, 1), currency, [new PlanBudgetCategoryInput(FoodCategory, "Продукты", limit, 0m, [Food])], 0m, 0);

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput>? accounts = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<PlanFundInput>? funds = null,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanReserveOccurrenceInput>? reserves = null,
        IEnumerable<PlanBudgetInput>? budgets = null,
        IEnumerable<PlanBudgetSelectionInput>? selections = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        DateOnly? to = null)
    {
        var accountList = (accounts ?? [Account(1000m)]).ToList();
        var from = D(12, 1);
        var end = to ?? D(12, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, end, AsOf)
            .SelectMany(d => accountList.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, from, end,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main, Second }, new HashSet<WalletId>()),
            accountList, closings, (occurrences ?? []).ToList(), (loans ?? []).ToList(), [], (allocations ?? []).ToList(),
            Budgets: (budgets ?? []).ToList(),
            Funds: (funds ?? []).ToList(),
            ReserveOccurrences: (reserves ?? []).ToList(),
            BudgetSelections: (selections ?? []).ToList());
        var rates = new PlanRateTable.Builder(Usd, AsOf).WithCode(NoRate, "XTS").WithLatest(Eur, 1.10m, AsOf).Build();
        return FinancialPlanCalculator.Calculate(input, rates);
    }

    private static PlanMetricCoverage Trajectory(FinancialPlanResult result, PlanMetric metric) =>
        result.TrajectoryCoverage.Single(c => c.Metric == metric);

    private static PlanForecastDay Day(FinancialPlanResult result, DateOnly date) => result.Forecast.Days.Single(d => d.Date == date);

    // ---- Defect 2: a budget left out of the month's choice without a rate does not block the chosen result ----

    [Fact]
    public void Not_chosen_budget_without_a_rate_does_not_make_the_forecast_or_the_trajectory_partial()
    {
        var usd = Budget(500m, Usd);
        var noRate = Budget(300m, NoRate);

        var result = Calculate(
            accounts: [Account(10000m)],
            occurrences: [Expense(D(12, 20), 100m, type: Food)],
            budgets: [usd, noRate],
            selections: [new PlanBudgetSelectionInput(D(12, 1), true, [usd.BudgetId], [], [])]);

        result.Totals.Forecast.BudgetExpense.Should().Be(400m, "the chosen USD budget: 500 − 100 planned");
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        result.Totals.StatusOf(PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
        Trajectory(result, PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        Trajectory(result, PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        result.Exclusions.Should().NotContain(e => e.Metrics.Contains(PlanMetric.Forecast));

        var daily = FinancialProjectionService.Project(new FinancialPlanView(result, ScopeOf(), true));
        daily.FreeCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Chosen_budget_without_a_rate_still_makes_the_forecast_partial()
    {
        var usd = Budget(500m, Usd);
        var noRate = Budget(300m, NoRate);

        var result = Calculate(
            accounts: [Account(10000m)],
            occurrences: [Expense(D(12, 20), 100m, type: Food)],
            budgets: [usd, noRate],
            selections: [new PlanBudgetSelectionInput(D(12, 1), true, [noRate.BudgetId], [], [])]);

        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
        Trajectory(result, PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Partial);
    }

    // ---- Defect 3: chronological reserve / release / cash ----

    [Fact]
    public void Future_reserve_400_is_released_by_a_later_linked_payment_400()
    {
        // Cash 1000, reserve 400 on 15.12, then a payment of the goal 400 on 20.12 → cash 600, reserved 0, free 600.
        var fund = Fund("Отпуск");

        var result = Calculate(
            funds: [fund],
            reserves: [Reserve(fund, D(12, 15), 400m)],
            occurrences: [Expense(D(12, 20), 400m, fund: fund.FundId)]);

        Day(result, D(12, 15)).Should().Match<PlanForecastDay>(d => d.CashClose == 1000m && d.ReservedClose == 400m && d.FreeClose == 600m,
            "a reserve is not an expense: cash stays");
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 600m && d.ReservedClose == 0m && d.FreeClose == 600m);
        var movement = result.Forecast.Movements.Single();
        movement.ReserveRelease.Should().Be(PlanReserveReleaseStatus.Released);
        movement.Releases.Should().ContainSingle(r => r.FundId == fund.FundId && r.AccountId == Cash && r.Amount.Amount == 400m);
        result.Totals.Balances.FreeEnd.Should().Be(600m);
        Trajectory(result, PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        result.Reserves.Funds.Single().Reserved.Amount.Should().Be(0m, "the real allocations are kept apart from the planned reserves");
        result.Reserves.PlannedReserves.Single().CoveredInAccountCurrency.Should().Be(400m);
    }

    [Fact]
    public void Partial_payment_releases_only_its_amount_of_the_future_reserve()
    {
        var fund = Fund("Отпуск");

        var result = Calculate(
            funds: [fund],
            reserves: [Reserve(fund, D(12, 15), 400m)],
            occurrences: [Expense(D(12, 20), 300m, fund: fund.FundId)]);

        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 700m && d.ReservedClose == 100m && d.FreeClose == 600m);
    }

    [Fact]
    public void Current_and_future_reserves_are_released_in_date_order_without_double_count()
    {
        // Allocation 100 now, +200 on 15.12; payments 250 on 14.12 and 250 on 20.12 → releases 100 and 200 (not 250 + 250).
        var fund = Fund("Ремонт");

        var result = Calculate(
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 100m, null)],
            reserves: [Reserve(fund, D(12, 15), 200m)],
            occurrences: [Expense(D(12, 14), 250m, fund: fund.FundId), Expense(D(12, 20), 250m, fund: fund.FundId)]);

        result.Forecast.Movements.Select(m => m.ReleasedConverted).Should().Equal(100m, 200m);
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 500m && d.ReservedClose == 0m && d.FreeClose == 500m);
    }

    [Fact]
    public void Long_chain_of_reserves_and_linked_payments_is_resolved_to_the_end()
    {
        // PR #101 review: cash 100; five reserves of 100 (13, 15, 17, 19, 21.12), each paid from the fund the next day and
        // refilled by an income of 100 the same day. Every release frees the money of the next reserve: all five are covered,
        // not only the first four (a fixed cap of passes left the fifth uncovered).
        var fund = Fund("Цепочка");
        var reserveDays = new[] { 13, 15, 17, 19, 21 };

        var result = Calculate(
            accounts: [Account(100m)],
            funds: [fund],
            reserves: reserveDays.Select(d => Reserve(fund, D(12, d), 100m)).ToList(),
            occurrences: reserveDays.SelectMany(d => new[] { Expense(D(12, d + 1), 100m, fund: fund.FundId), Income(D(12, d + 1), 100m) })
                .ToList());

        result.Reserves.PlannedReserves.Select(p => p.CoveredInAccountCurrency).Should().AllBeEquivalentTo(100m);
        result.Forecast.Movements.Where(m => m.Direction == PlanDirection.Expense).Select(m => m.ReleasedConverted)
            .Should().AllBeEquivalentTo(100m);
        Day(result, D(12, 22)).Should().Match<PlanForecastDay>(d => d.CashClose == 100m && d.ReservedClose == 0m && d.FreeClose == 100m);
    }

    [Fact]
    public void Payment_before_the_reserve_date_does_not_release_the_later_reserve()
    {
        var fund = Fund("Отпуск");

        var result = Calculate(
            funds: [fund],
            reserves: [Reserve(fund, D(12, 20), 400m)],
            occurrences: [Expense(D(12, 15), 400m, fund: fund.FundId)]);

        result.Forecast.Movements.Single().ReleasedConverted.Should().Be(0m);
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 600m && d.ReservedClose == 400m && d.FreeClose == 200m);
    }

    [Fact]
    public void Release_is_never_more_than_the_covered_part_of_the_reserve()
    {
        // Balance 250: the reserve 400 is covered only by 250, so the payment 400 releases 250.
        var fund = Fund("Отпуск");

        var result = Calculate(
            accounts: [Account(250m)],
            funds: [fund],
            reserves: [Reserve(fund, D(12, 15), 400m)],
            occurrences: [Expense(D(12, 20), 400m, fund: fund.FundId)]);

        result.Reserves.PlannedReserves.Single().CoveredInAccountCurrency.Should().Be(250m);
        result.Forecast.Movements.Single().ReleasedConverted.Should().Be(250m);
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == -150m && d.ReservedClose == 0m);
    }

    [Fact]
    public void Several_funds_and_accounts_release_only_the_reserve_of_the_payment_fund_on_the_payment_account()
    {
        var vacation = Fund("Отпуск", createdDay: 1);
        var car = Fund("Машина", createdDay: 2);

        var result = Calculate(
            accounts: [Account(1000m), Account(1000m, SecondCash, Second)],
            funds: [vacation, car],
            reserves:
            [
                Reserve(vacation, D(12, 15), 300m),
                Reserve(vacation, D(12, 15), 200m, SecondCash, Second),
                Reserve(car, D(12, 15), 500m),
            ],
            occurrences: [Expense(D(12, 20), 400m, fund: vacation.FundId, wallet: Second)]);

        var releases = result.Forecast.Movements.Single().Releases;
        releases.Should().ContainSingle().Which.Should().Match<PlanMovementRelease>(r =>
            r.FundId == vacation.FundId && r.AccountId == SecondCash && r.Amount.Amount == 200m);
        Day(result, D(12, 20)).ReservedClose.Should().Be(800m, "300 of the vacation on Cash and 500 of the car stay");
    }

    [Fact]
    public void Release_in_another_currency_is_valued_by_the_rate()
    {
        var fund = Fund("Отпуск");

        var result = Calculate(
            accounts: [Account(1000m), Account(1000m, EurCash, Main, Eur)],
            funds: [fund],
            reserves: [Reserve(fund, D(12, 15), 400m, EurCash, Main, Eur)],
            occurrences: [Expense(D(12, 20), 400m, fund: fund.FundId, currency: Eur)]);

        var movement = result.Forecast.Movements.Single();
        movement.Releases.Single().Amount.Amount.Should().Be(400m);
        movement.ReleasedConverted.Should().Be(440m);
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 2100m - 440m && d.ReservedClose == 0m);
    }

    [Fact]
    public void Linked_payment_without_a_known_account_does_not_release_the_future_reserve_and_free_is_partial()
    {
        var fund = Fund("Отпуск");

        var result = Calculate(
            funds: [fund],
            reserves: [Reserve(fund, D(12, 15), 400m)],
            occurrences: [Expense(D(12, 20), 400m, fund: fund.FundId, walletless: true)]);

        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.UnknownSource);
        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 600m && d.ReservedClose == 400m && d.FreeClose == 200m);
        Trajectory(result, PlanMetric.FreeBalance).Reasons.Should().Contain(FinancialPlanCalculator.UnknownReleaseReason);
        Trajectory(result, PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Loan_payment_releases_the_future_reserve_of_its_linked_fund()
    {
        var loanId = LoanId.New();
        var fund = Fund("На ипотеку", loan: loanId);
        var loan = new LoanScheduleInput(loanId, "Ипотека", Usd,
            [new LoanScheduleItemInput(1, D(12, 20), 400m, 400m, 0m, 0m, 400m, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)],
            0m, 0m, 0m, 0m, 0m)
        {
            DefaultWalletId = Main,
        };

        var result = Calculate(funds: [fund], reserves: [Reserve(fund, D(12, 15), 400m)], loans: [loan]);

        Day(result, D(12, 20)).Should().Match<PlanForecastDay>(d => d.CashClose == 600m && d.ReservedClose == 0m && d.FreeClose == 600m);
    }

    // ---- Defect 4: Surplus bounded by the intraday checkpoints (obligations before incomes) over the horizon ----

    [Fact]
    public void Surplus_is_0_when_an_obligation_before_the_income_of_the_same_day_needs_the_money()
    {
        // Free 100, Surplus 20.12, obligation 100 and income 100 on 25.12 → 0, although the close of the 25th stays 100.
        var fund = Fund("Отпуск");

        var result = Calculate(
            accounts: [Account(100m)],
            funds: [fund],
            reserves: [Surplus(fund, D(12, 20))],
            occurrences: [Expense(D(12, 25), 100m), Income(D(12, 25), 100m)]);

        var planned = result.Reserves.PlannedReserves.Single();
        planned.Required.Should().Be(0m);
        planned.Status.Should().Be(PlanPlannedReserveStatus.NoSurplus);
        Day(result, D(12, 25)).FreeClose.Should().Be(100m);
    }

    [Fact]
    public void Two_surplus_funds_share_one_amount_left_after_the_intraday_obligation()
    {
        // Free 300; 25.12 obligation 100 before income 100 → 200 available: 150 to the priority fund, 50 to the other.
        var first = Fund("Первая", 150m);
        var second = Fund("Вторая", 150m);

        var result = Calculate(
            accounts: [Account(300m)],
            funds: [first, second],
            reserves: [Surplus(second, D(12, 20), priority: 1), Surplus(first, D(12, 20), priority: 5)],
            occurrences: [Expense(D(12, 25), 100m), Income(D(12, 25), 100m)]);

        result.Reserves.PlannedReserves.Single(p => p.FundId == first.FundId).Required.Should().Be(150m);
        result.Reserves.PlannedReserves.Single(p => p.FundId == second.FundId).Required.Should().Be(50m);
    }

    [Fact]
    public void Earlier_surplus_keeps_money_for_an_obligation_after_the_next_surplus_date_within_the_horizon()
    {
        // Free 500; Surplus 13.12 and 20.12; rent 400 on 25.12 → the first contribution may not take what the rent needs.
        var fund = Fund("Отпуск");

        var result = Calculate(
            accounts: [Account(500m)],
            funds: [fund],
            reserves: [Surplus(fund, D(12, 13)), Surplus(fund, D(12, 20)) with { ReservePlanId = Guid.NewGuid() }],
            occurrences: [Expense(D(12, 25), 400m)]);

        result.Reserves.PlannedReserves.Sum(p => p.Required ?? 0m).Should().Be(100m);
        result.Totals.Balances.MinFree.Amount.Should().Be(0m, "no day of the horizon goes below zero");
    }

    private static PlanScopeInput ScopeOf() =>
        new(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main, Second }, new HashSet<WalletId>());
}

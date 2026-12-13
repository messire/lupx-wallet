using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R1b (issue #83, ADR-0020 §2/§8): explicit links plan ↔ loan and plan ↔ fund, the payment account of a fund release, the
/// loan ↔ expense type mapping, the month budget choice and necessary categories — numeric oracles of the DoD on synthetic
/// inputs of the pure <see cref="FinancialPlanCalculator"/> (fixed asOf 2026-12-06, calculation currency USD).
/// </summary>
public sealed class FinancialPlanLinksTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Second = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly AccountId SecondCash = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Rent = OperationTypeId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanAccountInput Account(decimal balance, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, balance, 0m, D(1, 1, 2020));

    private static PlanOccurrenceInput Plan(
        DateOnly date, decimal amount, OperationTypeId? type = null, WalletId? wallet = null, CurrencyId? currency = null,
        LoanId? loan = null, PlanLoanLinkState? state = null, FundId? fund = null, bool walletless = false) =>
        new(PlannedTransactionId.New(), date, date, type ?? Rent, PlanDirection.Expense, currency ?? Usd, walletless ? null : wallet ?? Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, [])
        {
            LinkedLoanId = loan,
            LoanLinkState = state,
            FundId = fund,
        };

    private static LoanScheduleInput Loan(
        LoanId id, DateOnly due, decimal amount, WalletId? defaultWallet = null, OperationTypeId? expenseType = null, string name = "Ипотека") =>
        new(id, name, Usd,
            [new LoanScheduleItemInput(1, due, amount, amount, 0m, 0m, amount, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)],
            0m, 0m, 0m, 0m, 0m)
        {
            DefaultWalletId = defaultWallet,
            ExpenseOperationTypeId = expenseType,
        };

    private static PlanFundInput Fund(string name, LoanId? loan = null, int createdDay = 1) =>
        new(FundId.New(), name, Usd, 1000m, 1000m, loan, new DateTimeOffset(2026, 1, createdDay, 0, 0, 0, TimeSpan.Zero));

    private static PlanBudgetInput Budget(decimal limit, decimal actual, DateOnly month, CurrencyId? currency = null, bool necessary = false, BudgetId? id = null) =>
        new(id ?? BudgetId.New(), month, currency ?? Usd,
            [new PlanBudgetCategoryInput(FoodCategory, "Продукты", limit, actual, [Food]) { IsNecessary = necessary }], 0m, 0);

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput>? accounts = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        IEnumerable<PlanFundInput>? funds = null,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanBudgetInput>? budgets = null,
        IEnumerable<PlanBudgetSelectionInput>? selections = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        DateOnly? from = null,
        DateOnly? to = null,
        IEnumerable<PlanReserveOccurrenceInput>? reserveOccurrences = null)
    {
        var accountList = (accounts ?? [Account(10000m)]).ToList();
        var f = from ?? D(12, 1);
        var t = to ?? D(12, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(f, t, AsOf)
            .SelectMany(d => accountList.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, f, t,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main, Second }, new HashSet<WalletId>()),
            accountList, closings, (occurrences ?? []).ToList(), (loans ?? []).ToList(), (ledger ?? []).ToList(),
            (allocations ?? []).ToList(),
            Budgets: (budgets ?? []).ToList(),
            Funds: (funds ?? []).ToList(),
            BudgetSelections: (selections ?? []).ToList(),
            ReserveOccurrences: (reserveOccurrences ?? []).ToList());
        var rates = new PlanRateTable.Builder(Usd, AsOf).WithCode(NoRate, "XTS").WithLatest(Eur, 1.10m, AsOf).Build();
        return FinancialPlanCalculator.Calculate(input, rates);
    }

    private static PlanCoverageStatus Status(IReadOnlyList<PlanMetricCoverage> coverage, PlanMetric metric) =>
        coverage.Single(c => c.Metric == metric).Status;

    // ---- DoD: loan 1000 + the linked plan 1000 → one flow ----

    [Fact]
    public void Confirmed_link_loan_1000_and_plan_1000_is_one_flow_of_1000()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: PlanLoanLinkState.Confirmed)],
            loans: [Loan(loanId, D(12, 20), 1000m)]);

        result.Forecast.Movements.Should().ContainSingle().Which.SourceType.Should().Be(PlanScheduleSourceType.LoanScheduleItem);
        result.Totals.Forecast.Expense.Should().Be(1000m);
        result.Totals.Balances.CashEnd.Should().Be(9000m);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- DoD: rent and a loan without a link → two flows, nothing blocked ----

    [Fact]
    public void Rent_and_loan_without_a_link_are_two_flows_and_the_trajectory_is_complete()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m)],
            loans: [Loan(loanId, D(12, 20), 1000m)]);

        result.Forecast.Movements.Should().HaveCount(2);
        result.Totals.Forecast.Expense.Should().Be(2000m);
        result.Totals.Balances.CashEnd.Should().Be(8000m);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
        Status(result.TrajectoryCoverage, PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    [Theory]
    [InlineData(PlanLoanLinkState.Rejected)]
    [InlineData(PlanLoanLinkState.Independent)]
    public void Rejected_or_independent_link_is_two_flows_without_partial(PlanLoanLinkState state)
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: state)],
            loans: [Loan(loanId, D(12, 22), 1000m)]);

        result.Totals.Forecast.Expense.Should().Be(2000m);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- DoD: Pending blocks only the affected period; Confirm/Reject remove the block ----

    [Fact]
    public void Pending_link_is_partial_only_in_the_month_where_both_flows_take_part()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: PlanLoanLinkState.Pending)],
            loans: [Loan(loanId, D(12, 22), 1000m)],
            to: D(1, 31, 2027));

        result.Totals.Forecast.Expense.Should().Be(2000m, "Pending — оба потока остаются, ничего не угадывается");
        var december = result.Months.Single(m => m.Month == "2026-12").Totals;
        var january = result.Months.Single(m => m.Month == "2027-01").Totals;
        december.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
        december.Coverage.Single(c => c.Metric == PlanMetric.Forecast).Reasons.Should().Contain("Возможный дубль кредита «Ипотека»");
        january.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Pending_link_outside_the_period_does_not_block_it()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: PlanLoanLinkState.Pending)],
            loans: [Loan(loanId, D(12, 22), 1000m)],
            from: D(1, 1, 2027), to: D(1, 31, 2027));

        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Pending_plan_and_loan_in_different_months_do_not_block_either()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: PlanLoanLinkState.Pending)],
            loans: [Loan(loanId, D(1, 15, 2027), 1000m)],
            to: D(1, 31, 2027));

        result.Months.Should().OnlyContain(m => m.Totals.StatusOf(PlanMetric.Forecast) == PlanCoverageStatus.Complete);
    }

    [Theory]
    [InlineData(PlanLoanLinkState.Confirmed, 1000)]
    [InlineData(PlanLoanLinkState.Rejected, 2000)]
    public void Confirm_or_reject_removes_the_block(PlanLoanLinkState state, int expense)
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 1000m, loan: loanId, state: state)],
            loans: [Loan(loanId, D(12, 22), 1000m)]);

        result.Totals.Forecast.Expense.Should().Be(expense);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- DoD: cash 1000, reserved 400, payment 400 with a known account → 600 / 0 / 600 ----

    [Fact]
    public void Fund_payment_400_on_the_known_account_gives_cash_600_reserved_0_free_600()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            accounts: [Account(1000m)],
            occurrences: [Plan(D(12, 20), 400m, fund: fund.FundId)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((600m, 0m, 600m));
        var movement = result.Forecast.Movements.Single();
        movement.ReserveRelease.Should().Be(PlanReserveReleaseStatus.Released);
        movement.Releases.Should().ContainSingle().Which.Should().Match<PlanMovementRelease>(
            r => r.FundId == fund.FundId && r.AccountId == Cash && r.Amount.Amount == 400m);
        var day = result.Forecast.Days.Single(d => d.Date == D(12, 20));
        (day.ReserveRelease, day.CashClose, day.ReservedClose, day.FreeClose).Should().Be((400m, 600m, 0m, 600m));
        Status(result.TrajectoryCoverage, PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Complete);
        result.Reserves.ReserveNotReleasedAssumption.Should().BeFalse();
    }

    [Fact]
    public void Loan_payment_with_a_default_wallet_releases_the_linked_fund_on_that_account()
    {
        var loanId = LoanId.New();
        var fund = Fund("На ипотеку", loanId);
        var result = Calculate(
            accounts: [Account(1000m)],
            loans: [Loan(loanId, D(12, 20), 400m, defaultWallet: Main)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, loanId)]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((600m, 0m, 600m));
        result.Reserves.UncertainReleases.Should().BeEmpty();
    }

    [Fact]
    public void Loan_payment_from_the_default_wallet_is_debited_before_a_later_reserve_plan_of_the_account()
    {
        // Balance 1000, reserve 400 for the loan; the payment 400 on the 20th releases it, so 600 is left on the account.
        // A reserve plan of 800 for another fund on the 25th is covered by 600 only, the rest is a shortfall.
        var loanId = LoanId.New();
        var loanFund = Fund("На ипотеку", loanId);
        var holiday = Fund("Отпуск", createdDay: 2);
        var result = Calculate(
            accounts: [Account(1000m)],
            loans: [Loan(loanId, D(12, 20), 400m, defaultWallet: Main)],
            funds: [loanFund, holiday],
            allocations: [new PlanFundAllocationInput(loanFund.FundId, Cash, 400m, loanId)],
            reserveOccurrences: [new PlanReserveOccurrenceInput(Guid.NewGuid(), holiday.FundId, Cash, Main, Usd, D(12, 25), 800m,
                new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero))]);

        var planned = result.Reserves.PlannedReserves.Should().ContainSingle().Subject;
        (planned.Reserved, planned.Shortfall).Should().Be((600m, 200m));
    }

    [Fact]
    public void Payment_smaller_than_the_reserve_releases_only_the_payment_and_free_loses_nothing()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            accounts: [Account(1000m)],
            occurrences: [Plan(D(12, 20), 150m, fund: fund.FundId)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((850m, 250m, 600m));
    }

    // ---- DoD: unknown account → no release; multi-account without spill; missing FX ----

    [Fact]
    public void Walletless_plan_releases_nothing_and_only_free_is_partial()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            accounts: [Account(1000m)],
            occurrences: [Plan(D(12, 20), 400m, walletless: true, fund: fund.FundId)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.UnknownSource);
        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((600m, 400m, 200m));
        Status(result.TrajectoryCoverage, PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Partial);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Wallet_without_an_account_in_the_payment_currency_releases_nothing()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            accounts: [Account(1000m)],
            occurrences: [Plan(D(12, 20), 100m, currency: Eur, fund: fund.FundId)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.UnknownSource);
        result.Totals.Balances.ReservedEnd.Should().Be(400m);
        result.Reserves.ReserveNotReleasedAssumption.Should().BeTrue();
    }

    [Fact]
    public void Reserve_on_another_account_is_not_spilled_into_the_release()
    {
        var fund = Fund("Отпуск");
        var result = Calculate(
            accounts: [Account(1000m), Account(500m, SecondCash, Second)],
            occurrences: [Plan(D(12, 20), 400m, fund: fund.FundId)],
            funds: [fund],
            allocations:
            [
                new PlanFundAllocationInput(fund.FundId, Cash, 300m, null),
                new PlanFundAllocationInput(fund.FundId, SecondCash, 100m, null),
            ]);

        var movement = result.Forecast.Movements.Single();
        movement.Releases.Should().ContainSingle().Which.Should().Match<PlanMovementRelease>(r => r.AccountId == Cash && r.Amount.Amount == 300m);
        var balances = result.Totals.Balances;
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be((1100m, 100m, 1000m));
    }

    [Fact]
    public void Payment_without_a_rate_is_excluded_and_releases_nothing()
    {
        var fund = Fund("Отпуск");
        var noRateAccount = AccountId.New();
        var result = Calculate(
            accounts: [Account(1000m), Account(500m, noRateAccount, Main, NoRate)],
            occurrences: [Plan(D(12, 20), 100m, currency: NoRate, fund: fund.FundId)],
            funds: [fund],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 400m, null)]);

        result.Forecast.Movements.Should().BeEmpty("сумма без курса не входит в траекторию");
        result.Totals.Balances.ReservedEnd.Should().Be(400m);
        Status(result.TrajectoryCoverage, PlanMetric.CashBalance).Should().Be(PlanCoverageStatus.Partial);
        result.Exclusions.Should().Contain(e => e.Item.SourceType == PlanExclusionSource.PlannedOccurrence);
    }

    // ---- DoD: budget 500, actual 100, plan 200 → estimate 200; loan ↔ expense type ----

    [Fact]
    public void Budget_500_actual_100_plan_200_gives_estimate_200()
    {
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 200m, type: Food)],
            budgets: [Budget(500m, 100m, D(12, 1))]);

        var category = result.Budgets.Single().Budgets.Single().Categories.Single();
        (category.Limit, category.Actual, category.RemainingPlannedExpense, category.Estimate).Should().Be((500m, 100m, (decimal?)200m, (decimal?)200m));
        category.EstimateInForecast.Should().BeTrue();
    }

    [Fact]
    public void Loan_mapped_to_the_expense_type_reduces_the_estimate_and_a_confirmed_plan_is_not_counted_twice()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            occurrences: [Plan(D(12, 20), 200m, type: Food, loan: loanId, state: PlanLoanLinkState.Confirmed)],
            loans: [Loan(loanId, D(12, 20), 200m, defaultWallet: Main, expenseType: Food)],
            budgets: [Budget(500m, 100m, D(12, 1))]);

        var category = result.Budgets.Single().Budgets.Single().Categories.Single();
        (category.RemainingPlannedExpense, category.Estimate).Should().Be(((decimal?)200m, (decimal?)200m));
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Loan_without_an_expense_type_makes_only_the_budget_coverage_partial()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            loans: [Loan(loanId, D(12, 20), 200m)],
            budgets: [Budget(500m, 100m, D(12, 1))]);

        var category = result.Budgets.Single().Budgets.Single().Categories.Single();
        category.Estimate.Should().Be(400m, "кредит без сопоставления не вычитается — нечего угадывать");
        var budgets = result.Totals.Coverage.Single(c => c.Metric == PlanMetric.Budgets);
        budgets.Status.Should().Be(PlanCoverageStatus.Partial);
        budgets.Reasons.Should().Contain("Кредит без типа расхода: «Ипотека»");
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- DoD: the month choice; overlap is not summed ----

    [Fact]
    public void Overlapping_budgets_without_a_choice_are_not_summed_and_are_partial()
    {
        var usd = Budget(500m, 0m, D(12, 1));
        var eur = Budget(300m, 0m, D(12, 1), Eur);
        var result = Calculate(
            budgets: [usd, eur],
            selections: [new PlanBudgetSelectionInput(D(12, 1), false, [usd.BudgetId, eur.BudgetId], [FoodCategory], [])]);

        var month = result.Budgets.Single();
        month.Selection.IsConflict.Should().BeTrue();
        month.Selection.ConflictCategoryIds.Should().Equal(FoodCategory);
        month.Budgets.SelectMany(b => b.Categories).Should().OnlyContain(c => c.IsConflict && !c.EstimateInForecast);
        result.Totals.Forecast.BudgetExpense.Should().Be(0m, "ни 500, ни 330, ни 830 — ничего не суммируется");
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Explicit_choice_uses_only_the_chosen_budget()
    {
        var usd = Budget(500m, 100m, D(12, 1));
        var eur = Budget(300m, 0m, D(12, 1), Eur);
        var result = Calculate(
            budgets: [usd, eur],
            selections: [new PlanBudgetSelectionInput(D(12, 1), true, [usd.BudgetId], [], [])]);

        var month = result.Budgets.Single();
        month.Selection.IsExplicit.Should().BeTrue();
        month.Budgets.Single(b => b.BudgetId == usd.BudgetId).IsSelected.Should().BeTrue();
        month.Budgets.Single(b => b.BudgetId == eur.BudgetId).IsSelected.Should().BeFalse();
        result.Totals.Forecast.BudgetExpense.Should().Be(400m);
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Deleted_chosen_budget_is_a_warning_not_partial()
    {
        var usd = Budget(500m, 100m, D(12, 1));
        var deleted = BudgetId.New();
        var result = Calculate(
            budgets: [usd],
            selections: [new PlanBudgetSelectionInput(D(12, 1), true, [usd.BudgetId], [], [deleted])]);

        result.Budgets.Single().Selection.MissingBudgetIds.Should().Equal(deleted);
        result.Assumptions.Should().Contain("Выбранный бюджет удалён — исключён");
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- DoD: «Продукты» necessary in December and in a new January budget without copying ----

    [Fact]
    public void Necessary_category_applies_to_every_month_and_changes_only_the_mandatory_trajectory()
    {
        var december = Budget(500m, 100m, D(12, 1), necessary: true);
        var january = Budget(310m, 0m, D(1, 1, 2027), necessary: true);
        var necessary = Calculate(budgets: [december, january], to: D(1, 31, 2027));
        var plain = Calculate(
            budgets: [Budget(500m, 100m, D(12, 1)), Budget(310m, 0m, D(1, 1, 2027))], to: D(1, 31, 2027));

        necessary.Budgets.SelectMany(m => m.Budgets).SelectMany(b => b.Categories).Should().OnlyContain(c => c.Necessary);
        plain.Budgets.SelectMany(m => m.Budgets).SelectMany(b => b.Categories).Should().OnlyContain(c => !c.Necessary);

        // Baseline is the same: the flag does not change cash/free.
        necessary.Totals.Balances.FreeEnd.Should().Be(plain.Totals.Balances.FreeEnd);
        necessary.Totals.Balances.FreeEnd.Should().Be(10000m - 400m - 310m);
        necessary.Forecast.Days.Should().OnlyContain(d => d.NecessaryBudgetOutflow == d.BudgetOutflow);
        plain.Forecast.Days.Should().OnlyContain(d => d.NecessaryBudgetOutflow == 0m);

        // Rolling (mandatory) trajectory: the necessary limits stay in it, the discretionary ones leave it.
        var withNecessary = FinancialProjectionService.Project(new FinancialPlanView(necessary, ScopeOf(), true));
        var withPlain = FinancialProjectionService.Project(new FinancialPlanView(plain, ScopeOf(), true));
        withNecessary.Days[^1].MandatoryFree.Should().Be(9290m);
        withPlain.Days[^1].MandatoryFree.Should().Be(10000m);
        withNecessary.Days[^1].Free.Should().Be(withPlain.Days[^1].Free);
    }

    private static PlanScopeInput ScopeOf() =>
        new(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main, Second }, new HashSet<WalletId>());
}

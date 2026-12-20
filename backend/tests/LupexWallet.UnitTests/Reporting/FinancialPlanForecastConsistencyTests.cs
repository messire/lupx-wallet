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

    private static PlanBudgetInput Budget(decimal limit, CurrencyId currency, BudgetId? id = null) =>
        new(id ?? BudgetId.New(), D(12, 1), currency, [new PlanBudgetCategoryInput(FoodCategory, "Продукты", limit, 0m, [Food])], 0m, 0);

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput>? accounts = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<PlanFundInput>? funds = null,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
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

    private static PlanScopeInput ScopeOf() =>
        new(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main, Second }, new HashSet<WalletId>());
}

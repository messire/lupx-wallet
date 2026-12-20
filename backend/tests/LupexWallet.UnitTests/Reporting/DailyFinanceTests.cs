using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R2 (issue #78, ADR-0020 §3): numeric oracles of the daily-finance read model of the main page over the shared projection
/// (pure <see cref="FinancialPlanCalculator"/> → <see cref="FinancialProjectionService.Project"/> →
/// <see cref="DailyFinanceCalculator"/>), scope SpendableIncluded, calculation currency USD. asOf 2026-12-12 unless a test says
/// otherwise: N = 20 days (12…31 December inclusive).
/// </summary>
public sealed class DailyFinanceTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 12);

    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly AccountId Second = AccountId.New();
    private static readonly AccountId Archived = AccountId.New();
    private static readonly AccountId Foreign = AccountId.New();
    private static readonly WalletId PiggyOut = WalletId.New();
    private static readonly AccountId PiggyOutAccount = AccountId.New();
    private static readonly WalletId PiggyIn = WalletId.New();
    private static readonly AccountId PiggyInAccount = AccountId.New();
    private static readonly WalletId ArchivedWallet = WalletId.New();
    private static readonly AccountId ArchivedWalletAccount = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanAccountInput Account(decimal balance, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null, bool archived = false) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, balance, 0m, D(1, 1, 2020), archived);

    private static PlanOccurrenceInput Plan(DateOnly date, decimal amount, PlanDirection direction = PlanDirection.Expense, FundId? fund = null,
        LoanId? loan = null, PlanLoanLinkState? state = null, bool walletless = false) =>
        new(PlannedTransactionId.New(), date, date, Food, direction, Usd, walletless ? null : Main, false, PlanItemStatus.Expected,
            amount, 0m, amount, 0m, 0m, [])
        {
            FundId = fund,
            LinkedLoanId = loan,
            LoanLinkState = state,
        };

    private static PlanLedgerOperationInput Expense(DateOnly date, decimal amount, AccountId? account = null, WalletId? wallet = null,
        CurrencyId? currency = null, OperationId? id = null, LoanId? loan = null, FundId? fund = null, params PlanPostingInput[] postings) =>
        new(id ?? OperationId.New(), PlanLedgerKind.Expense, date, currency ?? Usd, amount, Food,
            postings.Length > 0 ? postings : [new PlanPostingInput(account ?? Cash, wallet ?? Main, currency ?? Usd, -amount)],
            LoanId: loan, FundId: fund);

    private static PlanLedgerOperationInput Other(PlanLedgerKind kind, DateOnly date, decimal amount) =>
        new(OperationId.New(), kind, date, Usd, amount, null, [new PlanPostingInput(Cash, Main, Usd, -amount)]);

    private static IReadOnlyList<ScopeWallet> Wallets() =>
    [
        new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false), new(Second, false), new(Archived, true), new(Foreign, false)]),
        new(PiggyOut, IncludeInTotal: false, IsArchived: false, [new(PiggyOutAccount, false)]),
        new(PiggyIn, IncludeInTotal: true, IsArchived: false, [new(PiggyInAccount, false)]),
        new(ArchivedWallet, IncludeInTotal: true, IsArchived: true, [new(ArchivedWalletAccount, false)]),
    ];

    private static PlanRateTable Rates(DateOnly asOf) => new PlanRateTable.Builder(Usd, asOf).WithCode(NoRate, "XTS").Build();

    private static FinancialPlanResult Plan(
        DateOnly asOf, DateOnly from, DateOnly to, IReadOnlyList<PlanAccountInput> accounts, IEnumerable<PlanOccurrenceInput>? occurrences,
        IEnumerable<LoanScheduleInput>? loans, IEnumerable<PlanLedgerOperationInput>? ledger, IEnumerable<PlanFundAllocationInput>? allocations,
        IEnumerable<PlanFundInput>? funds, IEnumerable<PlanBudgetInput>? budgets)
    {
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, asOf)
            .SelectMany(d => accounts.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var actualTo = to < asOf ? to : asOf;
        var input = new FinancialPlanInput(
            asOf, from, to, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), accounts, closings,
            (occurrences ?? []).ToList(), (loans ?? []).ToList(),
            (ledger ?? []).Where(o => o.OperationDate >= from && o.OperationDate <= actualTo).ToList(),
            (allocations ?? []).ToList(),
            Budgets: (budgets ?? []).ToList(),
            Funds: (funds ?? []).ToList());
        return FinancialPlanCalculator.Calculate(input, Rates(asOf));
    }

    /// <summary>The same steps as <see cref="GetDailyFinanceQueryHandler"/>: the month projection, the week tail, the calculator.</summary>
    private static (DailyFinanceResult Daily, FinancialPlanResult Plan) Calculate(
        IEnumerable<PlanAccountInput>? accounts = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanFundInput>? funds = null,
        IEnumerable<PlanBudgetInput>? budgets = null,
        DateOnly? asOf = null,
        decimal? total = null,
        decimal? assignedBudget = null)
    {
        var date = asOf ?? AsOf;
        var accountList = (accounts ?? [Account(1600m)]).ToList();
        var ledgerList = (ledger ?? []).ToList();
        var monthStart = new DateOnly(date.Year, date.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var plan = Plan(date, monthStart, monthEnd, accountList, occurrences, loans, ledgerList, allocations, funds, budgets);
        var projection = FinancialProjectionService.Project(
            new FinancialPlanView(plan, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), true));
        var facts = plan.Actual.ToList();
        var weekStart = DailyFinanceCalculator.WeekStart(date);
        if (weekStart < monthStart)
        {
            facts.AddRange(Plan(date, weekStart, monthStart.AddDays(-1), accountList, [], [], ledgerList, [], [], []).Actual);
        }

        var daily = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, facts, new DailyFinanceTotalBalance(total ?? projection.Now.Cash, []))
            {
                AssignedDailyBudget = assignedBudget,
            });
        return (daily, plan);
    }

    // ---- DoD: free 1600, 20 days, no obligations → 80 ----

    [Fact]
    public void Free_1600_twenty_days_without_obligations_gives_80()
    {
        var (daily, _) = Calculate();

        daily.DaysLeft.Should().Be(20);
        daily.MonthEnd.Should().Be(D(12, 31));
        daily.DailyLimit.Amount.Should().Be(80m);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.Trajectory);
        daily.DailyLimit.LimitingDate.Should().Be(D(12, 31));
        daily.DailyLimit.Deficit.Should().Be(0m);
        daily.DailyLimit.Coverage.Status.Should().Be(PlanCoverageStatus.Complete);
        daily.FreeEnd.Should().Be(1600m);
        daily.AvailableToMonthEnd.Should().Be(1600m);
        daily.Balances.Free.Should().Be(1600m);
        daily.Scope.Should().Be(PlanScopeKind.SpendableIncluded);
    }

    // ---- DoD: 100 already spent today, free 1500 → 75, not subtracted again ----

    [Fact]
    public void Spent_100_today_with_free_1500_gives_75_without_subtracting_today_again()
    {
        var (daily, _) = Calculate(accounts: [Account(1500m)], ledger: [Expense(AsOf, 100m)]);

        daily.DailyLimit.Amount.Should().Be(75m);
        daily.Spending.Today.Should().Be(100m);
        daily.Spending.Week.Should().Be(100m);
        daily.Spending.Month.Should().Be(100m);
        daily.FreeEnd.Should().Be(1500m);
    }

    // ---- DoD: free 100, income 1000 in 5 days → the limit does not exceed the bound before the income ----

    [Fact]
    public void Free_100_and_income_1000_in_five_days_is_limited_by_the_days_before_the_income()
    {
        var (daily, _) = Calculate(accounts: [Account(100m)], occurrences: [Plan(AsOf.AddDays(5), 1000m, PlanDirection.Income)]);

        // Six control points before the income (5 days + the income day before the income arrives): 100/6, rounded down.
        daily.DailyLimit.Amount.Should().Be(16.66666666m);
        daily.DailyLimit.Amount.Should().BeLessThanOrEqualTo(100m / 5);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.Trajectory);
        daily.DailyLimit.LimitingDate.Should().Be(AsOf.AddDays(5));
        daily.FreeEnd.Should().Be(1100m);
        daily.AvailableToMonthEnd.Should().Be(1100m);
    }

    [Fact]
    public void Obligation_paid_from_its_reserve_is_counted_once_and_the_release_is_not_duplicated()
    {
        var fund = new PlanFundInput(FundId.New(), "Отпуск", Usd, 1000m, 700m, null, DateTimeOffset.UnixEpoch);
        var (daily, plan) = Calculate(
            accounts: [Account(400m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 300m, null)],
            funds: [fund],
            occurrences: [Plan(D(12, 15), 300m, fund: fund.FundId)]);

        plan.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.Released);
        daily.Balances.Free.Should().Be(100m);
        daily.FreeEnd.Should().Be(100m); // cash 100, reserved 0
        daily.DailyLimit.Amount.Should().Be(5m); // 100 / 20: the payment costs free nothing, it is not subtracted twice
        daily.AvailableToMonthEnd.Should().Be(100m);
    }

    // ---- DoD: intraday oracle ----

    [Fact]
    public void Obligation_100_before_salary_1000_today_gives_limit_0_while_the_day_closes_positive()
    {
        var (daily, _) = Calculate(
            accounts: [Account(100m)],
            occurrences: [Plan(AsOf, 100m), Plan(AsOf, 1000m, PlanDirection.Income)]);

        daily.DailyLimit.Amount.Should().Be(0m);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.Trajectory);
        daily.DailyLimit.LimitingDate.Should().Be(AsOf);
        daily.DailyLimit.Deficit.Should().Be(0m);
        // Closing free is used for the rest of the month.
        daily.FreeEnd.Should().Be(1000m);
        daily.AvailableToMonthEnd.Should().Be(1000m);
    }

    // ---- DoD: last day of the month ----

    [Fact]
    public void Last_day_of_the_month_has_one_day_left()
    {
        var (daily, _) = Calculate(accounts: [Account(500m)], ledger: [Expense(D(12, 31), 40m), Expense(D(12, 28), 10m)], asOf: D(12, 31));

        daily.DaysLeft.Should().Be(1);
        daily.DailyLimit.Amount.Should().Be(500m);
        daily.Spending.Today.Should().Be(40m);
        daily.Spending.WeekStart.Should().Be(D(12, 28));
        daily.Spending.Week.Should().Be(50m);
    }

    // ---- DoD: ISO week across the year boundary ----

    [Fact]
    public void Iso_week_across_the_year_boundary_takes_the_december_days_of_the_week()
    {
        var newYear = D(1, 1, 2027); // Friday; the ISO week started on Monday 28 December 2026
        var (daily, _) = Calculate(
            accounts: [Account(3000m)],
            asOf: newYear,
            ledger: [Expense(D(12, 27), 1000m), Expense(D(12, 28), 50m), Expense(D(12, 31), 30m), Expense(newYear, 20m)]);

        daily.Spending.WeekStart.Should().Be(D(12, 28));
        daily.Spending.MonthStart.Should().Be(newYear);
        daily.Spending.Today.Should().Be(20m);
        daily.Spending.Week.Should().Be(100m);
        daily.Spending.Month.Should().Be(20m);
        daily.DaysLeft.Should().Be(31);
    }

    [Fact]
    public void Iso_week_across_a_month_boundary_starts_on_monday_of_the_previous_month()
    {
        var (daily, _) = Calculate(asOf: D(12, 2), ledger: [Expense(D(11, 29), 7m), Expense(D(11, 30), 5m), Expense(D(12, 1), 3m)]);

        daily.Spending.WeekStart.Should().Be(D(11, 30));
        daily.Spending.Week.Should().Be(8m);
        daily.Spending.Month.Should().Be(3m);
        daily.Spending.Today.Should().Be(0m);
    }

    // ---- DoD: negative balance and a negative trajectory ----

    [Fact]
    public void Negative_balance_gives_limit_0_and_the_deficit()
    {
        var (daily, _) = Calculate(accounts: [Account(-200m)]);

        daily.Balances.Free.Should().Be(-200m);
        daily.Balances.Deficit.Should().Be(0m); // no reserve: a negative balance is not a reserve deficit
        daily.DailyLimit.Amount.Should().Be(0m);
        daily.DailyLimit.Deficit.Should().Be(200m);
        daily.FreeEnd.Should().Be(-200m);
        daily.AvailableToMonthEnd.Should().Be(0m);
    }

    [Fact]
    public void Reserve_above_the_balance_is_a_reserve_deficit_and_the_limit_is_0()
    {
        var (daily, _) = Calculate(accounts: [Account(100m)], allocations: [new PlanFundAllocationInput(FundId.New(), Cash, 300m, null)]);

        (daily.Balances.Cash, daily.Balances.Reserved, daily.Balances.Free, daily.Balances.Deficit).Should().Be((100m, 300m, -200m, 200m));
        daily.DailyLimit.Amount.Should().Be(0m);
        daily.DailyLimit.Deficit.Should().Be(200m);
    }

    [Fact]
    public void Obligation_above_free_later_in_the_month_gives_limit_0_and_the_deficit_on_its_date()
    {
        var (daily, _) = Calculate(accounts: [Account(300m)], occurrences: [Plan(D(12, 20), 500m)]);

        daily.DailyLimit.Amount.Should().Be(0m);
        daily.DailyLimit.LimitingDate.Should().Be(D(12, 20));
        daily.DailyLimit.Deficit.Should().Be(200m);
        daily.FreeEnd.Should().Be(-200m);
        daily.AvailableToMonthEnd.Should().Be(0m);
    }

    // ---- DoD: missing FX ----

    [Fact]
    public void Account_without_a_rate_makes_free_partial_and_the_limit_null()
    {
        var (daily, _) = Calculate(accounts: [Account(1000m), Account(500m, Foreign, currency: NoRate)]);

        daily.Balances.Free.Should().Be(1000m);
        daily.Balances.FreeCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.Balances.FreeCoverage.Reasons.Should().Contain("Счета без курса не учтены");
        daily.DailyLimit.Amount.Should().BeNull();
        daily.DailyLimit.Coverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.FreeEndCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Expense_without_a_rate_is_not_valued_at_zero_and_makes_spending_partial()
    {
        var (daily, _) = Calculate(
            accounts: [Account(1000m), Account(500m, Foreign, currency: NoRate)],
            ledger: [Expense(AsOf, 70m), Expense(AsOf, 30m, Foreign, currency: NoRate)]);

        daily.Spending.Today.Should().Be(70m);
        daily.Spending.Coverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.Spending.Coverage.Reasons.Should().ContainSingle().Which.Should().Contain("1");
    }

    // ---- DoD: no primary wallet — setup, not zeros ----

    [Fact]
    public async Task No_primary_wallet_is_a_setup_answer_not_zeros()
    {
        var projection = Substitute.For<IFinancialProjectionService>();
        projection.ProjectAsync(Arg.Any<ProjectionRequest>(), Arg.Any<CancellationToken>())
            .Returns(new FinancialProjectionOutcome(null, null, true));
        var handler = Handler(projection);

        var result = await handler.Handle(new GetDailyFinanceQuery(), CancellationToken.None);

        result.PrimaryWalletMissing.Should().BeTrue();
        result.Result.Should().BeNull();
        await projection.Received(1).ProjectAsync(
            Arg.Is<ProjectionRequest>(r => r.Scope == PlanScopeKind.SpendableIncluded && r.CurrencyId == null && r.To == null), Arg.Any<CancellationToken>());
    }

    private static GetDailyFinanceQueryHandler Handler(IFinancialProjectionService projection) =>
        new(projection, Substitute.For<ISender>(), Substitute.For<IWalletScopeSource>(), Substitute.For<IExchangeRateLookup>(), Substitute.For<ICurrencyLookup>());

    // ---- #138: the calculation currency of the card ----

    [Fact]
    public async Task Requested_currency_goes_to_the_projection_and_an_unknown_one_is_a_validation_error()
    {
        var currency = Guid.NewGuid();
        var projection = Substitute.For<IFinancialProjectionService>();
        projection.ProjectAsync(Arg.Any<ProjectionRequest>(), Arg.Any<CancellationToken>())
            .Returns(new FinancialProjectionOutcome(null, "Валюта расчёта currencyId неизвестна или неактивна.", false));

        var result = await Handler(projection).Handle(new GetDailyFinanceQuery(currency), CancellationToken.None);

        result.ValidationError.Should().Be("Валюта расчёта currencyId неизвестна или неактивна.");
        result.Result.Should().BeNull();
        result.PrimaryWalletMissing.Should().BeFalse();
        await projection.Received(1).ProjectAsync(
            Arg.Is<ProjectionRequest>(r => r.Scope == PlanScopeKind.SpendableIncluded && r.CurrencyId == currency), Arg.Any<CancellationToken>());
    }

    // ---- DoD: archived and excluded accounts; the piggy bank «in total» counts less its reserves ----

    [Fact]
    public void Archived_and_excluded_accounts_are_outside_while_the_included_piggy_bank_counts_less_its_reserve()
    {
        var fund = FundId.New();
        var (daily, _) = Calculate(
            accounts:
            [
                Account(1000m),
                Account(200m, Archived, archived: true),
                Account(7000m, PiggyOutAccount, PiggyOut),
                Account(50m, PiggyInAccount, PiggyIn),
                Account(300m, ArchivedWalletAccount, ArchivedWallet, archived: true),
            ],
            allocations: [new PlanFundAllocationInput(fund, PiggyInAccount, 20m, null)],
            ledger:
            [
                Expense(AsOf, 10m),
                Expense(AsOf, 500m, Archived),
                Expense(AsOf, 600m, PiggyOutAccount, PiggyOut),
                Expense(AsOf, 5m, PiggyInAccount, PiggyIn),
            ],
            total: 1550m);

        daily.Balances.Total.Should().Be(1550m); // IncludedInTotal (total-amount), given by the caller
        daily.Balances.Cash.Should().Be(1050m);
        daily.Balances.Reserved.Should().Be(20m);
        daily.Balances.Free.Should().Be(1030m);
        daily.Balances.Deficit.Should().Be(0m);
        daily.Spending.Today.Should().Be(15m);
        daily.DailyLimit.Amount.Should().Be(51.5m); // 1030 / 20
    }

    // ---- DoD: an expense with several postings is one fact; loan payments and fund spendings are expenses ----

    [Fact]
    public void Expense_with_several_postings_is_one_fact()
    {
        var id = OperationId.New();
        var split = Expense(AsOf, 100m, id: id, postings: [new PlanPostingInput(Cash, Main, Usd, -60m), new PlanPostingInput(Second, Main, Usd, -40m)]);
        var (daily, _) = Calculate(accounts: [Account(1000m), Account(500m, Second)], ledger: [split, split with { LoanId = LoanId.New() }]);

        daily.Spending.Today.Should().Be(100m);
        daily.Spending.Month.Should().Be(100m);
    }

    [Fact]
    public void Loan_payments_and_fund_spendings_are_expenses_transfers_and_corrections_are_not()
    {
        var (daily, _) = Calculate(
            accounts: [Account(5000m)],
            ledger:
            [
                Expense(D(12, 10), 200m, loan: LoanId.New()),
                Expense(D(12, 11), 50m, fund: FundId.New()),
                Other(PlanLedgerKind.Transfer, D(12, 11), 500m),
                Other(PlanLedgerKind.DeltaAdjustment, D(12, 11), -30m),
                Other(PlanLedgerKind.StatedBalanceCorrection, D(12, 11), -40m),
            ]);

        daily.Spending.Month.Should().Be(250m);
        daily.Spending.Week.Should().Be(250m); // Monday 7 December
        daily.Spending.Today.Should().Be(0m);
    }

    // ---- Budgets: discretionary is not an obligation; necessary joins the mandatory trajectory ----

    private static PlanBudgetInput Budget(decimal limit, bool necessary) =>
        new(BudgetId.New(), D(12, 1), Usd, [new PlanBudgetCategoryInput(FoodCategory, "Продукты", limit, 0m, [Food]) { IsNecessary = necessary }], 0m, 0);

    [Fact]
    public void Discretionary_budget_lowers_free_end_but_not_the_limit_or_the_rest_for_life()
    {
        var (daily, _) = Calculate(budgets: [Budget(400m, necessary: false)]);

        daily.FreeEnd.Should().Be(1200m); // every accepted forecast expense
        daily.AvailableToMonthEnd.Should().Be(1600m);
        daily.DailyLimit.Amount.Should().Be(80m);
    }

    [Fact]
    public void Necessary_budget_is_in_the_mandatory_trajectory()
    {
        var (daily, _) = Calculate(budgets: [Budget(400m, necessary: true)]);

        daily.FreeEnd.Should().Be(1200m);
        daily.AvailableToMonthEnd.Should().Be(1200m);
        daily.DailyLimit.Amount.Should().Be(60m); // (1600 − 20·k)/k is lowest at k = 20
    }

    // ---- R4 extension point: B ----

    [Fact]
    public void Assigned_budget_of_an_active_plan_bounds_the_limit_and_the_rest_for_life()
    {
        var (daily, _) = Calculate(assignedBudget: 600m);

        daily.DailyLimit.Amount.Should().Be(30m);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.AssignedBudget);
        daily.DailyLimit.LimitingDate.Should().BeNull();
        daily.AvailableToMonthEnd.Should().Be(600m);
        daily.FreeEnd.Should().Be(1600m);
    }

    // ---- R1b links: a possible duplicate blocks the limit; an unknown release account is a lower bound ----

    [Fact]
    public void Pending_loan_duplicate_makes_the_limit_null()
    {
        var loan = LoanId.New();
        var (daily, _) = Calculate(
            occurrences: [Plan(D(12, 20), 300m, loan: loan, state: PlanLoanLinkState.Pending)],
            loans:
            [
                new LoanScheduleInput(loan, "Ипотека", Usd,
                    [new LoanScheduleItemInput(1, D(12, 20), 300m, 300m, 0m, 0m, 300m, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)],
                    0m, 0m, 0m, 0m, 0m),
            ]);

        daily.DailyLimit.Amount.Should().BeNull();
        daily.DailyLimit.Coverage.Reasons.Should().Contain(r => r.Contains("Возможный дубль"));
        daily.FreeEnd.Should().Be(1000m);
    }

    [Fact]
    public void Unknown_release_account_keeps_a_conservative_limit_with_partial_coverage()
    {
        var fund = new PlanFundInput(FundId.New(), "Отпуск", Usd, 1000m, 700m, null, DateTimeOffset.UnixEpoch);
        var (daily, _) = Calculate(
            accounts: [Account(400m)],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 300m, null)],
            funds: [fund],
            occurrences: [Plan(D(12, 15), 300m, fund: fund.FundId, walletless: true)]);

        daily.DailyLimit.Coverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.DailyLimit.Coverage.Reasons.Should().Contain(FinancialPlanCalculator.UnknownReleaseReason);
        daily.DailyLimit.Amount.Should().Be(0m); // reserve not released: 100 − 300 → lower bound below zero
        daily.DailyLimit.Deficit.Should().Be(200m);
    }

    // ---- The same freeEnd as the financial plan ----

    [Fact]
    public void Free_end_is_the_closing_free_of_the_financial_plan()
    {
        var (daily, plan) = Calculate(
            accounts: [Account(2000m)],
            occurrences: [Plan(D(12, 15), 700m), Plan(D(12, 25), 300m, PlanDirection.Income)],
            budgets: [Budget(900m, necessary: false)]); // estimate 900 − 700 planned = 200

        daily.FreeEnd.Should().Be(plan.Totals.Balances.FreeEnd!.Value);
        daily.FreeEnd.Should().Be(1400m);
        daily.AvailableToMonthEnd.Should().Be(1600m);
    }
}

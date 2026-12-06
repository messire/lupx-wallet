using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// P1.10 (ADR-0017 §11): строки матрицы, дневные агрегаты календаря, итоги по планам, непривязанные движения —
/// суммы позиций равны агрегатам по области, месяцу и периоду (asOf 2026-12-06, валюта расчёта USD).
/// </summary>
public sealed class FinancialPlanBreakdownTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Other = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Salary = OperationTypeId.New();
    private static readonly OperationTypeId Rent = OperationTypeId.New();
    private static readonly LoanId LoanA = LoanId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanRateTable Rates() =>
        new PlanRateTable.Builder(Usd, AsOf).WithCode(NoRate, "XTS").WithLatest(Eur, 1.10m, AsOf).Build();

    private static PlanOccurrenceInput Occ(
        DateOnly date, decimal planned, OperationTypeId type, PlanDirection direction = PlanDirection.Expense,
        CurrencyId? currency = null, decimal executed = 0m, WalletId? wallet = null, bool walletless = false,
        PlannedTransactionId? planId = null) =>
        new(
            planId ?? PlannedTransactionId.New(), date, date, type, direction, currency ?? Usd,
            walletless ? null : wallet ?? Main, false,
            executed >= planned ? PlanItemStatus.Executed : PlanItemStatus.Expected,
            planned, Math.Min(executed, planned), Math.Max(0m, planned - executed), 0m, Math.Max(0m, executed - planned), []);

    private static FinancialPlanInput Input(
        DateOnly from, DateOnly to, IEnumerable<PlanOccurrenceInput> occurrences, IEnumerable<LoanScheduleInput>? loans = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null, PlanScopeInput? scope = null)
    {
        var account = new PlanAccountInput(Cash, Main, Usd, 1000m, 0m, D(1, 1, 2020));
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, AsOf)
            .ToDictionary(d => new PlanAccountDate(Cash, d), _ => 1000m);
        return new FinancialPlanInput(
            AsOf, from, to,
            scope ?? new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Other }),
            [account], closings, occurrences.ToList(), (loans ?? []).ToList(), (ledger ?? []).ToList(), []);
    }

    private static LoanScheduleInput Loan(params (int Position, DateOnly Due, decimal Amount, decimal Paid)[] items) =>
        new(LoanA, "Кредит", Usd,
            items.Select(i => new LoanScheduleItemInput(
                i.Position, i.Due, i.Amount, i.Amount, 0m, i.Paid, i.Amount - i.Paid, 0m,
                i.Paid >= i.Amount ? PlanItemStatus.Paid : PlanItemStatus.Expected,
                i.Paid >= i.Amount ? PlanItemStatus.Paid : PlanItemStatus.Expected)).ToList(),
            0m, 0m, 0m, 0m, 0m);

    private static PlanLedgerOperationInput Fact(
        PlanLedgerKind kind, DateOnly date, decimal amount, OperationTypeId type, LoanId? loan = null) =>
        new(OperationId.New(), kind, date, Usd, amount, type,
            [new PlanPostingInput(Cash, Main, Usd, kind == PlanLedgerKind.Income ? amount : -amount)], LoanId: loan);

    private static FinancialPlanResult TwoMonths()
    {
        var rentPlan = PlannedTransactionId.New();
        return FinancialPlanCalculator.Calculate(
            Input(
                D(12, 1), D(1, 31, 2027),
                [
                    Occ(D(12, 31), 4000m, Salary, PlanDirection.Income),
                    Occ(D(12, 2), 500m, Rent, executed: 500m, planId: rentPlan),
                    Occ(D(1, 2, 2027), 500m, Rent, planId: rentPlan),
                    Occ(D(12, 27), 650m, Rent, currency: Eur),
                    Occ(D(12, 20), 99m, Rent, currency: NoRate),
                    Occ(D(12, 15), 70m, Rent, wallet: Other),
                    Occ(D(11, 20), 30m, Rent),
                ],
                [Loan((1, D(12, 17), 300m, 100m), (2, D(1, 17, 2027), 300m, 0m))],
                [
                    Fact(PlanLedgerKind.Expense, D(12, 2), 500m, Rent),
                    Fact(PlanLedgerKind.Expense, D(12, 3), 100m, Rent, LoanA),
                    Fact(PlanLedgerKind.Income, D(12, 4), 50m, Salary),
                ]),
            Rates());
    }

    [Fact]
    public void Month_rows_add_up_to_the_month_totals()
    {
        var result = TwoMonths();

        foreach (var month in result.Months)
        {
            var totals = month.Totals;
            foreach (var direction in new[] { PlanDirection.Income, PlanDirection.Expense })
            {
                var rows = month.Rows.Where(r => r.Direction == direction).ToList();
                var income = direction == PlanDirection.Income;
                rows.Sum(r => r.Assigned).Should().Be(income ? totals.Schedule.AssignedIncome : totals.Schedule.AssignedExpense);
                rows.Sum(r => r.Executed).Should().Be(income ? totals.Schedule.ExecutedIncome : totals.Schedule.ExecutedExpense);
                rows.Sum(r => r.Remaining).Should().Be(income ? totals.Schedule.RemainingIncome : totals.Schedule.RemainingExpense);
                rows.Sum(r => r.Actual).Should().Be(income ? totals.Actual.Income : totals.Actual.Expense);
                rows.Sum(r => r.Forecast).Should().Be(income ? totals.Forecast.Income : totals.Forecast.Expense);
            }
        }
    }

    [Fact]
    public void Loan_payment_is_in_the_loan_row_not_in_the_row_of_its_operation_type()
    {
        var december = TwoMonths().Months[0];

        var loanRow = december.Rows.Single(r => r.GroupKind == PlanRowGroupKind.Loan);
        (loanRow.LoanId, loanRow.Assigned, loanRow.Executed, loanRow.Remaining, loanRow.Actual, loanRow.Forecast)
            .Should().Be((LoanA, 300m, 100m, 200m, 100m, 200m));

        var rentRow = december.Rows.Single(r => r.GroupKind == PlanRowGroupKind.OperationType && r.OperationTypeId == Rent);
        rentRow.Actual.Should().Be(500m, "the loan payment of 100 is shown only in the loan row");
        // 500 executed + 650 EUR × 1.10; the item without a rate (99 XTS) and the plan outside the scope are not in the row.
        rentRow.Assigned.Should().Be(1215m);
        // Forecast of December: 715 (27.12) + overdue 30 from November carried to asOf.
        rentRow.Forecast.Should().Be(745m);
    }

    [Fact]
    public void Calendar_days_and_plans_add_up_to_the_period_schedule()
    {
        var result = TwoMonths();
        var days = result.Scheduled.Days;

        days.Should().BeInAscendingOrder(d => d.Date);
        days.Select(d => d.Date).Should().NotContain(D(12, 15), "the plan of a wallet outside the scope is only in outsideScope");
        days.Single(d => d.Date == D(12, 20)).Should().Match<PlanScheduleDay>(d => d.ItemCount == 1 && d.ExcludedItemCount == 1);
        days.Sum(d => d.Totals.AssignedExpense).Should().Be(result.Totals.Schedule.AssignedExpense);
        days.Sum(d => d.Totals.RemainingExpense).Should().Be(result.Totals.Schedule.RemainingExpense);
        days.Sum(d => d.Totals.AssignedIncome).Should().Be(result.Totals.Schedule.AssignedIncome);

        var loanAssigned = result.Scheduled.Items.Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem)
            .Sum(i => i.Assigned.ConvertedAmount!.Value);
        result.Scheduled.ByPlan.Sum(p => p.Totals.AssignedExpense).Should().Be(result.Totals.Schedule.AssignedExpense - loanAssigned);
        result.Scheduled.ByPlan.Where(p => p.Totals.AssignedExpense == 1000m).Should().ContainSingle("the rent plan of December and January");
        result.Scheduled.OutsideScope.AssignedExpense.Should().Be(70m);
    }

    [Fact]
    public void Wallets_scope_lists_unassigned_movements_outside_the_trajectory()
    {
        var scope = new PlanScopeInput(PlanScopeKind.Wallets, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Other });
        var result = FinancialPlanCalculator.Calculate(
            Input(
                D(12, 1), D(12, 31),
                [Occ(D(12, 10), 200m, Rent), Occ(D(12, 12), 40m, Rent, walletless: true)],
                [Loan((1, D(12, 17), 300m, 0m))],
                scope: scope),
            Rates());

        var unassigned = result.Forecast.Movements.Where(m => m.ScopeMembership == PlanScopeMembership.Unassigned).ToList();
        unassigned.Select(m => m.Amount.ConvertedAmount).Should().BeEquivalentTo(new decimal?[] { 40m, 300m });
        result.Totals.Forecast.Expense.Should().Be(200m, "unassigned movements are not in the trajectory of the chosen wallets");
        result.Forecast.Days.Sum(d => d.Outflow).Should().Be(200m);
        result.Totals.Balances.CashEnd.Should().Be(800m);
        result.Scheduled.Unassigned.RemainingExpense.Should().Be(340m);
        result.Months[0].Rows.Sum(r => r.Forecast).Should().Be(200m);
    }
}

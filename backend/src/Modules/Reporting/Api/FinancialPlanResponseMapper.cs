using System.Globalization;
using LupexWallet.Reporting.Application;

namespace LupexWallet.Reporting.Api;

/// <summary>
/// Отображение результата <see cref="FinancialPlanCalculator"/> в контракт FinancialPlan (docs/api/openapi.yaml):
/// перечисления — именами, суммы — строками без округления (ADR-0005), convertedAmount — в валюте расчёта.
/// </summary>
internal static class FinancialPlanResponseMapper
{
    public static FinancialPlanResponse ToResponse(FinancialPlanView view)
    {
        var plan = view.Plan;
        var target = plan.CurrencyId.Value;

        MoneyResponse M(decimal amount) => new(amount.ToString(CultureInfo.InvariantCulture), target);

        MoneyResponse? N(decimal? amount) => amount is { } a ? M(a) : null;

        FinancialPlanAmountResponse A(PlanAmount amount, Guid currencyId) => new(
            new MoneyResponse(amount.Amount.ToString(CultureInfo.InvariantCulture), currencyId),
            N(amount.ConvertedAmount),
            amount.ValuationDate,
            amount.RateBasis.ToString());

        FinancialPlanScheduleTotalsResponse Schedule(PlanScheduleTotals t) => new(
            M(t.AssignedIncome), M(t.AssignedExpense), M(t.CancelledIncome), M(t.CancelledExpense), M(t.LoanOverLimit),
            M(t.ActiveIncome), M(t.ActiveExpense), M(t.NetPlannedFlow), M(t.ExecutedIncome), M(t.ExecutedExpense),
            M(t.OverpaidIncome), M(t.OverpaidExpense), M(t.RemainingIncome), M(t.RemainingExpense),
            M(t.OverdueIncome), M(t.OverdueExpense));

        FinancialPlanTotalsResponse Totals(PlanTotals t) => new(
            Schedule(t.Schedule),
            new FinancialPlanActualTotalsResponse(
                M(t.Actual.Income), M(t.Actual.Expense), M(t.Actual.IncomeHistorical), M(t.Actual.ExpenseHistorical)),
            new FinancialPlanForecastTotalsResponse(
                M(t.Forecast.Income), M(t.Forecast.Expense), M(t.Forecast.BudgetExpense), M(t.Forecast.ExpectedIncome),
                M(t.Forecast.ExpectedExpense), M(t.Forecast.CarriedOverdueIncome), M(t.Forecast.CarriedOverdueExpense),
                M(t.Forecast.PlannedReserve), M(t.Forecast.PlannedReserveShortfall)),
            new FinancialPlanBalancesResponse(
                t.Balances.StartBasis.ToString(), t.Balances.EndBasis.ToString(),
                N(t.Balances.CashStart), N(t.Balances.CashEnd), N(t.Balances.ReservedStart), N(t.Balances.ReservedEnd),
                N(t.Balances.FreeStart), N(t.Balances.FreeEnd), N(t.Balances.OtherCashChanges),
                new FinancialPlanDatedAmountResponse(N(t.Balances.MinCash.Amount), t.Balances.MinCash.Date),
                new FinancialPlanDatedAmountResponse(N(t.Balances.MinFree.Amount), t.Balances.MinFree.Date),
                t.Balances.FirstNegativeCashDate, t.Balances.FirstNegativeFreeDate)
            {
                ReservedStartReason = t.Balances.ReservedStartReason is { } r ? FinancialPlanCoverageReasonResponse.Of(r) : null,
            },
            t.Coverage.Select(c => new FinancialPlanMetricCoverageResponse(c.Metric.ToString(), c.Status.ToString(), c.Reasons)
            {
                Details = FinancialPlanCoverageReasonResponse.Of(c.Details),
            }).ToList());

        FinancialPlanScheduleItemResponse Item(PlanScheduleItemResult i)
        {
            var currency = i.CurrencyId.Value;
            return new FinancialPlanScheduleItemResponse(
                i.SourceType.ToString(), i.Direction.ToString(), i.PlannedTransactionId?.Value, i.OccurrenceDate, i.LoanId?.Value,
                i.LoanName, i.Position, i.OperationTypeId?.Value, i.WalletId?.Value, i.ScopeMembership.ToString(),
                i.OriginalDate, i.EffectiveDate, i.ProjectionDate, i.Status.ToString(), i.OriginalStatus?.ToString(),
                i.IsOverdue, i.PlanFinished, i.IsMoved, i.IsAmountChanged,
                A(i.OriginalAmount, currency), A(i.Assigned, currency), A(i.Executed, currency), A(i.Remaining, currency),
                A(i.Cancelled, currency), A(i.Overpaid, currency), A(i.OverLimit, currency),
                i.Executions.Select(e => new FinancialPlanExecutionResponse(e.OperationId.Value, e.OperationDate, A(e.Amount, currency), e.IsCounted)).ToList());
        }

        return new FinancialPlanResponse(
            plan.AsOf,
            plan.From,
            plan.To,
            plan.Timeframe.ToString(),
            target,
            new FinancialPlanScopeResponse(
                view.Scope.Kind.ToString(),
                view.Scope.WalletIds.Select(w => w.Value).ToList(),
                view.Scope.OutsideWalletIds.Select(w => w.Value).ToList(),
                view.UsesCurrentInclusionFlags),
            new FinancialPlanPositionResponse(plan.Position.Date, M(plan.Position.Cash), M(plan.Position.Reserved), M(plan.Position.Free)),
            Totals(plan.Totals),
            plan.Months.Select(m => new FinancialPlanMonthResponse(
                m.Month, m.From, m.To, m.Timeframe.ToString(), Totals(m.Totals),
                m.Rows.Select(r => new FinancialPlanMonthRowResponse(
                    r.GroupKind.ToString(), r.Direction.ToString(), r.OperationTypeId?.Value, r.LoanId?.Value, r.ExpenseCategoryId?.Value,
                    M(r.Assigned), M(r.Executed), M(r.Remaining), M(r.Actual), M(r.Forecast))).ToList()))
                .ToList(),
            new FinancialPlanScheduledResponse(
                plan.Scheduled.Items.Select(Item).ToList(),
                plan.Scheduled.Days.Select(d => new FinancialPlanScheduleDayResponse(d.Date, Schedule(d.Totals), d.ItemCount, d.ExcludedItemCount)).ToList(),
                plan.Scheduled.ByPlan.Select(p => new FinancialPlanSchedulePlanTotalsResponse(p.PlannedTransactionId.Value, Schedule(p.Totals), p.ExcludedItemCount)).ToList(),
                Schedule(plan.Scheduled.OutsideScope),
                Schedule(plan.Scheduled.Unassigned),
                plan.Scheduled.UndatedLoanObligations.Select(u =>
                {
                    var currency = u.CurrencyId.Value;
                    return new FinancialPlanUndatedLoanObligationResponse(
                        u.LoanId.Value, u.LoanName, A(u.Unscheduled, currency), A(u.UnscheduledPaid, currency),
                        A(u.UnscheduledRemaining, currency), A(u.Overpaid, currency));
                }).ToList()),
            new FinancialPlanActualResponse(plan.Actual.Select(a => new FinancialPlanActualItemResponse(
                a.OperationId.Value, a.Kind.ToString(), a.OperationTypeId?.Value, a.OperationDate, a.WalletId.Value,
                A(a.Amount, a.CurrencyId.Value), A(a.AmountHistorical, a.CurrencyId.Value),
                a.PlannedTransactionId?.Value, a.OccurrenceDate, a.LoanId?.Value, a.FundId?.Value)).ToList()),
            new FinancialPlanForecastResponse(
                plan.Forecast.StartDate,
                plan.Forecast.Movements.Select(m => new FinancialPlanForecastMovementResponse(
                    m.SourceType.ToString(), m.Direction.ToString(), m.PlannedTransactionId?.Value, m.OccurrenceDate, m.LoanId?.Value,
                    m.Position, m.OperationTypeId?.Value, m.WalletId?.Value, m.ScopeMembership.ToString(), m.OriginalDate, m.EffectiveDate, m.ProjectionDate,
                    m.IsOverdue, A(m.Amount, m.CurrencyId.Value),
                    new FinancialPlanReserveReleaseResponse(
                        m.ReserveRelease.ToString(),
                        m.Releases.Select(r => new FinancialPlanReserveReleaseItemResponse(
                            r.FundId.Value, r.AccountId.Value, A(r.Amount, m.CurrencyId.Value))
                        {
                            AllocationId = r.AllocationId,
                            PositionAmount = r.PositionAmount is { } nominal && r.PositionCurrencyId is { } currency
                                ? new MoneyResponse(nominal.ToString(System.Globalization.CultureInfo.InvariantCulture), currency.Value)
                                : null,
                        }).ToList())
                    {
                        MissingRates = m.ReleaseMissingRates.Select(x => new ReserveMissingRateResponse(
                            x.FromCurrencyId.Value, x.ToCurrencyId.Value,
                            new MoneyResponse(x.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture), x.FromCurrencyId.Value))).ToList(),
                    })).ToList(),
                plan.Forecast.Days.Select(d => new FinancialPlanForecastDayResponse(
                    d.Date, M(d.Inflow), M(d.Outflow), M(d.BudgetOutflow), M(d.PlannedReserve), M(d.CashClose), M(d.ReservedClose), M(d.FreeClose),
                    d.IsCashNegative, d.IsFreeNegative, M(d.ReserveRelease))).ToList()),
            new FinancialPlanReservesResponse(
                plan.Reserves.Available,
                plan.Reserves.Funds.Select(f => new FinancialPlanReserveFundResponse(
                    f.FundId.Value, f.Name, f.LinkedLoanId?.Value,
                    A(f.Target, f.CurrencyId.Value), A(f.RemainingToTarget, f.CurrencyId.Value), A(f.Reserved, f.CurrencyId.Value),
                    N(f.ReservedInScope))).ToList(),
                plan.Reserves.PlannedReserves.Select(p => new FinancialPlanPlannedReserveResponse(
                    p.ReservePlanId, p.FundId.Value, p.FundName, p.AccountId?.Value, p.WalletId?.Value, p.Date,
                    A(p.Amount, p.CurrencyId.Value), N(p.Reserved), N(p.Shortfall), p.Status.ToString())
                {
                    OriginalDate = p.OriginalDate,
                    Strategy = p.Strategy,
                    Priority = p.Priority,
                }).ToList(),
                plan.Reserves.UncertainReleases.Select(u => new FinancialPlanUncertainReleaseResponse(
                    u.LoanId.Value, u.Position, u.ProjectionDate, u.FundIds.Select(f => f.Value).ToList(), M(u.PotentialRelease))).ToList(),
                plan.Reserves.ReserveNotReleasedAssumption),
            new FinancialPlanBudgetsResponse(plan.Budgets.Select(month => new FinancialPlanBudgetMonthResponse(
                month.Month,
                month.Budgets.Select(b =>
                {
                    var currency = b.CurrencyId.Value;
                    MoneyResponse B(decimal amount) => new(amount.ToString(CultureInfo.InvariantCulture), currency);
                    MoneyResponse? BN(decimal? amount) => amount is { } a ? B(a) : null;
                    return new FinancialPlanBudgetResponse(
                        b.BudgetId.Value,
                        currency,
                        b.Categories.Select(c => new FinancialPlanBudgetCategoryResponse(
                            c.ExpenseCategoryId.Value, c.Name, B(c.Limit), B(c.Actual), B(c.Remaining), BN(c.RemainingPlannedExpense),
                            c.IsOverspent, c.IsPlanAboveRemaining, BN(c.Estimate), c.EstimateFrom, c.EstimateTo, c.EstimateInForecast,
                            B(c.RemainingToSpend), BN(c.RemainingPerDay), c.RemainingDays, c.Necessary, c.IsConflict)).ToList(),
                        B(b.UnbudgetedActual),
                        b.ExcludedOperationCount,
                        b.IsSelected);
                }).ToList(),
                new FinancialPlanBudgetMonthSelectionResponse(
                    month.Selection.IsExplicit,
                    month.Selection.IsConflict,
                    month.Selection.ConflictCategoryIds.Select(c => c.Value).ToList(),
                    month.Selection.MissingBudgetIds.Select(x => x.Value).ToList()))).ToList()),
            plan.Reconciliation is { } r
                ? new FinancialPlanReconciliationResponse(
                    r.From, r.To, M(r.Opening), M(r.Closing), M(r.Income), M(r.Expense),
                    r.Lines.Select(l => new FinancialPlanReconciliationLineResponse(
                        l.Kind.ToString(), M(l.Amount), l.OperationIds.Select(o => o.Value).ToList(), l.AccountIds.Select(a => a.Value).ToList())).ToList())
                : null,
            plan.Exclusions.Select(e => FinancialPlanExclusionResponse.Of(e, plan.CurrencyId)).ToList(),
            plan.LatestRatesAsOfDate,
            plan.RateSource,
            plan.Rates.Select(x => new FinancialPlanAppliedRateResponse(
                x.FromCurrencyId.Value, x.ToCurrencyId.Value, x.Rate.ToString(CultureInfo.InvariantCulture), x.RateDate, x.Basis.ToString(), x.Source)).ToList(),
            plan.Assumptions,
            plan.TypeBranches.Select(b => new FinancialPlanTypeBranchResponse(
                b.OperationTypeId.Value, b.ParentId?.Value, b.Direction.ToString(), M(b.Own), M(b.Branch))).ToList())
        {
            DebtQueue = FinancialPlanMatrixResponseMapper.DebtQueue(plan.DebtQueue),
        };
    }
}

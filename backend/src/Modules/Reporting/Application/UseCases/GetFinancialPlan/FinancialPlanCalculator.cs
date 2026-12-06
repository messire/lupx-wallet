using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Pure part of FinancialPlanProjection (ADR-0017 §2–§7): over already read owner data
/// (<see cref="FinancialPlanInput"/>) and the rates of the request (<see cref="PlanRateTable"/>) builds the
/// schedule, the actual cash flow, the cash trajectory, balances, reconciliation and coverage of the period
/// and of every calendar month. No clock (asOf is in the input), no I/O, decimal without rounding (ADR-0005).
/// <para>
/// Schedule, loan and execution rules are the owners' (Planning, Debts): the calculator takes assigned /
/// executed / remaining / cancelled / overpaid / overLimit as given, checks their identities, values them and
/// adds them up. The cash trajectory reuses the rules of <see cref="CashFlowForecastCalculator"/>: asOf is
/// always a point, minimum over day-end balances, an overdue item is moved to asOf exactly once.
/// </para>
/// </summary>
public static class FinancialPlanCalculator
{
    /// <summary>Overdue window of planned occurrences in the trajectory (compatible policy, ADR-0017 §2; B4b pending).</summary>
    public const int DefaultOverdueWindowDays = 366;

    /// <summary>
    /// Days whose account closings the calculator reads (besides asOf): the day before every month start not
    /// after asOf, and the last day of every month part not after asOf.
    /// </summary>
    public static IReadOnlyList<DateOnly> RequiredClosingDates(DateOnly from, DateOnly to, DateOnly asOf)
    {
        var dates = new SortedSet<DateOnly>();
        foreach (var (a, b) in Segments(from, to).Prepend((from, to)))
        {
            if (a <= asOf)
            {
                dates.Add(a.AddDays(-1));
                dates.Add(b < asOf ? b : asOf);
            }
        }

        return dates.ToList();
    }

    /// <summary>Timeframe of [from, to] relative to asOf (ADR-0017 §2).</summary>
    public static PlanTimeframe TimeframeOf(DateOnly from, DateOnly to, DateOnly asOf) =>
        to < asOf ? PlanTimeframe.Past : from > asOf ? PlanTimeframe.Future : PlanTimeframe.Current;

    public static FinancialPlanResult Calculate(FinancialPlanInput input, PlanRateTable rates)
    {
        if (input.From > input.To)
        {
            throw new ArgumentException("From must not be after To.", nameof(input));
        }

        if (rates.AsOf != input.AsOf)
        {
            throw new ArgumentException("The rate table belongs to another asOf.", nameof(rates));
        }

        return new Run(input, new PlanValuation(rates)).Execute();
    }

    private static IEnumerable<(DateOnly From, DateOnly To)> Segments(DateOnly from, DateOnly to)
    {
        var start = from;
        while (start <= to)
        {
            var monthEnd = new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
            var end = monthEnd < to ? monthEnd : to;
            yield return (start, end);
            start = end.AddDays(1);
        }
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    /// <summary>State of one calculation.</summary>
    private sealed class Run(FinancialPlanInput input, PlanValuation valuation)
    {
        private const string ReserveNotReleasedText =
            "Свободный остаток рассчитан с допущением «резерв не высвобожден»: для прогнозного платежа по кредиту со связанным фондом неизвестен счёт списания (ADR-0017 §7).";

        private readonly DateOnly _asOf = input.AsOf;
        private readonly PlanScopeInput _scope = input.Scope;
        private readonly Dictionary<AccountId, PlanAccountInput> _accounts = input.Accounts.ToDictionary(a => a.AccountId);
        private readonly List<PlanAccountInput> _scopeAccounts =
            input.Accounts.Where(a => input.Scope.WalletIds.Contains(a.WalletId)).ToList();

        private readonly List<PlanScheduleItemResult> _items = [];
        private readonly List<PlanUndatedLoanObligation> _undated = [];
        private readonly List<PlanForecastMovement> _movements = [];
        private readonly List<PlanScheduleItemResult> _beyondWindow = [];
        private readonly List<PlanActualItem> _actual = [];
        private readonly List<string> _globalForecastReasons = [];
        private decimal _cashNow;
        private decimal _reservedNow;
        private bool _positionPartial;
        private bool _reserveNotReleased;

        public FinancialPlanResult Execute()
        {
            BuildPosition();
            BuildSchedule();
            BuildLoans();
            BuildActual();
            BuildMovements();
            CollectGlobalForecastReasons();

            var timeframe = TimeframeOf(input.From, input.To, _asOf);
            var totals = Totals(input.From, input.To);
            var months = Segments(input.From, input.To)
                .Select(s => new PlanMonth($"{s.From:yyyy-MM}", s.From, s.To, TimeframeOf(s.From, s.To, _asOf), Totals(s.From, s.To)))
                .ToList();
            var reconciliation = timeframe == PlanTimeframe.Future ? null : Reconcile(input.From, Min(input.To, _asOf)).Result;

            var scheduled = new PlanScheduled(
                _items.Where(i => InPeriod(i.EffectiveDate) || i.SourceType == PlanScheduleSourceType.LoanUnscheduled).ToList(),
                ScheduleTotals(input.From, input.To, PlanScopeMembership.OutsideScope).Totals,
                ScheduleTotals(input.From, input.To, PlanScopeMembership.Unassigned).Totals,
                _undated);

            return new FinancialPlanResult(
                _asOf,
                input.From,
                input.To,
                timeframe,
                valuation.TargetCurrencyId,
                _scope.Kind,
                new PlanPosition(_asOf, _cashNow, _reservedNow, _cashNow - _reservedNow),
                totals,
                months,
                scheduled,
                _actual,
                BuildForecast(),
                reconciliation,
                _reserveNotReleased,
                valuation.Exclusions,
                valuation.LatestRatesAsOfDate,
                PlanRateTable.Source,
                valuation.AppliedRates,
                Assumptions(scheduled));
        }

        private bool InPeriod(DateOnly? date) => date is { } d && d >= input.From && d <= input.To;

        // ---- Position (ADR-0017 §5, «Остатки»): cash and reserves of the scope accounts, Latest basis ----

        private void BuildPosition()
        {
            foreach (var account in _scopeAccounts)
            {
                if (!valuation.TryRate(account.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _))
                {
                    valuation.Exclude(
                        PlanItemRef.Account(account.WalletId, account.AccountId), account.CurrentBalance, account.CurrencyId,
                        PlanRateBasis.Latest, null, PlanMetric.CashBalance, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                    _positionPartial = true;
                    continue;
                }

                _cashNow += account.CurrentBalance * rate;
                _reservedNow += input.FundAllocations.Where(f => f.AccountId == account.AccountId).Sum(f => f.Amount) * rate;
            }
        }

        // ---- Schedule (ADR-0017 §5, «Расписание») ----

        private PlanScopeMembership MembershipOf(WalletId? walletId) =>
            walletId is not { } w
                ? _scope.UnassignedInScope ? PlanScopeMembership.InScope : PlanScopeMembership.Unassigned
                : _scope.WalletIds.Contains(w) ? PlanScopeMembership.InScope : PlanScopeMembership.OutsideScope;

        private void BuildSchedule()
        {
            var seen = new HashSet<(PlannedTransactionId, DateOnly)>();
            foreach (var o in input.Occurrences)
            {
                if (!seen.Add((o.PlannedTransactionId, o.OccurrenceDate)))
                {
                    continue;
                }

                if (new[] { o.PlannedAmount, o.Executed, o.Remaining, o.Cancelled, o.Overpaid }.Any(v => v < 0m)
                    || o.PlannedAmount + o.Overpaid != o.Executed + o.Remaining + o.Cancelled)
                {
                    throw new ArgumentException(
                        $"Occurrence {o.PlannedTransactionId.Value}/{o.OccurrenceDate:yyyy-MM-dd} breaks assigned + overpaid = executed + remaining + cancelled.",
                        nameof(input));
                }

                var membership = MembershipOf(o.WalletId);
                var isOverdue = o.Remaining > 0m && o.EffectiveDate < _asOf;
                // Old overdue of the scope only: plans outside the scope are not part of the forecast at all.
                var beyond = isOverdue && membership == PlanScopeMembership.InScope
                             && o.EffectiveDate < _asOf.AddDays(-input.OverdueWindowDays);
                DateOnly? projection = o.Remaining > 0m && membership == PlanScopeMembership.InScope && !beyond
                    ? Max(o.EffectiveDate, _asOf)
                    : null;
                var item = PlanItemRef.Occurrence(o.PlannedTransactionId, o.OccurrenceDate, o.WalletId);
                ExcludeIfNoRate(item, o.PlannedAmount, o.CurrencyId, o.EffectiveDate, projection, beyond);

                var result = new PlanScheduleItemResult(
                    PlanScheduleSourceType.PlannedOccurrence,
                    o.Direction,
                    o.CurrencyId,
                    o.PlannedTransactionId,
                    o.OccurrenceDate,
                    null,
                    null,
                    null,
                    o.OperationTypeId,
                    o.WalletId,
                    membership,
                    o.OccurrenceDate,
                    o.EffectiveDate,
                    projection,
                    o.Status,
                    null,
                    isOverdue,
                    beyond,
                    o.PlanFinished,
                    o.IsMoved,
                    o.IsAmountChanged,
                    Latest(o.PlannedAmount, o.CurrencyId),
                    Latest(o.PlannedAmount, o.CurrencyId),
                    Latest(o.Executed, o.CurrencyId),
                    Latest(o.Remaining, o.CurrencyId),
                    Latest(o.Cancelled, o.CurrencyId),
                    Latest(o.Overpaid, o.CurrencyId),
                    Latest(0m, o.CurrencyId),
                    o.Executions.Select(e => new PlanExecutionResult(e.OperationId, e.OperationDate, Latest(e.Amount, o.CurrencyId), e.IsCounted)).ToList());
                _items.Add(result);
                if (beyond)
                {
                    _beyondWindow.Add(result);
                }
            }
        }

        private void BuildLoans()
        {
            foreach (var loan in input.Loans)
            {
                var membership = MembershipOf(null);
                foreach (var i in loan.Items)
                {
                    if (new[] { i.OriginalAmount, i.Assigned, i.OverLimit, i.Executed, i.Remaining, i.Cancelled }.Any(v => v < 0m)
                        || i.Assigned != i.Executed + i.Remaining + i.Cancelled
                        || i.OriginalAmount != i.Assigned + i.OverLimit)
                    {
                        throw new ArgumentException(
                            $"Loan {loan.LoanId.Value} item {i.Position} breaks the schedule identities (ADR-0017 §6).", nameof(input));
                    }

                    var isOverdue = i.Remaining > 0m && i.DueDate < _asOf;
                    // Loan items have no overdue window (as in cash-flow-forecast, ADR-0017 §2).
                    DateOnly? projection = i.Remaining > 0m && membership == PlanScopeMembership.InScope ? Max(i.DueDate, _asOf) : null;
                    ExcludeIfNoRate(PlanItemRef.LoanItem(loan.LoanId, i.Position), i.OriginalAmount, loan.CurrencyId, i.DueDate, projection, false);

                    _items.Add(new PlanScheduleItemResult(
                        PlanScheduleSourceType.LoanScheduleItem,
                        PlanDirection.Expense,
                        loan.CurrencyId,
                        null,
                        null,
                        loan.LoanId,
                        loan.Name,
                        i.Position,
                        null,
                        null,
                        membership,
                        i.DueDate,
                        i.DueDate,
                        projection,
                        i.Status,
                        i.OriginalStatus,
                        isOverdue,
                        false,
                        false,
                        false,
                        false,
                        Latest(i.OriginalAmount, loan.CurrencyId),
                        Latest(i.Assigned, loan.CurrencyId),
                        Latest(i.Executed, loan.CurrencyId),
                        Latest(i.Remaining, loan.CurrencyId),
                        Latest(i.Cancelled, loan.CurrencyId),
                        Latest(0m, loan.CurrencyId),
                        Latest(i.OverLimit, loan.CurrencyId),
                        []));
                }

                if (new[] { loan.Unscheduled, loan.UnscheduledPaid, loan.UnscheduledRemaining, loan.UnscheduledCancelled, loan.Overpaid }.Any(v => v < 0m)
                    || loan.Unscheduled + loan.Overpaid != loan.UnscheduledPaid + loan.UnscheduledRemaining + loan.UnscheduledCancelled)
                {
                    throw new ArgumentException($"Loan {loan.LoanId.Value} breaks the undated obligation identity (ADR-0017 §6).", nameof(input));
                }

                if (loan.Unscheduled <= 0m && loan.Overpaid <= 0m)
                {
                    continue;
                }

                if (!valuation.HasRate(loan.CurrencyId, PlanRateBasis.Latest, null))
                {
                    valuation.Exclude(PlanItemRef.LoanUnscheduled(loan.LoanId), loan.Unscheduled, loan.CurrencyId, PlanRateBasis.Latest, null, PlanMetric.Forecast);
                }

                _items.Add(new PlanScheduleItemResult(
                    PlanScheduleSourceType.LoanUnscheduled,
                    PlanDirection.Expense,
                    loan.CurrencyId,
                    null,
                    null,
                    loan.LoanId,
                    loan.Name,
                    null,
                    null,
                    null,
                    membership,
                    null,
                    null,
                    null,
                    PlanItemStatus.Unscheduled,
                    null,
                    false,
                    false,
                    false,
                    false,
                    false,
                    Latest(loan.Unscheduled, loan.CurrencyId),
                    Latest(loan.Unscheduled, loan.CurrencyId),
                    Latest(loan.UnscheduledPaid, loan.CurrencyId),
                    Latest(loan.UnscheduledRemaining, loan.CurrencyId),
                    Latest(loan.UnscheduledCancelled, loan.CurrencyId),
                    Latest(loan.Overpaid, loan.CurrencyId),
                    Latest(0m, loan.CurrencyId),
                    []));
                _undated.Add(new PlanUndatedLoanObligation(
                    loan.LoanId,
                    loan.Name,
                    Latest(loan.Unscheduled, loan.CurrencyId),
                    Latest(loan.UnscheduledPaid, loan.CurrencyId),
                    Latest(loan.UnscheduledRemaining, loan.CurrencyId),
                    Latest(loan.Overpaid, loan.CurrencyId)));
            }
        }

        private PlanAmount Latest(decimal amount, CurrencyId currencyId) => valuation.Value(amount, currencyId, PlanRateBasis.Latest, null);

        private void ExcludeIfNoRate(PlanItemRef item, decimal amount, CurrencyId currencyId, DateOnly date, DateOnly? projection, bool beyond)
        {
            if (valuation.HasRate(currencyId, PlanRateBasis.Latest, null))
            {
                return;
            }

            var metrics = new List<PlanMetric>();
            if (InPeriod(date))
            {
                metrics.Add(PlanMetric.Schedule);
            }

            if (beyond || (projection is { } p && p <= input.To))
            {
                metrics.Add(PlanMetric.Forecast);
            }

            if (metrics.Count > 0)
            {
                valuation.Exclude(item, amount, currencyId, PlanRateBasis.Latest, null, [.. metrics]);
            }
        }

        // ---- Actual cash flow (ADR-0017 §5, «Факт») ----

        private bool OperationInScope(PlanLedgerOperationInput op) =>
            op.Postings.Count > 0 && _scope.WalletIds.Contains(op.Postings[0].WalletId);

        private void BuildActual()
        {
            var to = Min(input.To, _asOf);
            foreach (var op in input.Ledger
                .Where(o => o.Kind is PlanLedgerKind.Income or PlanLedgerKind.Expense)
                .Where(o => o.OperationDate >= input.From && o.OperationDate <= to)
                .Where(OperationInScope)
                .DistinctBy(o => o.OperationId))
            {
                var walletId = op.Postings[0].WalletId;
                var latest = valuation.Value(op.Amount, op.CurrencyId, PlanRateBasis.Latest, null);
                var historical = valuation.Value(op.Amount, op.CurrencyId, PlanRateBasis.Historical, op.OperationDate);
                if (latest.ConvertedAmount is null)
                {
                    valuation.Exclude(PlanItemRef.Operation(op.OperationId, walletId), op.Amount, op.CurrencyId, PlanRateBasis.Latest, null, PlanMetric.Actual);
                }

                if (historical.ConvertedAmount is null)
                {
                    valuation.Exclude(
                        PlanItemRef.Operation(op.OperationId, walletId), op.Amount, op.CurrencyId, PlanRateBasis.Historical, op.OperationDate,
                        PlanMetric.ActualHistorical, PlanMetric.Reconciliation);
                }

                _actual.Add(new PlanActualItem(
                    op.OperationId,
                    op.Kind == PlanLedgerKind.Income ? PlanDirection.Income : PlanDirection.Expense,
                    op.OperationTypeId,
                    op.OperationDate,
                    walletId,
                    latest,
                    historical,
                    op.PlannedTransactionId,
                    op.OccurrenceDate,
                    op.LoanId,
                    op.FundId));
            }
        }

        // ---- Forecast movements and the trajectory (ADR-0017 §5, «Прогноз»; §7) ----

        private void BuildMovements()
        {
            var linkedLoans = input.FundAllocations.Where(f => f.LinkedLoanId is not null && f.Amount > 0m)
                .Select(f => f.LinkedLoanId!.Value)
                .ToHashSet();

            foreach (var item in _items.Where(i => i.ProjectionDate is { } p && p >= _asOf && p <= input.To && i.IsValued))
            {
                var release = item.SourceType == PlanScheduleSourceType.LoanScheduleItem && linkedLoans.Contains(item.LoanId!.Value)
                    ? PlanReserveReleaseStatus.UnknownSource
                    : PlanReserveReleaseStatus.NotLinked;
                if (release == PlanReserveReleaseStatus.UnknownSource)
                {
                    _reserveNotReleased = true;
                }

                _movements.Add(new PlanForecastMovement(
                    item.SourceType,
                    item.Direction,
                    item.PlannedTransactionId,
                    item.OccurrenceDate,
                    item.LoanId,
                    item.Position,
                    item.WalletId,
                    item.OriginalDate!.Value,
                    item.EffectiveDate!.Value,
                    item.ProjectionDate!.Value,
                    item.IsOverdue,
                    item.Remaining,
                    release));
            }

            _movements.Sort((x, y) => x.ProjectionDate.CompareTo(y.ProjectionDate));
        }

        private void CollectGlobalForecastReasons()
        {
            if (_beyondWindow.Count > 0)
            {
                _globalForecastReasons.Add(
                    $"Просроченные плановые операции старше {input.OverdueWindowDays} дней ({_beyondWindow.Count}) не входят в прогноз — показаны отдельной суммой.");
            }

            if (_items.Any(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled && i.Remaining.Amount > 0m))
            {
                _globalForecastReasons.Add("Часть суммы кредита не покрыта графиком — обязательство без даты не входит в прогноз.");
            }

            if (_items.Any(i => i.ScopeMembership == PlanScopeMembership.Unassigned && i.Remaining.Amount > 0m
                                && i.SourceType != PlanScheduleSourceType.LoanUnscheduled))
            {
                _globalForecastReasons.Add("Плановые операции без кошелька и платежи по кредитам не приписаны выбранным кошелькам и не входят в прогноз.");
            }
        }

        /// <summary>Projected cash at the end of <paramref name="date"/> (date ≥ asOf − 1): cashNow plus movements up to the date.</summary>
        private decimal ProjectedClose(DateOnly date) =>
            _cashNow + _movements.Where(m => m.ProjectionDate <= date).Sum(m => m.SignedConverted);

        private PlanForecast BuildForecast()
        {
            var overdue = new PlanOverdueBeyondWindow(
                _beyondWindow.Where(i => i.IsValued).Sum(i => i.Remaining.ConvertedAmount!.Value),
                _beyondWindow.Count,
                _beyondWindow);
            if (input.To < _asOf)
            {
                return new PlanForecast(null, input.OverdueWindowDays, [], [], overdue);
            }

            var dates = _movements.Select(m => m.ProjectionDate).Append(_asOf).Distinct().Order();
            var days = new List<PlanForecastDay>();
            var cash = _cashNow;
            foreach (var date in dates)
            {
                var day = _movements.Where(m => m.ProjectionDate == date).ToList();
                var inflow = day.Where(m => m.Direction == PlanDirection.Income).Sum(m => m.Amount.ConvertedAmount!.Value);
                var outflow = day.Where(m => m.Direction == PlanDirection.Expense).Sum(m => m.Amount.ConvertedAmount!.Value);
                cash += inflow - outflow;
                var free = cash - _reservedNow;
                days.Add(new PlanForecastDay(date, inflow, outflow, cash, _reservedNow, free, cash < 0m, free < 0m));
            }

            return new PlanForecast(_asOf, input.OverdueWindowDays, _movements, days, overdue);
        }

        // ---- Totals of a segment (the period or a month) ----

        private PlanTotals Totals(DateOnly from, DateOnly to)
        {
            var timeframe = TimeframeOf(from, to, _asOf);
            var (schedule, scheduleExcluded) = ScheduleTotals(from, to, PlanScopeMembership.InScope);
            var (actual, actualExcluded, actualHistoricalExcluded) = ActualTotals(from, to);
            var (forecast, forecastExcluded) = ForecastTotals(from, to, actual);
            var (balances, cashReasons) = Balances(from, to, timeframe);
            var reconciliationExcluded = timeframe != PlanTimeframe.Future && Reconcile(from, Min(to, _asOf)).Excluded;

            var coverage = new List<PlanMetricCoverage>
            {
                Coverage(PlanMetric.Schedule, scheduleExcluded > 0 ? [$"Позиции без курса к валюте расчёта ({scheduleExcluded}) не вошли в итоги."] : []),
                Coverage(PlanMetric.Actual, actualExcluded > 0 ? [$"Операции без курса к валюте расчёта ({actualExcluded}) не вошли в итоги."] : []),
                Coverage(PlanMetric.ActualHistorical, actualHistoricalExcluded > 0 ? [$"Операции без курса на дату операции ({actualHistoricalExcluded}) не вошли в итоги."] : []),
            };

            var forecastReasons = new List<string>();
            if (timeframe != PlanTimeframe.Past)
            {
                if (forecastExcluded > 0)
                {
                    forecastReasons.Add($"Ожидаемые движения без курса к валюте расчёта ({forecastExcluded}) не вошли в прогноз.");
                }

                forecastReasons.AddRange(_globalForecastReasons);
            }

            coverage.Add(Coverage(PlanMetric.Forecast, forecastReasons));

            var cashCoverageReasons = new List<string>(cashReasons);
            if (timeframe != PlanTimeframe.Past)
            {
                if (_positionPartial)
                {
                    cashCoverageReasons.Add("Счета без курса к валюте расчёта не вошли в текущий остаток.");
                }

                if (forecastReasons.Count > 0)
                {
                    cashCoverageReasons.Add("Прогноз остатка неполный.");
                }
            }

            coverage.Add(Coverage(PlanMetric.CashBalance, cashCoverageReasons));

            const string noHistory = "История резервов не хранится — исторический резерв недоступен.";
            switch (timeframe)
            {
                case PlanTimeframe.Past:
                    coverage.Add(new PlanMetricCoverage(PlanMetric.ReservedBalance, PlanCoverageStatus.Unavailable, [noHistory]));
                    coverage.Add(new PlanMetricCoverage(PlanMetric.FreeBalance, PlanCoverageStatus.Unavailable, [noHistory]));
                    break;
                default:
                    var reservedReasons = new List<string>();
                    if (timeframe == PlanTimeframe.Current)
                    {
                        reservedReasons.Add(noHistory + " Резерв на начало периода не показывается.");
                    }

                    if (_positionPartial)
                    {
                        reservedReasons.Add("Резервы на счетах без курса к валюте расчёта не учтены.");
                    }

                    var freeReasons = new List<string>(reservedReasons);
                    freeReasons.AddRange(cashCoverageReasons);
                    if (_reserveNotReleased && _movements.Any(m => m.ReserveRelease == PlanReserveReleaseStatus.UnknownSource
                                                                    && m.ProjectionDate <= to))
                    {
                        freeReasons.Add(ReserveNotReleasedText);
                    }

                    coverage.Add(Coverage(PlanMetric.ReservedBalance, reservedReasons));
                    coverage.Add(Coverage(PlanMetric.FreeBalance, freeReasons.Distinct().ToList()));
                    break;
            }

            coverage.Add(timeframe == PlanTimeframe.Future
                ? new PlanMetricCoverage(PlanMetric.Reconciliation, PlanCoverageStatus.Unavailable, ["Будущий период — сверка фактических остатков не выполняется."])
                : Coverage(PlanMetric.Reconciliation, reconciliationExcluded ? ["Суммы без курса на дату не вошли в сверку."] : []));
            coverage.Add(new PlanMetricCoverage(PlanMetric.Budgets, PlanCoverageStatus.Unavailable, ["Бюджеты в сводке плана пока не рассчитываются."]));

            return new PlanTotals(schedule, actual, forecast, balances, coverage);
        }

        private static PlanMetricCoverage Coverage(PlanMetric metric, IReadOnlyList<string> reasons) =>
            new(metric, reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reasons);

        private (PlanScheduleTotals Totals, int Excluded) ScheduleTotals(DateOnly from, DateOnly to, PlanScopeMembership membership)
        {
            var items = _items
                .Where(i => i.SourceType != PlanScheduleSourceType.LoanUnscheduled)
                .Where(i => i.ScopeMembership == membership && i.EffectiveDate >= from && i.EffectiveDate <= to)
                .ToList();
            var valued = items.Where(i => i.IsValued).ToList();

            decimal Sum(PlanDirection direction, Func<PlanScheduleItemResult, PlanAmount> amount) =>
                valued.Where(i => i.Direction == direction).Sum(i => amount(i).ConvertedAmount!.Value);

            decimal Overdue(PlanDirection direction) =>
                valued.Where(i => i.Direction == direction && i.IsOverdue).Sum(i => i.Remaining.ConvertedAmount!.Value);

            var totals = new PlanScheduleTotals(
                Sum(PlanDirection.Income, i => i.Assigned),
                Sum(PlanDirection.Expense, i => i.Assigned),
                Sum(PlanDirection.Income, i => i.Cancelled),
                Sum(PlanDirection.Expense, i => i.Cancelled),
                valued.Sum(i => i.OverLimit.ConvertedAmount!.Value),
                Sum(PlanDirection.Income, i => i.Executed),
                Sum(PlanDirection.Expense, i => i.Executed),
                Sum(PlanDirection.Income, i => i.Overpaid),
                Sum(PlanDirection.Expense, i => i.Overpaid),
                Sum(PlanDirection.Income, i => i.Remaining),
                Sum(PlanDirection.Expense, i => i.Remaining),
                Overdue(PlanDirection.Income),
                Overdue(PlanDirection.Expense));
            return (totals, items.Count - valued.Count);
        }

        private (PlanActualTotals Totals, int LatestExcluded, int HistoricalExcluded) ActualTotals(DateOnly from, DateOnly to)
        {
            var items = _actual.Where(a => a.OperationDate >= from && a.OperationDate <= to).ToList();

            decimal Sum(PlanDirection kind, Func<PlanActualItem, PlanAmount> amount) =>
                items.Where(a => a.Kind == kind && amount(a).ConvertedAmount is not null).Sum(a => amount(a).ConvertedAmount!.Value);

            return (
                new PlanActualTotals(
                    Sum(PlanDirection.Income, a => a.Amount),
                    Sum(PlanDirection.Expense, a => a.Amount),
                    Sum(PlanDirection.Income, a => a.AmountHistorical),
                    Sum(PlanDirection.Expense, a => a.AmountHistorical)),
                items.Count(a => a.Amount.ConvertedAmount is null),
                items.Count(a => a.AmountHistorical.ConvertedAmount is null));
        }

        private (PlanForecastTotals Totals, int Excluded) ForecastTotals(DateOnly from, DateOnly to, PlanActualTotals actual)
        {
            var start = Max(from, _asOf);
            var movements = _movements.Where(m => m.ProjectionDate >= start && m.ProjectionDate <= to).ToList();
            var excluded = _items.Count(i => !i.IsValued && i.ProjectionDate is { } p && p >= start && p <= to);

            decimal Sum(PlanDirection direction, bool overdueOnly) =>
                movements.Where(m => m.Direction == direction && (!overdueOnly || m.IsOverdue)).Sum(m => m.Amount.ConvertedAmount!.Value);

            var income = Sum(PlanDirection.Income, false);
            var expense = Sum(PlanDirection.Expense, false);
            return (
                new PlanForecastTotals(
                    income,
                    expense,
                    actual.Income + income,
                    actual.Expense + expense,
                    Sum(PlanDirection.Income, true),
                    Sum(PlanDirection.Expense, true)),
                excluded);
        }

        // ---- Balances of a segment (ADR-0017 §5: start/end, bridge across asOf, minimum by day-end) ----

        private (PlanBalances Balances, List<string> Reasons) Balances(DateOnly from, DateOnly to, PlanTimeframe timeframe)
        {
            var reasons = new List<string>();
            var noMin = new PlanDatedAmount(null, null);
            switch (timeframe)
            {
                case PlanTimeframe.Past:
                {
                    var start = HistoricalClose(from.AddDays(-1), reasons);
                    var end = HistoricalClose(to, reasons);
                    var other = Reconcile(from, to).Result.Lines.Sum(l => l.Amount);
                    return (new PlanBalances(
                        PlanBalanceBasis.HistoricalClose, PlanBalanceBasis.HistoricalClose,
                        start, end, null, null, null, null, other, noMin, noMin, null, null), reasons);
                }

                case PlanTimeframe.Current:
                {
                    var start = HistoricalClose(from.AddDays(-1), reasons);
                    var end = ProjectedClose(to);
                    var other = Reconcile(from, _asOf).Result.Lines.Sum(l => l.Amount);
                    var (minCash, minFree, firstCash, firstFree) = Minimum(_asOf, to);
                    return (new PlanBalances(
                        PlanBalanceBasis.HistoricalClose, PlanBalanceBasis.ProjectedClose,
                        start, end, null, _reservedNow, null, end - _reservedNow, other,
                        minCash, minFree, firstCash, firstFree), reasons);
                }

                default:
                {
                    var start = ProjectedClose(from.AddDays(-1));
                    var end = ProjectedClose(to);
                    var (minCash, minFree, firstCash, firstFree) = Minimum(from, to);
                    return (new PlanBalances(
                        PlanBalanceBasis.ProjectedClose, PlanBalanceBasis.ProjectedClose,
                        start, end, _reservedNow, _reservedNow, start - _reservedNow, end - _reservedNow, 0m,
                        minCash, minFree, firstCash, firstFree), reasons);
                }
            }
        }

        /// <summary>
        /// Minimum over the day-end balances of [from, to] (from ≥ asOf): the first day of the range (the carried
        /// balance) and every date with movements. Reserved is constant in the base mode (no modelled release).
        /// </summary>
        private (PlanDatedAmount MinCash, PlanDatedAmount MinFree, DateOnly? FirstNegativeCash, DateOnly? FirstNegativeFree) Minimum(DateOnly from, DateOnly to)
        {
            var points = _movements.Select(m => m.ProjectionDate).Where(d => d > from && d <= to).Prepend(from).Distinct().Order();
            decimal? min = null;
            DateOnly? minDate = null;
            DateOnly? firstNegativeCash = null;
            DateOnly? firstNegativeFree = null;
            foreach (var date in points)
            {
                var cash = ProjectedClose(date);
                if (min is null || cash < min)
                {
                    min = cash;
                    minDate = date;
                }

                if (cash < 0m)
                {
                    firstNegativeCash ??= date;
                }

                if (cash - _reservedNow < 0m)
                {
                    firstNegativeFree ??= date;
                }
            }

            return (new PlanDatedAmount(min, minDate), new PlanDatedAmount(min - _reservedNow, minDate), firstNegativeCash, firstNegativeFree);
        }

        private decimal Closing(PlanAccountInput account, DateOnly date)
        {
            if (date < account.AccountingStartDate)
            {
                return 0m;
            }

            if (input.ClosingBalances.TryGetValue(new PlanAccountDate(account.AccountId, date), out var balance))
            {
                return balance;
            }

            if (date >= _asOf)
            {
                return account.CurrentBalance;
            }

            throw new ArgumentException(
                $"Closing balance of account {account.AccountId.Value} on {date:yyyy-MM-dd} is missing (see RequiredClosingDates).", nameof(input));
        }

        /// <summary>Historical close of the scope on a date, by the rates of that date; accounts without a rate are excluded.</summary>
        private decimal HistoricalClose(DateOnly date, List<string> reasons)
        {
            var total = 0m;
            foreach (var account in _scopeAccounts)
            {
                var balance = Closing(account, date);
                if (!valuation.TryRate(account.CurrencyId, PlanRateBasis.Historical, date, out var rate, out _))
                {
                    valuation.Exclude(
                        PlanItemRef.Account(account.WalletId, account.AccountId), balance, account.CurrencyId,
                        PlanRateBasis.Historical, date, PlanMetric.CashBalance);
                    reasons.Add($"Остаток счёта без курса на {date:yyyy-MM-dd} не вошёл в итог.");
                    continue;
                }

                total += balance * rate;
            }

            return total;
        }

        // ---- Reconciliation (ADR-0017 §5, «Сверка»), historical basis ----

        private readonly Dictionary<(DateOnly, DateOnly), (PlanReconciliation Result, bool Excluded)> _reconciliations = [];

        private (PlanReconciliation Result, bool Excluded) Reconcile(DateOnly from, DateOnly to)
        {
            if (_reconciliations.TryGetValue((from, to), out var cached))
            {
                return cached;
            }

            var excluded = false;
            var operations = input.Ledger
                .Where(o => o.OperationDate >= from && o.OperationDate <= to)
                .DistinctBy(o => o.OperationId)
                .ToList();
            var opening = from.AddDays(-1);

            // Accounts of the scope valued on every needed date; the others are excluded from the whole reconciliation.
            var included = new Dictionary<AccountId, PlanAccountInput>();
            foreach (var account in _scopeAccounts)
            {
                var dates = operations.SelectMany(o => o.Postings.Where(p => p.AccountId == account.AccountId).Select(_ => o.OperationDate))
                    .Append(opening)
                    .Append(to);
                if (account.AccountingStartDate >= from && account.AccountingStartDate <= to)
                {
                    dates = dates.Append(account.AccountingStartDate);
                }

                var missing = dates.Distinct().Order().Where(d => !valuation.HasRate(account.CurrencyId, PlanRateBasis.Historical, d)).ToList();
                if (missing.Count > 0)
                {
                    valuation.Exclude(
                        PlanItemRef.Account(account.WalletId, account.AccountId), Closing(account, to), account.CurrencyId,
                        PlanRateBasis.Historical, missing[0], PlanMetric.Reconciliation, PlanMetric.CashBalance);
                    excluded = true;
                    continue;
                }

                included[account.AccountId] = account;
            }

            decimal Rate(CurrencyId currencyId, DateOnly date)
            {
                valuation.TryRate(currencyId, PlanRateBasis.Historical, date, out var rate, out _);
                return rate;
            }

            decimal ValuedPostings(PlanLedgerOperationInput op) =>
                op.Postings.Where(p => included.ContainsKey(p.AccountId)).Sum(p => p.Amount * Rate(p.CurrencyId, op.OperationDate));

            var lines = Enum.GetValues<PlanReconciliationKind>().ToDictionary(k => k, _ => new LineBuilder());
            decimal income = 0m, expense = 0m;

            foreach (var op in operations)
            {
                switch (op.Kind)
                {
                    case PlanLedgerKind.Income or PlanLedgerKind.Expense:
                    {
                        if (!OperationInScope(op))
                        {
                            break;
                        }

                        var postings = ValuedPostings(op);
                        var signed = 0m;
                        if (valuation.TryRate(op.CurrencyId, PlanRateBasis.Historical, op.OperationDate, out var rate, out _))
                        {
                            var valued = op.Amount * rate;
                            if (op.Kind == PlanLedgerKind.Income)
                            {
                                income += valued;
                                signed = valued;
                            }
                            else
                            {
                                expense += valued;
                                signed = -valued;
                            }
                        }
                        else
                        {
                            excluded = true;
                        }

                        if (postings - signed != 0m)
                        {
                            lines[PlanReconciliationKind.PostingValuationDifference].Add(postings - signed, op.OperationId);
                        }

                        break;
                    }

                    case PlanLedgerKind.Transfer:
                    {
                        if (!op.Postings.Any(p => _scope.WalletIds.Contains(p.WalletId)))
                        {
                            break;
                        }

                        var kind = op.Postings.All(p => _scope.WalletIds.Contains(p.WalletId))
                            ? PlanReconciliationKind.TransferConversionDifference
                            : PlanReconciliationKind.TransfersAcrossScope;
                        lines[kind].Add(ValuedPostings(op), op.OperationId);
                        break;
                    }

                    case PlanLedgerKind.DeltaAdjustment or PlanLedgerKind.StatedBalanceCorrection:
                    {
                        if (!op.Postings.Any(p => _scope.WalletIds.Contains(p.WalletId)))
                        {
                            break;
                        }

                        var kind = op.Kind == PlanLedgerKind.DeltaAdjustment
                            ? PlanReconciliationKind.DeltaAdjustments
                            : PlanReconciliationKind.StatedBalanceCorrections;
                        lines[kind].Add(ValuedPostings(op), op.OperationId);
                        break;
                    }
                }
            }

            decimal openingTotal = 0m, closingTotal = 0m;
            foreach (var account in included.Values)
            {
                var open = Closing(account, opening);
                var close = Closing(account, to);
                var postings = operations.SelectMany(o => o.Postings.Where(p => p.AccountId == account.AccountId).Select(p => (o.OperationDate, p.Amount))).ToList();
                var isNew = account.AccountingStartDate >= from && account.AccountingStartDate <= to;
                var initial = isNew ? account.InitialBalance : 0m;
                var unexplained = close - open - postings.Sum(p => p.Amount) - initial;

                var openValued = open * Rate(account.CurrencyId, opening);
                var closeValued = close * Rate(account.CurrencyId, to);
                var postingsValued = postings.Sum(p => p.Amount * Rate(account.CurrencyId, p.OperationDate));
                var initialValued = isNew ? initial * Rate(account.CurrencyId, account.AccountingStartDate) : 0m;
                var unexplainedValued = unexplained * Rate(account.CurrencyId, to);

                openingTotal += openValued;
                closingTotal += closeValued;
                if (isNew)
                {
                    lines[PlanReconciliationKind.OpeningBalancesOfNewAccounts].Add(initialValued, account: account.AccountId);
                }

                if (unexplained != 0m)
                {
                    lines[PlanReconciliationKind.Unexplained].Add(unexplainedValued, account: account.AccountId);
                }

                var revaluation = closeValued - openValued - postingsValued - initialValued - unexplainedValued;
                if (revaluation != 0m)
                {
                    lines[PlanReconciliationKind.Revaluation].Add(revaluation, account: account.AccountId);
                }
            }

            var result = new PlanReconciliation(
                from,
                to,
                openingTotal,
                closingTotal,
                income,
                expense,
                lines.Where(l => l.Value.HasContent)
                    .Select(l => new PlanReconciliationLine(l.Key, l.Value.Amount, l.Value.Operations, l.Value.Accounts))
                    .ToList());
            _reconciliations[(from, to)] = (result, excluded);
            return (result, excluded);
        }

        private sealed class LineBuilder
        {
            public decimal Amount { get; private set; }
            public List<OperationId> Operations { get; } = [];
            public List<AccountId> Accounts { get; } = [];
            public bool HasContent => Amount != 0m || Operations.Count > 0 || Accounts.Count > 0;

            public void Add(decimal amount, OperationId? operation = null, AccountId? account = null)
            {
                Amount += amount;
                if (operation is { } o && !Operations.Contains(o))
                {
                    Operations.Add(o);
                }

                if (account is { } a && !Accounts.Contains(a))
                {
                    Accounts.Add(a);
                }
            }
        }

        // ---- Assumptions ----

        private List<string> Assumptions(PlanScheduled scheduled)
        {
            var result = new List<string>();
            if (valuation.AppliedRates.Any(r => r.Basis == PlanRateBasis.Latest))
            {
                result.Add($"Будущие движения, текущие остатки и сопоставимый факт оценены по последним известным курсам на {valuation.LatestRatesAsOfDate:yyyy-MM-dd} (источник {PlanRateTable.Source}); будущие изменения курсов не учитываются.");
            }

            if (_scope.UnassignedInScope && (scheduled.Items.Any(i => i.WalletId is null && i.SourceType != PlanScheduleSourceType.LoanUnscheduled)
                                             || _movements.Any(m => m.WalletId is null)))
            {
                result.Add("Плановые операции без кошелька и платежи по кредитам учитываются в траектории области (кошелёк не задан).");
            }

            if (scheduled.Items.Any(i => i.PlanFinished))
            {
                result.Add("Прошлые неисполненные наступления завершённых планов не показываются: расписание — текущая реконструкция по доступным данным.");
            }

            if (_reserveNotReleased)
            {
                result.Add(ReserveNotReleasedText);
            }

            if (input.From < _asOf)
            {
                result.Add("Область прошедших дат построена по текущим признакам «в общей сумме».");
            }

            return result;
        }
    }
}

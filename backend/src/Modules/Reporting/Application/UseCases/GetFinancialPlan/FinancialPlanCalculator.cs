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
/// adds them up. Shared primitives of Reporting (ADR-0020 §2, R1a): scope (<see cref="PlanScopeInput"/>,
/// <see cref="ReportingScopePolicy"/>), facts (<see cref="FactPolicy"/>: one OperationId, classification by Kind), overdue
/// (<see cref="OverduePolicy"/>: only the remaining part, carried to asOf exactly once — overdue of any age, without an
/// overdue window, decision of 2026-12-06), position (<see cref="PositionPolicy"/>) and the cash/reserved/free trajectory
/// (<see cref="ProjectionTrajectory"/>: asOf is always a point, minimum over day-end balances) — the same ones the
/// cash-flow forecast, free funds and the total amount use.
/// </para>
/// </summary>
public static class FinancialPlanCalculator
{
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

    /// <summary>The scope of past dates is built from the current "included in total" flags (FinancialPlanScope.usesCurrentInclusionFlags).</summary>
    public static bool UsesCurrentInclusionFlags(FinancialPlanInput input) =>
        (input.Scope.Kind is PlanScopeKind.IncludedInTotal or PlanScopeKind.SpendableIncluded) && input.From < input.AsOf;

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    /// <summary>State of one calculation.</summary>
    private sealed class Run(FinancialPlanInput input, PlanValuation valuation)
    {
        // Тексты assumptions[] и coverage[].reasons — короткие подписи для UI (UX-02 ревью #58): без поясняющих
        // абзацев и служебных ссылок на ADR; подробности — в ADR-0017 и api-design.
        private const string ReserveNotReleasedText = "Свободно — допущение «резерв не высвобожден»";

        private readonly DateOnly _asOf = input.AsOf;
        private readonly PlanScopeInput _scope = input.Scope;
        private readonly Dictionary<AccountId, PlanAccountInput> _accounts = input.Accounts.ToDictionary(a => a.AccountId);
        private readonly List<PlanAccountInput> _scopeAccounts =
            input.Accounts.Where(a => input.Scope.ContainsAccount(a.WalletId, a.AccountId)).ToList();

        private readonly List<PlanScheduleItemResult> _items = [];
        private readonly List<PlanUndatedLoanObligation> _undated = [];
        private readonly List<PlanForecastMovement> _movements = [];
        private readonly List<PlanForecastMovement> _unassignedMovements = [];
        private readonly List<PlanActualItem> _actual = [];
        private readonly List<string> _globalForecastReasons = [];
        private readonly List<PlanBudgetOutflow> _budgetOutflows = [];
        private readonly List<BudgetEstimateState> _budgetEstimates = [];
        private readonly List<PlanPlannedReserve> _plannedReserves = [];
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
            BuildBudgetEstimates();
            BuildPlannedReserves();
            BuildTrajectory();
            CollectGlobalForecastReasons();

            var timeframe = TimeframeOf(input.From, input.To, _asOf);
            // Before the totals: its exclusions (fund allocations without a rate) mark the coverage of ReservedBalance.
            var reserves = BuildReserves(timeframe);
            var totals = Totals(input.From, input.To);
            var months = Segments(input.From, input.To)
                .Select(s => new PlanMonth(
                    $"{s.From:yyyy-MM}", s.From, s.To, TimeframeOf(s.From, s.To, _asOf), Totals(s.From, s.To),
                    FinancialPlanBreakdown.MonthRows(_items, _actual, _movements, s.From, s.To, _asOf)
                        .Concat(BudgetRows(s.From, s.To))
                        .ToList()))
                .ToList();
            ProjectionTrajectory? timeframeTrajectory = input.To < _asOf ? null : _trajectory;
            var reconciliation = timeframe == PlanTimeframe.Future ? null : Reconcile(input.From, Min(input.To, _asOf)).Result;

            var scheduledItems = _items.Where(i => InPeriod(i.EffectiveDate) || i.SourceType == PlanScheduleSourceType.LoanUnscheduled).ToList();
            var scheduled = new PlanScheduled(
                scheduledItems,
                FinancialPlanBreakdown.Days(scheduledItems),
                FinancialPlanBreakdown.ByPlan(scheduledItems),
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
                BudgetMonths(),
                reserves,
                valuation.Exclusions,
                valuation.LatestRatesAsOfDate,
                PlanRateTable.Source,
                valuation.AppliedRates,
                Assumptions(scheduled))
            {
                Trajectory = timeframeTrajectory,
                TrajectoryCoverage = timeframeTrajectory is null ? [] : TrajectoryCoverage(input.To),
            };
        }

        private bool InPeriod(DateOnly? date) => date is { } d && d >= input.From && d <= input.To;

        // ---- Position (ADR-0017 §5, «Остатки»): cash and reserves of the scope accounts, Latest basis ----

        private void BuildPosition()
        {
            var position = PositionPolicy.Calculate(
                _scopeAccounts.Select(a => new PositionAccount(
                    a.WalletId, a.AccountId, a.CurrencyId, a.CurrentBalance,
                    input.FundAllocations.Where(f => f.AccountId == a.AccountId).Sum(f => f.Amount))),
                currencyId => valuation.TryRate(currencyId, PlanRateBasis.Latest, null, out var rate, out _) ? rate : null);
            foreach (var account in position.Excluded)
            {
                valuation.Exclude(
                    PlanItemRef.Account(account.WalletId, account.AccountId), account.Balance, account.CurrencyId,
                    PlanRateBasis.Latest, null, PlanMetric.CashBalance, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
            }

            _positionPartial = position.IsPartial;
            _cashNow = position.Cash;
            _reservedNow = position.Reserved;
        }

        // ---- Schedule (ADR-0017 §5, «Расписание») ----

        private PlanScopeMembership MembershipOf(WalletId? walletId) => _scope.MembershipOf(walletId);

        private void BuildSchedule()
        {
            var seen = new HashSet<MovementIdentity>();
            foreach (var o in input.Occurrences)
            {
                if (!seen.Add(MovementIdentity.Occurrence(o.PlannedTransactionId, o.OccurrenceDate)))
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
                var isOverdue = OverduePolicy.IsOverdue(o.EffectiveDate, o.Remaining, _asOf);
                // Overdue of any age is carried to asOf once (no overdue window, decision of 2026-12-06); only the remaining part.
                var projection = membership == PlanScopeMembership.InScope
                    ? OverduePolicy.ProjectionDate(o.EffectiveDate, o.Remaining, _asOf)
                    : null;
                var item = PlanItemRef.Occurrence(o.PlannedTransactionId, o.OccurrenceDate, o.WalletId);
                ExcludeIfNoRate(item, o.PlannedAmount, o.Remaining, o.CurrencyId, o.EffectiveDate, projection);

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

                    var isOverdue = OverduePolicy.IsOverdue(i.DueDate, i.Remaining, _asOf);
                    var projection = membership == PlanScopeMembership.InScope ? OverduePolicy.ProjectionDate(i.DueDate, i.Remaining, _asOf) : null;
                    ExcludeIfNoRate(PlanItemRef.LoanItem(loan.LoanId, i.Position), i.OriginalAmount, i.Remaining, loan.CurrencyId, i.DueDate, projection);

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
                    loan.CurrencyId,
                    Latest(loan.Unscheduled, loan.CurrencyId),
                    Latest(loan.UnscheduledPaid, loan.CurrencyId),
                    Latest(loan.UnscheduledRemaining, loan.CurrencyId),
                    Latest(loan.Overpaid, loan.CurrencyId)));
            }
        }

        private PlanAmount Latest(decimal amount, CurrencyId currencyId) => valuation.Value(amount, currencyId, PlanRateBasis.Latest, null);

        /// <summary>
        /// Позиция без курса: для Schedule в exclusions[] пишется назначенная (исходная) сумма, для Forecast — остаток к
        /// исполнению, который и не вошёл в прогноз (ревью #58, N2); при равных суммах — одна запись с обеими метриками.
        /// </summary>
        private void ExcludeIfNoRate(
            PlanItemRef item, decimal scheduleAmount, decimal remaining, CurrencyId currencyId, DateOnly date, DateOnly? projection)
        {
            if (valuation.HasRate(currencyId, PlanRateBasis.Latest, null))
            {
                return;
            }

            if (InPeriod(date))
            {
                valuation.ExcludeWithAmount(item, scheduleAmount, currencyId, PlanRateBasis.Latest, null, PlanMetric.Schedule);
            }

            if (projection is { } p && p <= input.To)
            {
                valuation.ExcludeWithAmount(item, remaining, currencyId, PlanRateBasis.Latest, null, PlanMetric.Forecast);
            }
        }

        // ---- Actual cash flow (ADR-0017 §5, «Факт») ----

        private readonly IReadOnlyList<NormalizedFact> _facts = FactPolicy.Normalize(input.Ledger);

        private bool OperationInScope(PlanLedgerOperationInput op) => FactPolicy.InScope(op, _scope);

        private bool PostingInScope(PlanPostingInput posting) => _scope.ContainsAccount(posting.WalletId, posting.AccountId);

        private void BuildActual()
        {
            foreach (var fact in FactPolicy.CashFlow(_facts, input.From, Min(input.To, _asOf), _scope))
            {
                var op = fact.Operation;
                var walletId = fact.WalletId!.Value;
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
                    fact.Class == MovementClass.Income ? PlanDirection.Income : PlanDirection.Expense,
                    op.OperationTypeId,
                    op.OperationDate,
                    walletId,
                    op.CurrencyId,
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

                _movements.Add(Movement(item, item.ProjectionDate!.Value, PlanScopeMembership.InScope, release));
            }

            // scope=Wallets: walletless plans and loan payments are still expected, but they are not attributed to the
            // chosen wallets (ADR-0017 §3) — listed as Unassigned movements, outside the trajectory and forecast totals.
            foreach (var item in _items.Where(i => i.ScopeMembership == PlanScopeMembership.Unassigned
                                                   && i.SourceType != PlanScheduleSourceType.LoanUnscheduled
                                                   && i.Remaining.Amount > 0m && i.IsValued))
            {
                var date = OverduePolicy.Carry(item.EffectiveDate!.Value, _asOf);
                if (date <= input.To)
                {
                    _unassignedMovements.Add(Movement(item, date, PlanScopeMembership.Unassigned, PlanReserveReleaseStatus.NotLinked));
                }
            }

            _movements.Sort((x, y) => x.ProjectionDate.CompareTo(y.ProjectionDate));
            _unassignedMovements.Sort((x, y) => x.ProjectionDate.CompareTo(y.ProjectionDate));
        }

        private static PlanForecastMovement Movement(
            PlanScheduleItemResult item, DateOnly projectionDate, PlanScopeMembership membership, PlanReserveReleaseStatus release) =>
            new(
                item.SourceType,
                item.Direction,
                item.CurrencyId,
                item.PlannedTransactionId,
                item.OccurrenceDate,
                item.LoanId,
                item.Position,
                item.OperationTypeId,
                item.WalletId,
                membership,
                item.OriginalDate!.Value,
                item.EffectiveDate!.Value,
                projectionDate,
                item.IsOverdue,
                item.Remaining,
                release);

        private void CollectGlobalForecastReasons()
        {
            if (_items.Any(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled && i.Remaining.Amount > 0m))
            {
                _globalForecastReasons.Add("Часть кредита без графика — не в прогнозе");
            }

            if (_items.Any(i => i.ScopeMembership == PlanScopeMembership.Unassigned && i.Remaining.Amount > 0m
                                && i.SourceType != PlanScheduleSourceType.LoanUnscheduled))
            {
                _globalForecastReasons.Add("Планы без кошелька и кредиты — вне прогноза");
            }
        }

        /// <summary>Projected cash at the end of <paramref name="date"/> (date ≥ asOf − 1): cashNow plus movements up to the date.</summary>
        private decimal ProjectedClose(DateOnly date) => _trajectory.CashAt(date);

        // The shared cash/reserved/free trajectory (ADR-0020 §2): built once after the movements, budget shares and planned
        // reserves; a point is a binary search, not a pass over all movements (review #58, N4).
        private ProjectionTrajectory _trajectory = ProjectionTrajectory.Build(input.AsOf, 0m, 0m, []);

        private void BuildTrajectory() =>
            _trajectory = ProjectionTrajectory.Build(
                _asOf,
                _cashNow,
                _reservedNow,
                _movements.Select(m => new TrajectoryChange(m.ProjectionDate, m.SignedConverted))
                    .Concat(_budgetOutflows.Select(b => new TrajectoryChange(b.Date, -b.Converted)))
                    .Concat(ValuedPlannedReserves().Select(p => new TrajectoryChange(p.Date, 0m, p.Reserved!.Value))));

        private PlanForecast BuildForecast()
        {
            if (input.To < _asOf)
            {
                return new PlanForecast(null, [], []);
            }

            // Points and balances come from the shared trajectory; the day breakdown (inflow, outflow, budget share, planned
            // reserve) is grouped by date once (review #58, N4).
            var movementsByDate = _movements.ToLookup(m => m.ProjectionDate);
            var budgetsByDate = _budgetOutflows.ToLookup(b => b.Date);
            var reservesByDate = ValuedPlannedReserves().ToLookup(p => p.Date);
            var days = new List<PlanForecastDay>();
            foreach (var point in _trajectory.Points(input.To))
            {
                var day = movementsByDate[point.Date].ToList();
                var inflow = day.Where(m => m.Direction == PlanDirection.Income).Sum(m => m.Amount.ConvertedAmount!.Value);
                var outflow = day.Where(m => m.Direction == PlanDirection.Expense).Sum(m => m.Amount.ConvertedAmount!.Value);
                var budgetOutflow = budgetsByDate[point.Date].Sum(b => b.Converted);
                var plannedReserve = reservesByDate[point.Date].Sum(p => p.Reserved!.Value);
                days.Add(new PlanForecastDay(
                    point.Date, inflow, outflow, budgetOutflow, plannedReserve, point.Cash, point.Reserved, point.Free, point.Cash < 0m, point.Free < 0m));
            }

            var movements = _movements.Concat(_unassignedMovements).OrderBy(m => m.ProjectionDate).ThenBy(m => m.ScopeMembership).ToList();
            return new PlanForecast(_asOf, movements, days);
        }

        // ---- Reserves block (ADR-0017 §7): funds, uncertain releases ----

        /// <summary>
        /// funds[] — every active fund with its target, what is left to it, all its allocations (fund currency) and the
        /// allocations on the accounts of the scope (calculation currency, the same accounts and exclusions as cash);
        /// uncertainReleases[] — every forecast payment of a loan with a linked fund: the debited account is unknown, so the
        /// reserve is not reduced (conservative free); the upper bound of a release is computed by
        /// <see cref="ReserveReleaseSimulator"/> over the scope reserves of the linked funds — sequentially by projection
        /// date, oldest fund first, never more than the payment and the rest of the reserve. For a past period the block
        /// is not available (no reserve history).
        /// </summary>
        private PlanReserves BuildReserves(PlanTimeframe timeframe)
        {
            if (timeframe == PlanTimeframe.Past)
            {
                return new PlanReserves(false, [], [], [], false);
            }

            var scopeAccounts = _scopeAccounts.ToDictionary(a => a.AccountId);
            var funds = new List<PlanReserveFund>();
            var scopeReserve = new Dictionary<FundId, decimal>();
            foreach (var fund in input.FundList.OrderBy(f => f.CreatedAt))
            {
                var reserved = FundReservedInFundCurrency(fund);
                var inScope = 0m;
                var inScopeMissing = false;
                foreach (var allocation in input.FundAllocations.Where(a => a.FundId == fund.FundId))
                {
                    if (!_accounts.TryGetValue(allocation.AccountId, out var account))
                    {
                        continue;
                    }

                    if (ToBudgetCurrency(allocation.Amount, account.CurrencyId, fund.CurrencyId) is null)
                    {
                        valuation.Exclude(
                            PlanItemRef.FundAllocation(fund.FundId, account.WalletId, account.AccountId), allocation.Amount, account.CurrencyId,
                            PlanRateBasis.Latest, null, PlanMetric.ReservedBalance);
                    }

                    if (scopeAccounts.ContainsKey(account.AccountId))
                    {
                        // An account without a rate is excluded together with its reserve, as cash (BuildPosition):
                        // the value of the fund in the scope is then unknown (null), its known part bounds a release.
                        if (valuation.TryRate(account.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _))
                        {
                            inScope += allocation.Amount * rate;
                        }
                        else
                        {
                            inScopeMissing = true;
                        }
                    }
                }

                scopeReserve[fund.FundId] = inScope;
                funds.Add(new PlanReserveFund(
                    fund.FundId,
                    fund.Name,
                    fund.CurrencyId,
                    fund.LinkedLoanId,
                    Latest(fund.TargetAmount, fund.CurrencyId),
                    Latest(fund.RemainingToTarget, fund.CurrencyId),
                    Latest(reserved, fund.CurrencyId),
                    inScopeMissing ? null : inScope));
            }

            // The upper bound of a release in the calculation currency: one virtual account holds the scope reserve of each fund.
            var virtualAccount = new AccountId(Guid.Empty);
            var createdAt = input.FundList.ToDictionary(f => f.FundId, f => f.CreatedAt.UtcDateTime);
            var uncertain = _movements
                .Where(m => m.ReserveRelease == PlanReserveReleaseStatus.UnknownSource)
                .Select(m => (Movement: m, FundIds: input.FundList
                    .Where(f => f.LinkedLoanId == m.LoanId)
                    .OrderBy(f => f.CreatedAt)
                    .Select(f => f.FundId)
                    .ToList()))
                .ToList();
            var simulation = ReserveReleaseSimulator.Simulate(
                scopeReserve.Select(r => new ReserveAllocationState(r.Key, virtualAccount, createdAt.GetValueOrDefault(r.Key), r.Value)).ToList(),
                uncertain.Select((u, i) => new ReserveReleaseRequest(
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture), u.Movement.ProjectionDate, virtualAccount,
                    u.Movement.Amount.ConvertedAmount!.Value, u.FundIds)).ToList());
            var potential = simulation.Outcomes.ToDictionary(o => o.Key, o => o.Released);

            return new PlanReserves(
                true,
                funds,
                uncertain.Select((u, i) => new PlanUncertainRelease(
                    u.Movement.LoanId!.Value,
                    u.Movement.Position!.Value,
                    u.Movement.ProjectionDate,
                    u.FundIds,
                    potential.GetValueOrDefault(i.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToList(),
                _plannedReserves,
                _reserveNotReleased);
        }

        /// <summary>All allocations of the fund (any wallet) in the fund currency by the Latest rates; an allocation without a rate is left out.</summary>
        private decimal FundReservedInFundCurrency(PlanFundInput fund) =>
            input.FundAllocations
                .Where(a => a.FundId == fund.FundId && _accounts.ContainsKey(a.AccountId))
                .Sum(a => ToBudgetCurrency(a.Amount, _accounts[a.AccountId].CurrencyId, fund.CurrencyId) ?? 0m);

        // ---- Reserve plans in the forecast (ADR-0017 §14) ----

        /// <summary>Planned reserves valued in the calculation currency — the ones of the trajectory.</summary>
        private IEnumerable<PlanPlannedReserve> ValuedPlannedReserves() => _plannedReserves.Where(p => p.Reserved is not null);

        /// <summary>Projected reserved at the end of <paramref name="date"/> (date ≥ asOf − 1): reservedNow plus the covered planned reserves up to the date.</summary>
        private decimal ProjectedReserved(DateOnly date) => _trajectory.ReservedAt(date);

        /// <summary>
        /// Occurrences of the reserve plans dated within [asOf, To] on the accounts of the scope, in the order of the port
        /// (date, then the plan's creation). Covered = min(amount, max(0, free on the account at the end of the day)), never
        /// more than what is left to set aside for the fund (target − spent − reserved − already covered planned reserves, in
        /// the fund currency by Latest); the uncovered part is a shortfall, not a reserve; the part above what is left to set
        /// aside is neither (TargetReached). Free on the account (account currency) = its balance on asOf − the allocations of
        /// the active funds on it + the still expected movements of the account up to the day (an occurrence of a plan with a
        /// wallet goes to the account of the plan currency in that wallet; loan payments, walletless plans and budget estimates
        /// belong to no account) − the planned reserves of the account covered earlier. An archived or deleted account gives a
        /// shortfall of the whole amount (AccountUnavailable); a deleted account belongs to no wallet and is shown only outside
        /// the Wallets scope. Without a rate the occurrence is in the exclusions and outside the trajectory.
        /// </summary>
        private void BuildPlannedReserves()
        {
            if (input.To < _asOf || input.ReserveOccurrenceList.Count == 0)
            {
                return;
            }

            var funds = input.FundList.ToDictionary(f => f.FundId);
            var leftToSetAside = new Dictionary<FundId, decimal>();
            var coveredOnAccount = new Dictionary<AccountId, decimal>();
            var accountOf = _accounts.Values
                .GroupBy(a => (a.WalletId, a.CurrencyId))
                .ToDictionary(g => g.Key, g => g.First().AccountId);
            var accountMovements = _items
                .Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence && i.WalletId is not null && i.ProjectionDate is not null)
                .Where(i => accountOf.ContainsKey((i.WalletId!.Value, i.CurrencyId)))
                .Select(i => (
                    AccountId: accountOf[(i.WalletId!.Value, i.CurrencyId)],
                    Date: i.ProjectionDate!.Value,
                    Signed: i.Direction == PlanDirection.Income ? i.Remaining.Amount : -i.Remaining.Amount))
                .ToList();

            foreach (var o in input.ReserveOccurrenceList
                         .Where(o => o.Date >= _asOf && o.Date <= input.To)
                         .OrderBy(o => o.Date)
                         .ThenBy(o => o.PlanCreatedAt)
                         .ThenBy(o => o.ReservePlanId))
            {
                var known = _accounts.TryGetValue(o.AccountId, out var account);
                if (known ? !_scope.ContainsAccount(account!.WalletId, account.AccountId) : !_scope.UnassignedInScope)
                {
                    continue;
                }

                funds.TryGetValue(o.FundId, out var fund);
                var covered = 0m;
                var shortfall = o.Amount;
                var status = PlanPlannedReserveStatus.AccountUnavailable;
                var setAsideKnown = true;
                if (known && !account!.IsArchived)
                {
                    decimal? cap = null;
                    var left = 0m;
                    if (fund is not null)
                    {
                        if (!leftToSetAside.TryGetValue(fund.FundId, out left))
                        {
                            left = Math.Max(0m, fund.RemainingToTarget - FundReservedInFundCurrency(fund));
                            leftToSetAside[fund.FundId] = left;
                        }

                        cap = ToBudgetCurrency(left, fund.CurrencyId, account.CurrencyId);
                        setAsideKnown = cap is not null;
                    }

                    var effective = cap is { } c ? Math.Min(o.Amount, c) : o.Amount;
                    if (effective <= 0m)
                    {
                        shortfall = 0m;
                        status = PlanPlannedReserveStatus.TargetReached;
                    }
                    else
                    {
                        var free = account.CurrentBalance
                                   - input.FundAllocations.Where(a => a.AccountId == account.AccountId).Sum(a => a.Amount)
                                   + accountMovements.Where(m => m.AccountId == account.AccountId && m.Date <= o.Date).Sum(m => m.Signed)
                                   - coveredOnAccount.GetValueOrDefault(account.AccountId);
                        covered = Math.Min(effective, Math.Max(0m, free));
                        shortfall = effective - covered;
                        status = shortfall == 0m
                            ? effective < o.Amount ? PlanPlannedReserveStatus.TargetReached : PlanPlannedReserveStatus.Covered
                            : covered == 0m ? PlanPlannedReserveStatus.NotCovered : PlanPlannedReserveStatus.PartiallyCovered;
                        coveredOnAccount[account.AccountId] = coveredOnAccount.GetValueOrDefault(account.AccountId) + covered;
                        if (fund is not null && cap is { } capInAccount && covered > 0m)
                        {
                            // Covered up to the cap — nothing is left (no rounding residue of the conversion back).
                            leftToSetAside[fund.FundId] = covered == capInAccount
                                ? 0m
                                : Math.Max(0m, left - (ToBudgetCurrency(covered, account.CurrencyId, fund.CurrencyId) ?? 0m));
                        }
                    }
                }

                decimal? reserved = null;
                decimal? shortfallConverted = null;
                if (setAsideKnown && valuation.TryRate(o.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _))
                {
                    reserved = covered * rate;
                    shortfallConverted = shortfall * rate;
                }
                else
                {
                    valuation.Exclude(
                        PlanItemRef.FundReservePlan(o.ReservePlanId, o.FundId, known ? account!.WalletId : o.WalletId, o.AccountId, o.Date),
                        o.Amount, o.CurrencyId, PlanRateBasis.Latest, null, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                }

                _plannedReserves.Add(new PlanPlannedReserve(
                    o.ReservePlanId,
                    o.FundId,
                    fund?.Name ?? string.Empty,
                    o.AccountId,
                    known ? account!.WalletId : o.WalletId,
                    o.CurrencyId,
                    o.Date,
                    Latest(o.Amount, o.CurrencyId),
                    reserved,
                    shortfallConverted,
                    status));
            }
        }

        // ---- Budgets in the forecast (ADR-0017 §13, rule of the owner) ----

        /// <summary>A daily share of a budget estimate, valued in the calculation currency (Latest).</summary>
        private sealed record PlanBudgetOutflow(DateOnly Date, BudgetId BudgetId, ExpenseCategoryId ExpenseCategoryId, decimal Converted);

        /// <summary>The estimate of one limit (budget, category) with the flags of its completeness.</summary>
        private sealed record BudgetEstimateState(
            PlanBudgetInput Budget,
            PlanBudgetCategoryInput Category,
            DateOnly MonthStart,
            DateOnly MonthEnd,
            decimal? Planned,
            decimal? Estimate,
            DateOnly? EstimateFrom,
            DateOnly? EstimateTo,
            bool InForecast,
            bool PlannedRateMissing,
            bool EstimateRateMissing)
        {
            public bool Overlaps(DateOnly from, DateOnly to) => MonthStart <= to && MonthEnd >= from;
        }

        /// <summary>Digits of a daily share: rounded down, the remainder goes to the last day of the month (ADR-0017 §13).</summary>
        private const int ShareDecimals = 8;

        /// <summary>
        /// For every limit of a current or future month (the last day not before asOf):
        /// <c>estimate = max(0, limit − actual_m − plannedRemaining_m)</c> in the budget currency, where plannedRemaining_m is
        /// the remaining of the still expected planned expenses of the category's operation types with the projection date
        /// (overdue — asOf) in the month that are in the forecast of the same scope (InScope; plans of the wallets outside
        /// the scope do not lower the estimate — review #58, R3), by Latest rates. The estimate is spread evenly over the days from
        /// asOf (current month) or the first day (future month) to the end of the month; a share is converted by the Latest
        /// rate of the budget currency. A past month has only its actual; nothing is carried to another month. At
        /// scope=Wallets the estimate is not in the trajectory (a budget is not bound to a wallet).
        /// </summary>
        private void BuildBudgetEstimates()
        {
            var expected = input.Occurrences.Concat(input.BudgetTailOccurrenceList)
                .DistinctBy(o => MovementIdentity.Occurrence(o.PlannedTransactionId, o.OccurrenceDate))
                .Where(o => o.Direction == PlanDirection.Expense && o.Remaining > 0m && !o.PlanFinished)
                // Вычитаются только планы, входящие в прогноз той же области: план кошелька вне области в прогноз не
                // попадает, поэтому оценку по бюджету он не уменьшает (ревью #58, R3; ADR-0017 §13).
                .Where(o => MembershipOf(o.WalletId) == PlanScopeMembership.InScope)
                .Select(o => (Occurrence: o, Projection: OverduePolicy.Carry(o.EffectiveDate, _asOf)))
                .ToList();

            foreach (var budget in input.BudgetList.OrderBy(b => b.Month))
            {
                var monthStart = new DateOnly(budget.Month.Year, budget.Month.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                foreach (var category in budget.Categories)
                {
                    if (monthEnd < _asOf)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, 0m, null, null, null, false, false, false));
                        continue;
                    }

                    var types = category.OperationTypeIds.ToHashSet();
                    var planned = 0m;
                    var plannedMissing = false;
                    foreach (var (o, _) in expected.Where(x => x.Projection >= monthStart && x.Projection <= monthEnd
                                                               && types.Contains(x.Occurrence.OperationTypeId)))
                    {
                        if (ToBudgetCurrency(o.Remaining, o.CurrencyId, budget.CurrencyId) is { } converted)
                        {
                            planned += converted;
                            continue;
                        }

                        plannedMissing = true;
                        valuation.Exclude(
                            PlanItemRef.BudgetPlannedExpense(budget.BudgetId, category.ExpenseCategoryId, o.PlannedTransactionId, o.OccurrenceDate, o.WalletId),
                            o.Remaining, o.CurrencyId, PlanRateBasis.Latest, null, PlanMetric.Budgets, PlanMetric.Forecast);
                    }

                    var estimateFrom = monthStart > _asOf ? monthStart : _asOf;
                    if (plannedMissing)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, null, null, estimateFrom, monthEnd, false, true, false));
                        continue;
                    }

                    var estimate = Math.Max(0m, category.Limit - category.Actual - planned);
                    var inForecast = _scope.UnassignedInScope;
                    var estimateRateMissing = false;
                    if (inForecast && estimate > 0m)
                    {
                        if (valuation.TryRate(budget.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _))
                        {
                            var days = monthEnd.DayNumber - estimateFrom.DayNumber + 1;
                            var share = Math.Round(estimate / days, ShareDecimals, MidpointRounding.ToZero);
                            for (var i = 0; i < days; i++)
                            {
                                var amount = i == days - 1 ? estimate - share * (days - 1) : share;
                                _budgetOutflows.Add(new PlanBudgetOutflow(estimateFrom.AddDays(i), budget.BudgetId, category.ExpenseCategoryId, amount * rate));
                            }
                        }
                        else
                        {
                            valuation.Exclude(
                                PlanItemRef.BudgetEstimate(budget.BudgetId, category.ExpenseCategoryId), estimate, budget.CurrencyId,
                                PlanRateBasis.Latest, null, PlanMetric.Budgets, PlanMetric.Forecast);
                            inForecast = false;
                            estimateRateMissing = true;
                        }
                    }

                    _budgetEstimates.Add(new BudgetEstimateState(
                        budget, category, monthStart, monthEnd, planned, estimate, estimateFrom, monthEnd, inForecast, false, estimateRateMissing));
                }
            }

            _budgetOutflows.Sort((x, y) => x.Date.CompareTo(y.Date));
        }

        /// <summary>An amount in another currency in the budget currency through the Latest rates; null without a rate (never 1:1).</summary>
        private decimal? ToBudgetCurrency(decimal amount, CurrencyId from, CurrencyId budgetCurrency)
        {
            if (from == budgetCurrency)
            {
                return amount;
            }

            return valuation.TryRate(from, PlanRateBasis.Latest, null, out var fromRate, out _)
                   && valuation.TryRate(budgetCurrency, PlanRateBasis.Latest, null, out var budgetRate, out _)
                   && budgetRate != 0m
                ? amount * fromRate / budgetRate
                : null;
        }

        /// <summary>The budgets block: every calendar month of the period with its budgets (FinancialPlanBudgets).</summary>
        private List<PlanBudgetMonth> BudgetMonths() =>
            Segments(input.From, input.To)
                .Select(segment =>
                {
                    var monthStart = new DateOnly(segment.From.Year, segment.From.Month, 1);
                    var budgets = _budgetEstimates
                        .Where(e => e.MonthStart == monthStart)
                        .GroupBy(e => e.Budget.BudgetId)
                        .Select(g =>
                        {
                            var budget = g.First().Budget;
                            return new PlanBudgetResult(
                                budget.BudgetId,
                                budget.CurrencyId,
                                g.Select(e =>
                                {
                                    var remaining = e.Category.Limit - e.Category.Actual;
                                    var remainingToSpend = Math.Max(0m, remaining);
                                    int? remainingDays = e.MonthEnd < _asOf
                                        ? null
                                        : e.MonthEnd.DayNumber - Max(e.MonthStart, _asOf).DayNumber + 1;
                                    return new PlanBudgetCategoryResult(
                                        e.Category.ExpenseCategoryId,
                                        e.Category.Name,
                                        e.Category.Limit,
                                        e.Category.Actual,
                                        remaining,
                                        e.Planned,
                                        remaining < 0m,
                                        e.Planned is { } p && p > remaining,
                                        e.Estimate,
                                        e.EstimateFrom,
                                        e.EstimateTo,
                                        e.InForecast,
                                        remainingToSpend,
                                        remainingDays is { } d ? remainingToSpend / d : null,
                                        remainingDays);
                                }).ToList(),
                                budget.UnbudgetedActual,
                                budget.ExcludedOperationCount);
                        })
                        .ToList();
                    return new PlanBudgetMonth($"{monthStart:yyyy-MM}", budgets);
                })
                .ToList();

        /// <summary>
        /// Matrix rows «по бюджетам» of a month segment (groupKind Budget): per category the shares of the days
        /// [max(from, asOf), to]; schedule and actual are 0 — the category's actual is already in the operation type rows.
        /// </summary>
        private IEnumerable<PlanMonthRow> BudgetRows(DateOnly from, DateOnly to)
        {
            var monthStart = new DateOnly(from.Year, from.Month, 1);
            var start = Max(from, _asOf);
            return _budgetEstimates
                .Where(e => e.MonthStart == monthStart && e.InForecast && e.Estimate is not null)
                .GroupBy(e => e.Category.ExpenseCategoryId)
                .OrderBy(g => g.First().Category.Name, StringComparer.CurrentCulture)
                .ThenBy(g => g.Key.Value)
                .Select(g => new PlanMonthRow(
                    PlanRowGroupKind.Budget,
                    PlanDirection.Expense,
                    null,
                    null,
                    0m,
                    0m,
                    0m,
                    0m,
                    _budgetOutflows.Where(b => b.ExpenseCategoryId == g.Key && b.Date >= start && b.Date <= to).Sum(b => b.Converted),
                    g.Key));
        }

        private List<string> BudgetReasons(DateOnly from, DateOnly to)
        {
            var reasons = new List<string>();
            var states = _budgetEstimates.Where(e => e.Overlaps(from, to)).ToList();
            var excludedOperations = states.Select(e => e.Budget).DistinctBy(b => b.BudgetId).Sum(b => b.ExcludedOperationCount);
            if (excludedOperations > 0)
            {
                reasons.Add($"Операции без курса к валюте бюджета: {excludedOperations}");
            }

            if (states.Any(e => e.PlannedRateMissing))
            {
                reasons.Add("Плановые расходы категории без курса");
            }

            if (states.Any(e => e.EstimateRateMissing))
            {
                reasons.Add("Оценка бюджета без курса");
            }

            return reasons;
        }

        private IEnumerable<string> BudgetForecastReasons(DateOnly from, DateOnly to)
        {
            var start = Max(from, _asOf);
            if (_budgetEstimates.Any(e => (e.PlannedRateMissing || e.EstimateRateMissing) && e.Overlaps(start, to)))
            {
                yield return "Оценка бюджетов без курса";
            }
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
                Coverage(PlanMetric.Schedule, scheduleExcluded > 0 ? [$"Позиции без курса: {scheduleExcluded}"] : []),
                Coverage(PlanMetric.Actual, actualExcluded > 0 ? [$"Операции без курса: {actualExcluded}"] : []),
                Coverage(PlanMetric.ActualHistorical, actualHistoricalExcluded > 0 ? [$"Операции без курса на дату: {actualHistoricalExcluded}"] : []),
            };

            var forecastReasons = new List<string>();
            if (timeframe != PlanTimeframe.Past)
            {
                if (forecastExcluded > 0)
                {
                    forecastReasons.Add($"Движения без курса: {forecastExcluded}");
                }

                forecastReasons.AddRange(_globalForecastReasons);
                forecastReasons.AddRange(BudgetForecastReasons(from, to));
            }

            coverage.Add(Coverage(PlanMetric.Forecast, forecastReasons));

            var cashCoverageReasons = new List<string>(cashReasons);
            if (timeframe != PlanTimeframe.Past)
            {
                if (_positionPartial)
                {
                    cashCoverageReasons.Add("Счета без курса не учтены");
                }

                // Остатки сегмента переносятся по всей траектории от asOf до его конца: исключение (нет курса) или
                // оценка бюджета без курса между asOf и началом будущего сегмента сдвигает его начальный и конечный
                // остаток, хотя в прогноз самого сегмента не входит (ревью PR #63).
                if (forecastReasons.Count > 0 || TrajectoryIncomplete(to))
                {
                    cashCoverageReasons.Add("Прогноз остатка неполный");
                }
            }

            coverage.Add(Coverage(PlanMetric.CashBalance, cashCoverageReasons));

            const string noHistory = "История резервов не хранится";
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
                        reservedReasons.Add("Резерв на начало периода недоступен");
                    }

                    if (_positionPartial)
                    {
                        reservedReasons.Add("Резервы счетов без курса не учтены");
                    }

                    // A fund allocation without a rate to the fund currency leaves reserves.funds[].reserved incomplete
                    // (ADR-0017 §7): the metric named by the exclusion is never shown as complete.
                    if (valuation.Exclusions.Any(e => e.Item.SourceType == PlanExclusionSource.FundAllocation))
                    {
                        reservedReasons.Add("Аллокации фондов без курса не учтены");
                    }

                    var unvalued = _plannedReserves.Count(p => p.Reserved is null && p.Date <= to);
                    if (unvalued > 0)
                    {
                        reservedReasons.Add($"Плановые резервы без курса: {unvalued}");
                    }

                    var freeReasons = new List<string>(reservedReasons);
                    freeReasons.AddRange(cashCoverageReasons);
                    // Допущение «резерв не высвобожден» (ADR-0017 §7) само по себе не делает free неполным: суммы
                    // полные, это консервативный сценарий. Оно отдаётся отдельным флагом
                    // reserves.reserveNotReleasedAssumption и строкой assumptions[]; Partial — только при исключениях
                    // и нераспределённых суммах (ревью #58, R6).

                    coverage.Add(Coverage(PlanMetric.ReservedBalance, reservedReasons));
                    coverage.Add(Coverage(PlanMetric.FreeBalance, freeReasons.Distinct().ToList()));
                    break;
            }

            coverage.Add(timeframe == PlanTimeframe.Future
                ? new PlanMetricCoverage(PlanMetric.Reconciliation, PlanCoverageStatus.Unavailable, ["Сверка будущего периода не выполняется"])
                : Coverage(PlanMetric.Reconciliation, reconciliationExcluded ? ["Суммы без курса не вошли в сверку"] : []));
            coverage.Add(Coverage(PlanMetric.Budgets, BudgetReasons(from, to)));

            return new PlanTotals(schedule, actual, forecast, balances, coverage);
        }

        /// <summary>
        /// The projected trajectory of balances [asOf, to] misses amounts: a movement without a rate, a budget estimate
        /// without a rate or a global forecast gap (an unscheduled loan part, plans outside the forecast).
        /// </summary>
        private bool TrajectoryIncomplete(DateOnly to) =>
            _globalForecastReasons.Count > 0
            || _items.Any(i => !i.IsValued && i.ProjectionDate is { } p && p >= _asOf && p <= to)
            || BudgetForecastReasons(_asOf, to).Any();

        /// <summary>
        /// Coverage of the trajectory itself over [asOf, to] (cash and free), without the period-start limits of the totals
        /// (no reserve history): partial only when an amount of the position or of the forecast is missing.
        /// </summary>
        private IReadOnlyList<PlanMetricCoverage> TrajectoryCoverage(DateOnly to)
        {
            var cash = new List<string>();
            if (_positionPartial)
            {
                cash.Add("Счета без курса не учтены");
            }

            if (TrajectoryIncomplete(to))
            {
                cash.Add("Прогноз остатка неполный");
            }

            var free = new List<string>(cash);
            if (valuation.Exclusions.Any(e => e.Item.SourceType == PlanExclusionSource.FundAllocation))
            {
                free.Add("Аллокации фондов без курса не учтены");
            }

            var unvalued = _plannedReserves.Count(p => p.Reserved is null && p.Date <= to);
            if (unvalued > 0)
            {
                free.Add($"Плановые резервы без курса: {unvalued}");
            }

            return [Coverage(PlanMetric.CashBalance, cash), Coverage(PlanMetric.FreeBalance, free)];
        }

        private static PlanMetricCoverage Coverage(PlanMetric metric, IReadOnlyList<string> reasons) =>
            new(metric, reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reasons);

        private (PlanScheduleTotals Totals, int Excluded) ScheduleTotals(DateOnly from, DateOnly to, PlanScopeMembership membership)
        {
            var items = _items
                .Where(i => i.SourceType != PlanScheduleSourceType.LoanUnscheduled)
                .Where(i => i.ScopeMembership == membership && i.EffectiveDate >= from && i.EffectiveDate <= to)
                .ToList();
            return (PlanScheduleTotals.Of(items), items.Count(i => !i.IsValued));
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
            var budgetExpense = _budgetOutflows.Where(b => b.Date >= start && b.Date <= to).Sum(b => b.Converted);
            var plannedReserves = ValuedPlannedReserves().Where(p => p.Date >= start && p.Date <= to).ToList();
            return (
                new PlanForecastTotals(
                    income,
                    expense,
                    budgetExpense,
                    actual.Income + income,
                    actual.Expense + expense + budgetExpense,
                    Sum(PlanDirection.Income, true),
                    Sum(PlanDirection.Expense, true),
                    plannedReserves.Sum(p => p.Reserved!.Value),
                    plannedReserves.Sum(p => p.Shortfall!.Value)),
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
                    var reservedEnd = ProjectedReserved(to);
                    var (minCash, minFree, firstCash, firstFree) = Minimum(_asOf, to);
                    return (new PlanBalances(
                        PlanBalanceBasis.HistoricalClose, PlanBalanceBasis.ProjectedClose,
                        start, end, null, reservedEnd, null, end - reservedEnd, other,
                        minCash, minFree, firstCash, firstFree), reasons);
                }

                default:
                {
                    var start = ProjectedClose(from.AddDays(-1));
                    var end = ProjectedClose(to);
                    var reservedStart = ProjectedReserved(from.AddDays(-1));
                    var reservedEnd = ProjectedReserved(to);
                    var (minCash, minFree, firstCash, firstFree) = Minimum(from, to);
                    return (new PlanBalances(
                        PlanBalanceBasis.ProjectedClose, PlanBalanceBasis.ProjectedClose,
                        start, end, reservedStart, reservedEnd, start - reservedStart, end - reservedEnd, 0m,
                        minCash, minFree, firstCash, firstFree), reasons);
                }
            }
        }

        /// <summary>
        /// Minimum over the day-end balances of [from, to] (from ≥ asOf) by the shared trajectory: the first day of the range
        /// (the carried balance) and every date with movements, budget shares or covered planned reserves. Reserved grows only
        /// by the covered planned reserves (no modelled release, ADR-0017 §7), so the minimum of free has its own date.
        /// </summary>
        private (PlanDatedAmount MinCash, PlanDatedAmount MinFree, DateOnly? FirstNegativeCash, DateOnly? FirstNegativeFree) Minimum(DateOnly from, DateOnly to)
        {
            if (_trajectory.Minimum(from, to) is not { } m)
            {
                return (new PlanDatedAmount(null, null), new PlanDatedAmount(null, null), null, null);
            }

            return (new PlanDatedAmount(m.Cash, m.CashDate), new PlanDatedAmount(m.Free, m.FreeDate), m.FirstNegativeCash, m.FirstNegativeFree);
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
                    reasons.Add($"Остаток счёта без курса на {date:yyyy-MM-dd}");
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
            var operations = _facts
                .Where(f => f.Date >= from && f.Date <= to)
                .Select(f => f.Operation)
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
                if (to == _asOf && !valuation.HasRate(account.CurrencyId, PlanRateBasis.Latest, null))
                {
                    missing.Add(to);
                }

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

            // Закрытие дня asOf оценивается по Latest — тем же курсом, что cashNow (ревью #58, R1): если история курсов
            // отстаёт от последней котировки или расходится с ней, разница попадает в строку Revaluation, и мост остатков
            // текущего периода (cashStart + факт + сверка) сходится с cashNow. Прочие даты — по историческому курсу.
            decimal CloseRate(CurrencyId currencyId, DateOnly date)
            {
                if (date != _asOf)
                {
                    return Rate(currencyId, date);
                }

                valuation.TryRate(currencyId, PlanRateBasis.Latest, null, out var rate, out _);
                return rate;
            }

            decimal ValuedPostings(PlanLedgerOperationInput op) =>
                op.Postings.Where(p => included.ContainsKey(p.AccountId)).Sum(p => p.Amount * Rate(p.CurrencyId, op.OperationDate));

            var lines = Enum.GetValues<PlanReconciliationKind>().ToDictionary(k => k, _ => new LineBuilder());
            decimal income = 0m, expense = 0m;

            foreach (var op in operations)
            {
                switch (MovementClassifier.Of(op.Kind))
                {
                    case MovementClass.Income or MovementClass.Expense:
                    {
                        if (!OperationInScope(op))
                        {
                            // The primary posting is outside the scope (e.g. its account was archived), so the fact is not
                            // counted, but its spill postings on included accounts still moved their balances: they go to
                            // the posting difference line, otherwise the account loop below would leave them unexplained
                            // and the bridge open + income − expense + lines ≠ close (review of PR #86).
                            var spill = ValuedPostings(op);
                            if (spill != 0m)
                            {
                                lines[PlanReconciliationKind.PostingValuationDifference].Add(spill, op.OperationId);
                            }

                            break;
                        }

                        var postings = ValuedPostings(op);
                        var signed = 0m;
                        if (valuation.TryRate(op.CurrencyId, PlanRateBasis.Historical, op.OperationDate, out var rate, out _))
                        {
                            var valued = op.Amount * rate;
                            if (MovementClassifier.Of(op.Kind) == MovementClass.Income)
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

                    case MovementClass.Transfer:
                    {
                        if (!op.Postings.Any(PostingInScope))
                        {
                            break;
                        }

                        var kind = op.Postings.All(PostingInScope)
                            ? PlanReconciliationKind.TransferConversionDifference
                            : PlanReconciliationKind.TransfersAcrossScope;
                        lines[kind].Add(ValuedPostings(op), op.OperationId);
                        break;
                    }

                    case MovementClass.Correction:
                    {
                        if (!op.Postings.Any(PostingInScope))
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
                var closeValued = close * CloseRate(account.CurrencyId, to);
                var postingsValued = postings.Sum(p => p.Amount * Rate(account.CurrencyId, p.OperationDate));
                var initialValued = isNew ? initial * Rate(account.CurrencyId, account.AccountingStartDate) : 0m;
                var unexplainedValued = unexplained * CloseRate(account.CurrencyId, to);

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
                result.Add($"Курсы на {valuation.LatestRatesAsOfDate:yyyy-MM-dd}, без будущих изменений");
            }

            if (_scope.UnassignedInScope && (scheduled.Items.Any(i => i.WalletId is null && i.SourceType != PlanScheduleSourceType.LoanUnscheduled)
                                             || _movements.Any(m => m.WalletId is null)))
            {
                result.Add("Планы без кошелька и кредиты — в прогнозе");
            }

            if (scheduled.Items.Any(i => i.PlanFinished))
            {
                result.Add("Прошлые наступления завершённых планов не показаны");
            }

            if (_reserveNotReleased)
            {
                result.Add(ReserveNotReleasedText);
            }

            if (!_scope.UnassignedInScope && _budgetEstimates.Any(e => e.Estimate is > 0m))
            {
                result.Add("Оценка бюджетов — вне прогноза кошельков");
            }

            if (UsesCurrentInclusionFlags(input))
            {
                result.Add(_scope.Kind == PlanScopeKind.SpendableIncluded
                    ? "Прошлое — по текущим признакам «в общей сумме» и архивации"
                    : "Прошлое — по текущим признакам «в общей сумме»");
            }

            return result;
        }
    }
}

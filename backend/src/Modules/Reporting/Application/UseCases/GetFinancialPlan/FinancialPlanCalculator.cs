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
    /// Coverage reason of a fund-linked forecast payment without a known account (ADR-0020 §2): its reserve is not released, so
    /// free is a conservative lower bound — the only partial reason that keeps the daily limit a value (R2, ADR-0020 §3).
    /// </summary>
    public const string UnknownReleaseReason = "Счёт платежа не задан — резерв не освобождён";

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
        private readonly List<PlanAssignments> _appliedPlans = [];
        // R1b (ADR-0020 §2): explicit Pending plan ↔ loan pairs and the budget months with an unmapped loan payment.
        private readonly List<PendingLoanPair> _pendingPairs = [];
        private readonly List<(DateOnly MonthStart, string LoanName)> _unmappedLoanMonths = [];
        private decimal _cashNow;
        private decimal _reservedNow;
        private decimal _deficitNow;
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
            BuildAssignments();
            BuildPlannedReservesAndReleases();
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
                new PlanPosition(_asOf, _cashNow, _reservedNow, _cashNow - _reservedNow) { Deficit = _deficitNow },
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
                AppliedPlans = _appliedPlans,
                FundBudgets = _fundBudgets.Concat(UndistributedBudgets()).OrderBy(b => b.Month).ThenBy(b => b.Kind).ToList(),
                DebtQueue = DebtQueue(),
                DebtReturnOperationIds = input.DebtReturnOperationIds,
                LoanExpenseTypes = input.Loans
                    .Where(l => l.ExpenseOperationTypeId is not null)
                    .ToDictionary(l => l.LoanId, l => l.ExpenseOperationTypeId!.Value),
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
            _deficitNow = position.Deficit;
        }

        // ---- Schedule (ADR-0017 §5, «Расписание») ----

        private PlanScopeMembership MembershipOf(WalletId? walletId) => _scope.MembershipOf(walletId);

        private void BuildSchedule()
        {
            var seen = new HashSet<MovementIdentity>();
            var loanNames = input.Loans.ToDictionary(l => l.LoanId, l => l.Name);
            foreach (var o in input.Occurrences)
            {
                if (!seen.Add(MovementIdentity.Occurrence(o.PlannedTransactionId, o.OccurrenceDate)))
                {
                    continue;
                }

                // R1b (ADR-0020 §2): a plan confirmed as the loan schedule is its representation, not a second flow — only the
                // loan counts. A Pending pair keeps both flows; the metrics where both take part are partial.
                if (o.RepresentsLoan)
                {
                    continue;
                }

                if (LoanLinkAttribution.RoleOf(o.LinkedLoanId, o.LoanLinkState) == LoanLinkRole.PossibleDuplicate
                    && o.LinkedLoanId is { } pendingLoan
                    && !_pendingPairs.Exists(p => p.PlanId == o.PlannedTransactionId && p.LoanId == pendingLoan))
                {
                    _pendingPairs.Add(new PendingLoanPair(o.PlannedTransactionId, pendingLoan, loanNames.GetValueOrDefault(pendingLoan, string.Empty)));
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
                // R1b (ADR-0020 §2): a loan with a default payment wallet belongs to the scope of that wallet, as a plan does;
                // without it — as before (walletless).
                var membership = MembershipOf(loan.DefaultWalletId);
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
                        loan.DefaultWalletId,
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
                    loan.DefaultWalletId,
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
            // R1b (ADR-0020 §2): a forecast payment linked to a fund — a plan with FundId or a payment of a loan with linked funds —
            // releases the reserve only on its known account: the pair (wallet, currency) of the payment — the plan wallet or the
            // loan's default wallet, and the payment currency. No account (no wallet, no such account, archived, outside the scope)
            // — no release, no guess from the reserves or the primary wallet, no spill (UnknownSource; the dependent metrics are
            // partial). #95: a fund counts as linked when it has a reserve to release by the payment date — a real allocation now
            // or an open reserve plan occurrence dated from asOf up to the payment; the amounts are simulated chronologically by
            // ApplyReleases (ReserveReleaseSimulator over the real allocations and the covered planned reserves).
            var fundsWithReserve = input.FundAllocations.Where(f => f.Amount > 0m).Select(f => f.FundId).ToHashSet();
            var activeFunds = input.FundList.ToDictionary(f => f.FundId);
            var firstPlannedReserve = input.ReserveOccurrenceList
                .Where(o => o.Date >= _asOf)
                .GroupBy(o => o.FundId)
                .ToDictionary(g => g.Key, g => g.Min(o => o.Date));
            bool HasReserveBy(FundId fundId, DateOnly date) =>
                fundsWithReserve.Contains(fundId) || (firstPlannedReserve.TryGetValue(fundId, out var first) && first <= date);
            var accountOf = _accounts.Values
                .GroupBy(a => (a.WalletId, a.CurrencyId))
                .ToDictionary(g => g.Key, g => g.First());
            var linkedFundsOfPlan = input.Occurrences
                .Where(o => o.FundId is not null)
                .GroupBy(o => o.PlannedTransactionId)
                .ToDictionary(g => g.Key, g => g.First().FundId!.Value);

            foreach (var item in _items.Where(i => i.ProjectionDate is { } p && p >= _asOf && p <= input.To && i.IsValued))
            {
                var date = item.ProjectionDate!.Value;
                IReadOnlyList<FundId> funds = item.SourceType switch
                {
                    PlanScheduleSourceType.PlannedOccurrence when linkedFundsOfPlan.TryGetValue(item.PlannedTransactionId!.Value, out var fundId)
                                                                && activeFunds.ContainsKey(fundId) && HasReserveBy(fundId, date) => [fundId],
                    PlanScheduleSourceType.LoanScheduleItem => input.FundAllocations
                        .Where(f => f.LinkedLoanId == item.LoanId && f.Amount > 0m)
                        .Select(f => f.FundId)
                        .Concat(input.FundList.Where(f => f.LinkedLoanId == item.LoanId && HasReserveBy(f.FundId, date)).Select(f => f.FundId))
                        .Distinct()
                        .OrderBy(f => activeFunds.TryGetValue(f, out var fund) ? fund.CreatedAt : DateTimeOffset.MaxValue)
                        .ToList(),
                    _ => [],
                };

                if (funds.Count == 0)
                {
                    _movements.Add(Movement(item, date, PlanScopeMembership.InScope, PlanReserveReleaseStatus.NotLinked));
                    continue;
                }

                var account = item.WalletId is { } walletId && accountOf.TryGetValue((walletId, item.CurrencyId), out var found)
                                                             && !found.IsArchived && _scope.ContainsAccount(found.WalletId, found.AccountId)
                    ? found.AccountId
                    : (AccountId?)null;
                if (account is null)
                {
                    _reserveNotReleased = true;
                    _movements.Add(Movement(item, date, PlanScopeMembership.InScope, PlanReserveReleaseStatus.UnknownSource));
                    continue;
                }

                _releaseRequests.Add((MovementKey.Of(item), new ReserveReleaseRequest(
                    _releaseRequests.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), date, account.Value,
                    item.Remaining.Amount, funds)));
                _movements.Add(Movement(item, date, PlanScopeMembership.InScope, PlanReserveReleaseStatus.Released));
            }

            ApplyReleases([]);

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

        /// <summary>The identity of a forecast movement of the schedule (a plan occurrence or a loan schedule item).</summary>
        private readonly record struct MovementKey(PlannedTransactionId? PlanId, DateOnly? OccurrenceDate, LoanId? LoanId, int? Position)
        {
            public static MovementKey Of(PlanScheduleItemResult item) => new(item.PlannedTransactionId, item.OccurrenceDate, item.LoanId, item.Position);

            public static MovementKey Of(PlanForecastMovement movement) =>
                new(movement.PlannedTransactionId, movement.OccurrenceDate, movement.LoanId, movement.Position);
        }

        /// <summary>The fund-linked forecast payments with a known account (status Released), in schedule order.</summary>
        private readonly List<(MovementKey Key, ReserveReleaseRequest Request)> _releaseRequests = [];

        /// <summary>Total released by the last <see cref="ApplyReleases"/> (calculation currency).</summary>
        private decimal _releasedTotal = -1m;

        /// <summary>
        /// How many times the planned reserves are recalculated with the releases they allow (#95); stops earlier once stable.
        /// Each pass carries the chain reserve → release → next reserve at least one event further in date order, so the number of
        /// planned reserves plus linked payments (+1 for the check pass) always reaches the end of the chain (review of PR #101: a
        /// fixed cap of 4 left a fifth chained reserve uncovered).
        /// </summary>
        private int MaxReleaseIterations => _plannedReserves.Count + _releaseRequests.Count + 1;

        /// <summary>
        /// #95 (replaces the «current allocations only» limit of ADR-0022 §3): releases of the fund-linked payments simulated
        /// chronologically by date, fund and account over the real allocations and the covered planned reserves
        /// (<paramref name="topUps"/>, from their dates) — never more than the payment and what is reserved there and not
        /// released yet; the real allocations are not changed. Sets <see cref="PlanForecastMovement.Releases"/>; true when the
        /// total released changed.
        /// </summary>
        private bool ApplyReleases(IReadOnlyList<ReserveTopUp> topUps)
        {
            var createdAt = input.FundList.ToDictionary(f => f.FundId, f => f.CreatedAt.UtcDateTime);
            var simulation = ReserveReleaseSimulator.Simulate(
                input.FundAllocations
                    .Where(a => a.Amount > 0m && createdAt.ContainsKey(a.FundId))
                    .Select(a => new ReserveAllocationState(a.FundId, a.AccountId, createdAt[a.FundId], a.Amount))
                    .ToList(),
                topUps.Where(t => createdAt.ContainsKey(t.FundId)).ToList(),
                _releaseRequests.Select(r => r.Request).ToList());
            var outcomes = simulation.Outcomes.ToDictionary(o => o.Key);
            var byKey = _releaseRequests.ToDictionary(r => r.Key, r => outcomes[r.Request.Key]);

            for (var i = 0; i < _movements.Count; i++)
            {
                var movement = _movements[i];
                if (movement.ReserveRelease == PlanReserveReleaseStatus.Released && byKey.TryGetValue(MovementKey.Of(movement), out var outcome))
                {
                    _movements[i] = movement with
                    {
                        Releases = outcome.Releases
                            .Select(r => new PlanMovementRelease(r.FundId, r.AccountId, Latest(r.Amount, movement.CurrencyId)))
                            .ToList(),
                    };
                }
            }

            _attributedMovements = null;
            var total = _movements.Sum(m => m.ReleasedConverted);
            var changed = total != _releasedTotal;
            _releasedTotal = total;
            return changed;
        }

        /// <summary>The covered parts of the planned reserves as releasable top-ups from their dates (account currency).</summary>
        private List<ReserveTopUp> PlannedTopUps()
        {
            var createdAt = input.FundList.ToDictionary(f => f.FundId, f => f.CreatedAt.UtcDateTime);
            return _plannedReserves
                .Where(p => p.AccountId is not null && p.CoveredInAccountCurrency is > 0m && createdAt.ContainsKey(p.FundId))
                .Select(p => new ReserveTopUp(p.FundId, p.AccountId!.Value, createdAt[p.FundId], p.Date, p.CoveredInAccountCurrency!.Value))
                .ToList();
        }

        /// <summary>
        /// The planned reserves and the releases depend on each other (a release frees money for a later reserve of the account, a
        /// covered reserve can be released by a later payment): recalculate both until the releases are stable (#95). The last
        /// releases are always computed from the last planned reserves, so a release never exceeds a covered reserve.
        /// </summary>
        private void BuildPlannedReservesAndReleases()
        {
            BuildPlannedReserves();
            for (var iteration = 1; _releaseRequests.Count > 0 && ApplyReleases(PlannedTopUps()) && iteration < MaxReleaseIterations; iteration++)
            {
                BuildPlannedReserves();
            }
        }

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
                MovementChanges()
                    .Concat(_budgetOutflows.Select(b => new TrajectoryChange(b.Date, -b.Converted)))
                    .Concat(ValuedPlannedReserves().Select(p => new TrajectoryChange(p.Date, 0m, p.Reserved!.Value))));

        /// <summary>
        /// The forecast movements as trajectory changes: a payment lowers cash and, with its release, reserved; an income arrives
        /// after the obligations of its day (the intraday checkpoint of ADR-0020 §3, shared by R2 and Surplus — #95).
        /// </summary>
        private IEnumerable<TrajectoryChange> MovementChanges() =>
            _movements.Select(m => new TrajectoryChange(
                m.ProjectionDate, m.SignedConverted, -m.ReleasedConverted, AfterObligations: m.Direction == PlanDirection.Income));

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
                    point.Date, inflow, outflow, budgetOutflow, plannedReserve, point.Cash, point.Reserved, point.Free, point.Cash < 0m, point.Free < 0m)
                {
                    ReserveRelease = day.Sum(m => m.ReleasedConverted),
                    NecessaryBudgetOutflow = budgetsByDate[point.Date].Where(b => b.Necessary).Sum(b => b.Converted),
                });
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
                var reserved = FundReservedInFundCurrency(fund) ?? KnownReservedInFundCurrency(fund);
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
                .Where(m => m.ReserveRelease == PlanReserveReleaseStatus.UnknownSource && m.SourceType == PlanScheduleSourceType.LoanScheduleItem)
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

        /// <summary>
        /// All allocations of the fund (any wallet) in the fund currency by the Latest rates; null — an allocation has no rate (critic M1:
        /// the reserve and so the capacity of the fund are unknown, never 0).
        /// </summary>
        private decimal? FundReservedInFundCurrency(PlanFundInput fund)
        {
            var total = 0m;
            foreach (var a in input.FundAllocations.Where(a => a.FundId == fund.FundId && _accounts.ContainsKey(a.AccountId)))
            {
                if (ToBudgetCurrency(a.Amount, _accounts[a.AccountId].CurrencyId, fund.CurrencyId) is not { } converted)
                {
                    return null;
                }

                total += converted;
            }

            return total;
        }

        /// <summary>The known part of the reserve (an allocation without a rate left out) — the reserves block only, never a capacity.</summary>
        private decimal KnownReservedInFundCurrency(PlanFundInput fund) =>
            input.FundAllocations
                .Where(a => a.FundId == fund.FundId && _accounts.ContainsKey(a.AccountId))
                .Sum(a => ToBudgetCurrency(a.Amount, _accounts[a.AccountId].CurrencyId, fund.CurrencyId) ?? 0m);

        // ---- Reserve plans in the forecast (ADR-0017 §14) ----

        /// <summary>Planned reserves valued in the calculation currency — the ones of the trajectory.</summary>
        private IEnumerable<PlanPlannedReserve> ValuedPlannedReserves() => _plannedReserves.Where(p => p.Reserved is not null);

        /// <summary>Projected reserved at the end of <paramref name="date"/> (date ≥ asOf − 1): reservedNow plus the covered planned reserves up to the date.</summary>
        private decimal ProjectedReserved(DateOnly date) => _trajectory.ReservedAt(date);

        /// <summary>
        /// Open occurrences of the reserve schedules (manual plans and automatic strategies, R3) dated within [asOf, To] on the
        /// accounts of the scope. Order: the obligations first — every non-Surplus occurrence by date, then priority (higher
        /// first), fund id and schedule id (ADR-0020 §4: priority, then a stable id; replaces the CreatedAt order of ADR-0017
        /// §14) — then the Surplus occurrences date by date. Covered = min(requested, max(0, free on the account at the end of
        /// the day)), never more than what is left to set aside for the fund (target − spent − reserved − already covered
        /// planned reserves, in the fund currency by Latest); the uncovered part is a shortfall, not a reserve; the part above
        /// what is left to set aside is neither (TargetReached). Free on the account (account currency) = its balance on asOf −
        /// the allocations of the active funds on it + the still expected movements of the account up to the day (a loan payment
        /// goes to the account of the loan currency in the loan's default wallet, with its release) − the planned
        /// reserves of the account covered earlier. A Surplus occurrence requests min(left to set aside, the lowest free on the
        /// mandatory trajectory — obligations, necessary budgets, releases and the reserves already planned, without the
        /// discretionary budgets — from its date up to the day before the next Surplus date, or To), shared by priority; nothing
        /// free — NoSurplus, 0, and nobody else's reserve is touched. An archived, deleted or missing account gives a shortfall
        /// of the whole amount (AccountUnavailable, the reserves are partial). Without a rate, or an automatic amount that needs
        /// a missing rate, the occurrence is in the exclusions and outside the trajectory.
        /// </summary>
        private void BuildPlannedReserves()
        {
            _plannedReserves.Clear();
            _fundBudgets.Clear();
            _fundCoveredOn.Clear();
            _fundRateMissing.Clear();
            if (input.To < _asOf || (input.ReserveOccurrenceList.Count == 0 && input.FundBudgets.Count == 0))
            {
                return;
            }

            var funds = input.FundList.ToDictionary(f => f.FundId);
            var leftToSetAside = new Dictionary<FundId, decimal>();
            // Covered reserves by account and date: a reserve takes money from its date on, so an earlier occurrence (a
            // Surplus one, planned after the obligations) sees only the reserves dated up to its own date and may not take
            // money a later covered reserve still needs (review of PR #89).
            var coveredOnAccount = new List<(AccountId AccountId, DateOnly Date, decimal Amount)>();
            var accountOf = _accounts.Values
                .GroupBy(a => (a.WalletId, a.CurrencyId))
                .ToDictionary(g => g.Key, g => g.First().AccountId);
            var accountMovements = _items
                // R1b: a loan payment with the loan's default wallet is debited from that account too (its release is added below,
                // so the payment and the release cancel out and a later reserve plan cannot reserve money already paid out).
                .Where(i => i.SourceType is PlanScheduleSourceType.PlannedOccurrence or PlanScheduleSourceType.LoanScheduleItem
                            && i.WalletId is not null && i.ProjectionDate is not null)
                .Where(i => accountOf.ContainsKey((i.WalletId!.Value, i.CurrencyId)))
                .Select(i => (
                    AccountId: accountOf[(i.WalletId!.Value, i.CurrencyId)],
                    Date: i.ProjectionDate!.Value,
                    Signed: i.Direction == PlanDirection.Income ? i.Remaining.Amount : -i.Remaining.Amount))
                // R1b: a release on the account frees its money for the later reserve plans of the account.
                .Concat(_movements.SelectMany(m => m.Releases.Select(r => (r.AccountId, Date: m.ProjectionDate, Signed: r.Amount.Amount))))
                .ToList();

            // #126/#127: in a month of a budget item of the saved plan the item is authoritative for its funds — their own schedule
            // occurrences of that month are not added (an open remainder of an earlier occurrence, dated asOf, is kept).
            var budgeted = BudgetedFundMonths(funds);
            var open = input.ReserveOccurrenceList
                .Where(o => o.Date >= _asOf && o.Date <= input.To)
                .Where(o => !budgeted.Contains((o.FundId, MonthStartOf(o.OriginalDate ?? o.Date))))
                .OrderBy(o => o.Date)
                .ThenByDescending(o => o.Priority)
                .ThenBy(o => o.FundId.Value)
                .ThenBy(o => o.PlanCreatedAt)
                .ThenBy(o => o.ReservePlanId)
                .ToList();

            // The obligations and the budget items date by date (a budget item after the occurrences of its date): the budget
            // shares the same «left to set aside» of every fund, so a contribution is never reserved twice.
            var budgetEvents = BudgetEvents();
            var obligationDates = open.Where(o => !o.IsSurplus).Select(o => o.Date).Concat(budgetEvents.Select(b => b.Date)).Distinct().Order();
            foreach (var date in obligationDates)
            {
                foreach (var o in open.Where(o => !o.IsSurplus && o.Date == date))
                {
                    Plan(o, o.Amount);
                }

                foreach (var budget in budgetEvents.Where(b => b.Date == date))
                {
                    DistributeBudget(budget.Input, budget.Date, budget.Distributable, funds, leftToSetAside);
                }
            }

            // #95: a Surplus contribution keeps money for every obligation of the horizon — up to To, which is the end of the
            // active saved plan in its own projection (option A, the amounts then come through SurplusAmounts) — not only up to
            // the next Surplus date: a reserve stays until it is released, so an earlier contribution would otherwise leave a later
            // obligation uncovered. Checkpoints are the intraday ones of R2 (obligations before the incomes of a day).
            var surplusDates = open.Where(o => o.IsSurplus).Select(o => o.Date).Distinct().OrderBy(d => d).ToList();
            foreach (var date in surplusDates)
            {
                var available = Math.Max(0m, MandatoryFreeMinimum(date, input.To));
                foreach (var o in open.Where(o => o.IsSurplus && o.Date == date))
                {
                    var known = o.AccountId is { } id && _accounts.ContainsKey(id);
                    decimal? requested = null;
                    decimal? coveredCap = null;
                    if (known && input.SurplusAmounts is { } horizon && horizon.TryGetValue((o.ReservePlanId, o.Date), out var fixedAmount))
                    {
                        // Option A: the amount of the window up to the end of the saved plan (never more than this window allows), and
                        // no more covered than there — the account also keeps money for its mandatory reserves after To.
                        requested = fixedAmount.Required is { } amount && ToBudgetCurrency(available, valuation.TargetCurrencyId, o.CurrencyId) is { } windowMax
                            ? Math.Min(amount, windowMax)
                            : null;
                        coveredCap = fixedAmount.Covered;
                    }
                    else if (known && ToBudgetCurrency(available, valuation.TargetCurrencyId, o.CurrencyId) is { } inAccount
                             && !(funds.TryGetValue(o.FundId, out var surplusFund) && LeftInFundCurrency(surplusFund, leftToSetAside) is null))
                    {
                        requested = Math.Min(inAccount, LeftToSetAside(o, funds, leftToSetAside) ?? inAccount);
                    }

                    var planned = Plan(o, requested, surplus: true, coveredCap);
                    available = Math.Max(0m, available - (planned?.Reserved ?? 0m));
                }
            }

            PlanPlannedReserve? Plan(PlanReserveOccurrenceInput o, decimal? requested, bool surplus = false, decimal? coveredCap = null)
            {
                PlanAccountInput? account = null;
                var known = o.AccountId is { } accountId && _accounts.TryGetValue(accountId, out account);
                if (known ? !_scope.ContainsAccount(account!.WalletId, account.AccountId) : !_scope.UnassignedInScope)
                {
                    return null;
                }

                funds.TryGetValue(o.FundId, out var fund);
                var amount = requested ?? 0m;
                var covered = 0m;
                var shortfall = amount;
                var status = PlanPlannedReserveStatus.AccountUnavailable;
                var setAsideKnown = requested is not null;
                if (known && !account!.IsArchived && requested is not null)
                {
                    decimal? cap = null;
                    var left = 0m;
                    if (fund is not null)
                    {
                        // Critic M1: an unknown reserve of the fund — the cap and so the reserve are unknown (outside the trajectory).
                        left = LeftInFundCurrency(fund, leftToSetAside) ?? 0m;
                        cap = LeftInFundCurrency(fund, leftToSetAside) is null ? null : ToBudgetCurrency(left, fund.CurrencyId, account.CurrencyId);
                        setAsideKnown = cap is not null;
                    }

                    var effective = cap is { } c ? Math.Min(amount, c) : amount;
                    if (effective <= 0m)
                    {
                        shortfall = 0m;
                        status = surplus && amount <= 0m ? PlanPlannedReserveStatus.NoSurplus : PlanPlannedReserveStatus.TargetReached;
                    }
                    else
                    {
                        var accountBase = account.CurrentBalance
                                          - input.FundAllocations.Where(a => a.AccountId == account.AccountId).Sum(a => a.Amount);
                        decimal FreeAt(DateOnly day) =>
                            accountBase
                            + accountMovements.Where(m => m.AccountId == account.AccountId && m.Date <= day).Sum(m => m.Signed)
                            - coveredOnAccount.Where(c => c.AccountId == account.AccountId && c.Date <= day).Sum(c => c.Amount);
                        var free = coveredOnAccount
                            .Where(c => c.AccountId == account.AccountId && c.Date > o.Date)
                            .Select(c => c.Date)
                            .Distinct()
                            .Aggregate(FreeAt(o.Date), (min, day) => Math.Min(min, FreeAt(day)));
                        covered = Math.Min(Math.Min(effective, Math.Max(0m, free)), coveredCap ?? decimal.MaxValue);
                        shortfall = effective - covered;
                        status = shortfall == 0m
                            ? effective < amount ? PlanPlannedReserveStatus.TargetReached : PlanPlannedReserveStatus.Covered
                            : covered == 0m ? PlanPlannedReserveStatus.NotCovered : PlanPlannedReserveStatus.PartiallyCovered;
                        coveredOnAccount.Add((account.AccountId, o.Date, covered));
                        if (fund is not null && cap is { } capInAccount && covered > 0m)
                        {
                            // Covered up to the cap — nothing is left (no rounding residue of the conversion back).
                            leftToSetAside[fund.FundId] = covered == capInAccount
                                ? 0m
                                : Math.Max(0m, left - (ToBudgetCurrency(covered, account.CurrencyId, fund.CurrencyId) ?? 0m));
                            if (leftToSetAside[fund.FundId] == 0m)
                            {
                                _fundCoveredOn.TryAdd(fund.FundId, o.Date);
                            }
                        }
                    }
                }
                else if (requested is null && known && !account!.IsArchived)
                {
                    // An automatic amount without a rate: unknown, not a shortfall.
                    shortfall = 0m;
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
                        amount, o.CurrencyId, PlanRateBasis.Latest, null, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                }

                var planned = new PlanPlannedReserve(
                    o.ReservePlanId,
                    o.FundId,
                    fund?.Name ?? string.Empty,
                    o.AccountId,
                    known ? account!.WalletId : o.WalletId,
                    o.CurrencyId,
                    o.Date,
                    Latest(amount, o.CurrencyId),
                    reserved,
                    shortfallConverted,
                    status)
                {
                    Revision = o.Revision,
                    OriginalDate = o.OriginalDate ?? o.Date,
                    IsStrategy = o.IsStrategy,
                    Strategy = o.Strategy,
                    Priority = o.Priority,
                    OccurrenceStatus = o.Status,
                    NeedsReconciliation = o.NeedsReconciliation,
                    ExecutedAmount = o.ExecutedAmount,
                    Required = requested,
                    CoveredInAccountCurrency = requested is null ? null : covered,
                    ShortfallInAccountCurrency = requested is null ? null : shortfall,
                };
                _plannedReserves.Add(planned);
                return planned;
            }
        }

        // ---- #126/#127: budget items of the saved plan (debt repayment queue, goal saving) ----

        private readonly List<PlanFundBudgetResult> _fundBudgets = [];
        private IReadOnlyList<PlanFundBudgetInput>? _budgets;

        /// <summary>
        /// The budget items with their actual: the contributions of the month attributed by the fund kind at the time of the line
        /// (critic C2, R2-M1) — the debt repayment takes the lines of any fund that was a Debt then, the goal saving the lines of its
        /// goal fund that was not a Debt then (Goal or Unclassified), so one line is never the actual of both items after a type
        /// change. Converted into the budget currency (open month — Latest, closed — the rate of the line's date; a contribution
        /// without a rate — unknown, never 0). Incomplete by the same rule (critic R2-N1): the lines missing before the journal start
        /// predate the fund kinds (Unclassified), so only a goal saving whose fund's journal starts after the month start is incomplete.
        /// </summary>
        private IReadOnlyList<PlanFundBudgetInput> Budgets => _budgets ??= input.FundBudgets.Select(b =>
        {
            var monthStart = MonthStartOf(b.Month);
            var monthEnd = MonthEndOf(b.Month);
            var lines = input.FundContributions.Where(c => c.Date >= monthStart && c.Date <= monthEnd
                                                           && (b.Kind == PlanFundBudgetKind.DebtRepayment ? c.IsDebt : c.FundId == b.GoalFundId && !c.IsDebt)).ToList();
            // Critic M3: a closed month is history — each contribution at the historical rate of its own date (as the actual operations
            // of the calculator), so today's rate never rewrites it; an open month is distributed by Latest (one basis with its plan).
            var closed = monthEnd < _asOf;
            decimal? actual = 0m;
            decimal? actualConverted = 0m;
            foreach (var line in lines)
            {
                var converted = closed
                    ? ToCurrencyAt(line.Amount, line.CurrencyId, b.CurrencyId, line.Date)
                    : ToBudgetCurrency(line.Amount, line.CurrencyId, b.CurrencyId);
                actual = actual is { } sum && converted is { } c ? sum + c : null;
                actualConverted = actualConverted is { } total && ToCurrencyAt(line.Amount, line.CurrencyId, valuation.TargetCurrencyId, line.Date) is { } t
                    ? total + t
                    : null;
            }

            // Critic R2-N1: a line missing before the journal start was recorded before the fund kinds existed (the migration that
            // starts the journal classifies every existing fund as Unclassified), so it never counts for the debt repayment.
            var journalFrom = b.GoalJournalFrom ?? input.FundList.FirstOrDefault(f => f.FundId == b.GoalFundId)?.ReserveJournalFrom;
            var incomplete = b.Kind == PlanFundBudgetKind.GoalSaving && journalFrom is { } from && from > monthStart;
            return b with
            {
                Actual = monthStart > _asOf ? 0m : actual,
                ActualIncomplete = monthStart <= _asOf && incomplete,
                ClosedActualConverted = closed ? actualConverted : null,
            };
        }).ToList();
        private readonly Dictionary<FundId, DateOnly> _fundCoveredOn = [];
        private readonly HashSet<FundId> _fundRateMissing = [];

        private static DateOnly MonthStartOf(DateOnly date) => new(date.Year, date.Month, 1);

        private static DateOnly MonthEndOf(DateOnly date) => MonthStartOf(date).AddMonths(1).AddDays(-1);

        /// <summary>The funds a budget item targets: the debt queue (priority DESC, fund id) or the goal of a saving.</summary>
        private IReadOnlyList<PlanFundInput> BudgetTargets(PlanFundBudgetInput budget, Dictionary<FundId, PlanFundInput> funds) =>
            budget.Kind == PlanFundBudgetKind.DebtRepayment
                ? funds.Values.Where(f => f.InDebtQueue).OrderByDescending(f => f.Priority).ThenBy(f => f.FundId.Value).ToList()
                : budget.GoalFundId is { } goal && funds.TryGetValue(goal, out var fund) && fund.Kind == "Goal" ? [fund] : [];

        /// <summary>(fund, month) pairs where a budget item of the plan is authoritative for the fund (its own schedule is not added).</summary>
        private HashSet<(FundId, DateOnly)> BudgetedFundMonths(Dictionary<FundId, PlanFundInput> funds)
        {
            var result = new HashSet<(FundId, DateOnly)>();
            foreach (var budget in Budgets.Where(b => MonthEndOf(b.Month) >= _asOf))
            {
                foreach (var fund in BudgetTargets(budget, funds))
                {
                    result.Add((fund.FundId, MonthStartOf(budget.Month)));
                }
            }

            return result;
        }

        /// <summary>
        /// The distribution events of the open months within [asOf, To]: the first day of a future month, asOf in the current month;
        /// what is distributed — the planned amount, minus the contributions already made in the current month (they are reserves
        /// already, so they are not reserved twice; an unknown actual — the planned amount, conservatively).
        /// </summary>
        private List<(DateOnly Date, PlanFundBudgetInput Input, decimal Distributable)> BudgetEvents()
        {
            var events = new List<(DateOnly, PlanFundBudgetInput, decimal)>();
            foreach (var budget in Budgets.OrderBy(b => b.Month).ThenBy(b => b.Kind))
            {
                var monthStart = MonthStartOf(budget.Month);
                var date = monthStart < _asOf ? _asOf : monthStart;
                if (MonthEndOf(monthStart) < _asOf || date > input.To)
                {
                    continue;
                }

                var current = monthStart <= _asOf;
                // Critic C1: the actual only lowers what is still distributed (never below 0, never above the planned amount) — an
                // undo of the month (net negative actual) never enlarges the budget of the item.
                var distributable = current && budget.Actual is { } actual
                    ? Math.Clamp(budget.Amount - Math.Max(0m, actual), 0m, budget.Amount)
                    : budget.Amount;
                events.Add((date, budget, distributable));
            }

            return events;
        }

        /// <summary>
        /// #126: distributes a budget item sequentially over its funds — each gets min(the rest of the budget, what is left to provide
        /// for it: target − spent − reserved − the contributions planned so far, in the fund currency by Latest); the excess goes to
        /// the next; what no fund takes stays unallocated (free). A missing rate stops the distribution at that fund: its part and the
        /// rest are unknown (RateMissing), never 0 and never silently passed to the next debt. Each part is a planned reserve without
        /// an account (<see cref="PlanPlannedReserveStatus.Estimated"/>): it lowers free from its date, never cash.
        /// </summary>
        private void DistributeBudget(
            PlanFundBudgetInput budget, DateOnly date, decimal distributable, Dictionary<FundId, PlanFundInput> funds, Dictionary<FundId, decimal> leftToSetAside)
        {
            var targets = BudgetTargets(budget, funds);
            var allocations = new List<PlanFundBudgetAllocation>();
            var warnings = new List<string>();
            var available = distributable;
            var blocked = false;
            foreach (var fund in targets)
            {
                var knownLeft = LeftInFundCurrency(fund, leftToSetAside);
                if (!blocked && available <= 0m && knownLeft is null)
                {
                    // Codex review of #133: the budget is already exhausted — the fund gets nothing whatever its capacity, so an unknown
                    // capacity does not make the completed distribution (or a skipped month) unknown.
                    allocations.Add(new PlanFundBudgetAllocation(fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, 0m, 0m, null, PlanFundBudgetAllocationStatus.NotReached));
                    continue;
                }

                if (blocked)
                {
                    allocations.Add(new PlanFundBudgetAllocation(fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, null, null, knownLeft, PlanFundBudgetAllocationStatus.RateMissing));
                    continue;
                }

                if (knownLeft is not { } left)
                {
                    // Critic M1: a reserve of the fund without a rate — its capacity is unknown: the distribution stops here (as a
                    // missing rate of the debt currency), the rest is never silently given to the next fund.
                    blocked = true;
                    _fundRateMissing.Add(fund.FundId);
                    warnings.Add($"Нет курса для резерва «{fund.Name}» — распределение дальше неизвестно");
                    if (available > 0m)
                    {
                        valuation.Exclude(
                            PlanItemRef.FundReservePlan(budget.EntryId, fund.FundId, null, null, date), available, budget.CurrencyId,
                            PlanRateBasis.Latest, null, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                    }

                    allocations.Add(new PlanFundBudgetAllocation(fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, null, null, null, PlanFundBudgetAllocationStatus.RateMissing));
                    continue;
                }

                if (left <= 0m)
                {
                    allocations.Add(new PlanFundBudgetAllocation(
                        fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, 0m, 0m, 0m,
                        fund.RemainingToTarget <= 0m ? PlanFundBudgetAllocationStatus.Repaid : PlanFundBudgetAllocationStatus.AlreadyCovered));
                    continue;
                }

                if (available <= 0m)
                {
                    allocations.Add(new PlanFundBudgetAllocation(fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, 0m, 0m, left, PlanFundBudgetAllocationStatus.NotReached));
                    continue;
                }

                if (ToBudgetCurrency(left, fund.CurrencyId, budget.CurrencyId) is not { } cap)
                {
                    blocked = true;
                    _fundRateMissing.Add(fund.FundId);
                    warnings.Add($"Нет курса для «{fund.Name}» — распределение дальше неизвестно");
                    valuation.Exclude(
                        PlanItemRef.FundReservePlan(budget.EntryId, fund.FundId, null, null, date), available, budget.CurrencyId,
                        PlanRateBasis.Latest, null, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                    allocations.Add(new PlanFundBudgetAllocation(fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, null, null, left, PlanFundBudgetAllocationStatus.RateMissing));
                    continue;
                }

                var take = Math.Min(available, cap);
                available -= take;
                var inFund = take == cap ? left : ToBudgetCurrency(take, budget.CurrencyId, fund.CurrencyId) ?? 0m;
                var leftAfter = take == cap ? 0m : Math.Max(0m, left - inFund);
                leftToSetAside[fund.FundId] = leftAfter;
                if (leftAfter == 0m)
                {
                    _fundCoveredOn.TryAdd(fund.FundId, date);
                }

                decimal? reserved = valuation.TryRate(budget.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _) ? take * rate : null;
                if (reserved is null)
                {
                    valuation.Exclude(
                        PlanItemRef.FundReservePlan(budget.EntryId, fund.FundId, null, null, date), take, budget.CurrencyId,
                        PlanRateBasis.Latest, null, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
                }

                _plannedReserves.Add(new PlanPlannedReserve(
                    budget.EntryId, fund.FundId, fund.Name, null, null, budget.CurrencyId, date, Latest(take, budget.CurrencyId),
                    reserved, reserved is null ? null : 0m, PlanPlannedReserveStatus.Estimated)
                {
                    OriginalDate = MonthStartOf(budget.Month),
                    Strategy = "PlanBudget",
                    Priority = fund.Priority,
                    Required = take,
                    CoveredInAccountCurrency = take,
                    ShortfallInAccountCurrency = 0m,
                    BudgetEntryId = budget.EntryId,
                });
                allocations.Add(new PlanFundBudgetAllocation(
                    fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, take, inFund, leftAfter,
                    leftAfter == 0m ? PlanFundBudgetAllocationStatus.Covered : PlanFundBudgetAllocationStatus.Allocated));
            }

            if (targets.Count == 0 && distributable > 0m)
            {
                warnings.Add(budget.Kind == PlanFundBudgetKind.DebtRepayment ? "Нет долгов в очереди — бюджет свободен" : "Цель недоступна — сумма свободна");
            }

            _fundBudgets.Add(WithConverted(new PlanFundBudgetResult(
                budget.PlanId, MonthStartOf(budget.Month), budget.Kind, budget.EntryId, budget.GoalFundId, budget.CurrencyId, budget.Amount,
                budget.Actual, budget.ActualIncomplete, distributable, blocked ? null : available,
                blocked ? "RateMissing" : budget.Amount == 0m ? "Skipped" : targets.Count == 0 ? "NoTargets" : "Ok",
                allocations, warnings)));
        }

        /// <summary>The budget items of the closed months (history: planned and actual only) and of the months after To (not distributed).</summary>
        private IEnumerable<PlanFundBudgetResult> UndistributedBudgets() =>
            Budgets
                .Where(b => !_fundBudgets.Any(r => r.EntryId == b.EntryId && r.Month == MonthStartOf(b.Month) && r.PlanId == b.PlanId))
                .Select(b => MonthEndOf(b.Month) < _asOf
                    ? ClosedConverted(new PlanFundBudgetResult(
                        b.PlanId, MonthStartOf(b.Month), b.Kind, b.EntryId, b.GoalFundId, b.CurrencyId, b.Amount, b.Actual, b.ActualIncomplete,
                        null, null, "Closed", [], []), b.ClosedActualConverted)
                    : WithConverted(new PlanFundBudgetResult(
                        b.PlanId, MonthStartOf(b.Month), b.Kind, b.EntryId, b.GoalFundId, b.CurrencyId, b.Amount, b.Actual, b.ActualIncomplete,
                        null, null, "OutsideRange", [], [])));

        /// <summary>
        /// Critic M3: a closed month in the calculation currency by the historical policy of the facts — the planned amount at the rate of
        /// the month end, the actual as the sum of its contributions at the rates of their dates; null — no rate (never Latest).
        /// </summary>
        private PlanFundBudgetResult ClosedConverted(PlanFundBudgetResult b, decimal? actualConverted) => b with
        {
            PlannedConverted = ToCurrencyAt(b.Planned, b.CurrencyId, valuation.TargetCurrencyId, MonthEndOf(b.Month)),
            ActualConverted = actualConverted,
            AllocatedConverted = 0m,
            ForecastConverted = actualConverted,
        };

        /// <summary>An amount in another currency at the historical rates of <paramref name="date"/>; null without a rate (never 1:1).</summary>
        private decimal? ToCurrencyAt(decimal amount, CurrencyId from, CurrencyId to, DateOnly date)
        {
            if (from == to)
            {
                return amount;
            }

            return valuation.TryRate(from, PlanRateBasis.Historical, date, out var fromRate, out _)
                   && valuation.TryRate(to, PlanRateBasis.Historical, date, out var toRate, out _)
                   && toRate != 0m
                ? amount * fromRate / toRate
                : null;
        }

        /// <summary>The amounts of a budget item in the calculation currency (Latest).</summary>
        private PlanFundBudgetResult WithConverted(PlanFundBudgetResult b)
        {
            decimal? Calc(decimal? amount) => amount is { } a ? ToBudgetCurrency(a, b.CurrencyId, valuation.TargetCurrencyId) : null;
            decimal? allocated = b.Status is "Closed" or "OutsideRange" ? 0m
                : b.Allocations.Any(a => a.Amount is null) ? null : b.Allocations.Sum(a => a.Amount!.Value);
            return b with
            {
                PlannedConverted = Calc(b.Planned),
                ActualConverted = Calc(b.Actual),
                AllocatedConverted = Calc(allocated),
                ForecastConverted = b.Actual is { } actual && allocated is { } alloc ? Calc(actual + alloc) : null,
            };
        }

        /// <summary>
        /// #126: the coverage forecast of every queued debt — the month its last planned contribution of the projection covers it.
        /// Only when a debt repayment item takes part. Late: the return date is before the covered month end (or before the horizon
        /// end without coverage); overdue: the date passed with something still to return.
        /// </summary>
        private IReadOnlyList<PlanDebtForecast> DebtQueue()
        {
            if (!input.FundBudgets.Any(b => b.Kind == PlanFundBudgetKind.DebtRepayment))
            {
                return [];
            }

            var queue = input.FundList.Where(f => f.InDebtQueue).OrderByDescending(f => f.Priority).ThenBy(f => f.FundId.Value).ToList();
            var result = new List<PlanDebtForecast>(queue.Count);
            foreach (var fund in queue)
            {
                // Critic M1: a reserve without a rate — what is left to provide now is unknown (null), never the whole remainder.
                decimal? leftNow = FundReservedInFundCurrency(fund) is { } reserved ? Math.Max(0m, fund.RemainingToTarget - reserved) : null;
                var overdue = fund.TargetDate is { } due && due < _asOf && fund.RemainingToTarget > 0m;
                DateOnly? coveredOn = leftNow == 0m ? null : _fundCoveredOn.TryGetValue(fund.FundId, out var on) ? on : null;
                DateOnly? coveredMonth = coveredOn is { } d ? MonthStartOf(d) : null;
                var rateMissing = (leftNow is null || _fundRateMissing.Contains(fund.FundId)) && coveredMonth is null && leftNow != 0m
                                  && fund.RemainingToTarget > 0m;
                var beyond = leftNow > 0m && coveredMonth is null && !rateMissing;
                // Critic M2: the exact coverage date (a future part is dated the 1st of its month) against the return date — covered
                // on 1 January is in time for 15 January.
                var risk = fund.TargetDate is { } limit && fund.RemainingToTarget > 0m && !overdue
                           && ((coveredOn is { } covered && covered > limit) || (beyond && limit <= input.To));
                var status = fund.RemainingToTarget <= 0m ? "Repaid"
                    : leftNow == 0m ? "Covered"
                    : rateMissing ? "RateMissing"
                    : beyond ? "BeyondHorizon"
                    : "Forecast";
                result.Add(new PlanDebtForecast(
                    fund.FundId, fund.Name, fund.Priority, fund.CurrencyId, fund.RemainingToTarget, leftNow, coveredMonth, beyond, rateMissing,
                    fund.TargetDate, overdue, risk, status));
            }

            return result;
        }

        /// <summary>
        /// What is left to set aside for the fund now (fund currency), after the planned reserves covered so far; null — its reserve has
        /// an allocation without a rate (critic M1: unknown, never treated as 0).
        /// </summary>
        private decimal? LeftInFundCurrency(PlanFundInput fund, Dictionary<FundId, decimal> leftToSetAside)
        {
            if (!leftToSetAside.TryGetValue(fund.FundId, out var left))
            {
                if (FundReservedInFundCurrency(fund) is not { } reserved)
                {
                    return null;
                }

                left = Math.Max(0m, fund.RemainingToTarget - reserved);
                leftToSetAside[fund.FundId] = left;
            }

            return left;
        }

        /// <summary>What is left to set aside for the occurrence's fund, in the account currency; null — unknown fund, reserve or rate.</summary>
        private decimal? LeftToSetAside(PlanReserveOccurrenceInput o, Dictionary<FundId, PlanFundInput> funds, Dictionary<FundId, decimal> leftToSetAside) =>
            funds.TryGetValue(o.FundId, out var fund) && LeftInFundCurrency(fund, leftToSetAside) is { } left
                ? ToBudgetCurrency(left, fund.CurrencyId, o.CurrencyId)
                : null;

        /// <summary>
        /// The lowest free of [from, to] on the mandatory trajectory as planned so far (calculation currency), at the intraday
        /// checkpoints of R2 — obligations before the incomes of a day, then the end of the day
        /// (<see cref="ProjectionTrajectory.IntradayMinimumFree"/>, #95): cash and reserves now, the forecast movements with their
        /// releases, the necessary budget estimates and the planned reserves already valued — the discretionary budget
        /// estimates are not obligations (ADR-0020 §3–§4).
        /// </summary>
        private decimal MandatoryFreeMinimum(DateOnly from, DateOnly to) =>
            ProjectionTrajectory.Build(
                    _asOf,
                    _cashNow,
                    _reservedNow,
                    MovementChanges()
                        .Concat(_budgetOutflows.Where(b => b.Necessary).Select(b => new TrajectoryChange(b.Date, -b.Converted)))
                        .Concat(ValuedPlannedReserves().Select(p => new TrajectoryChange(p.Date, 0m, p.Reserved!.Value))))
                .IntradayMinimumFree(from, to)!.Value.Free;

        /// <summary>R3: reasons that make the reserves (and free) partial up to <paramref name="to"/>.</summary>
        private IEnumerable<string> PlannedReserveReasons(DateOnly to)
        {
            var reconcile = _plannedReserves.Where(p => p.NeedsReconciliation && p.Date <= to).Select(p => p.FundName).Distinct().ToList();
            if (reconcile.Count > 0)
            {
                yield return $"Взнос требует сверки: {string.Join(", ", reconcile.Select(n => $"«{n}»"))}";
            }

            var unavailable = _plannedReserves.Count(p => p.Status == PlanPlannedReserveStatus.AccountUnavailable && p.Date <= to);
            if (unavailable > 0)
            {
                yield return $"Счёт взноса недоступен: {unavailable}";
            }

            // #126/#127: a budget item of the plan has no account or day of its own — the free of an account/day is an estimate.
            if (_plannedReserves.Any(p => p.Status == PlanPlannedReserveStatus.Estimated && p.Date <= to))
            {
                yield return "Взносы статей плана — месячная оценка без счёта";
            }

            if (_fundBudgets.Any(b => b.Status == "RateMissing" && b.Month <= to))
            {
                yield return "Погашение долгов: нет курса для части распределения";
            }
        }

        // ---- Budgets in the forecast (ADR-0017 §13, rule of the owner) ----

        /// <summary>A daily share of a budget estimate, valued in the calculation currency (Latest).</summary>
        private sealed record PlanBudgetOutflow(
            DateOnly Date, BudgetId BudgetId, ExpenseCategoryId ExpenseCategoryId, decimal Converted, bool Necessary = false, Guid? AssignmentId = null);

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

            /// <summary>R1b: the limit is limited by two or more chosen budgets of the month (not summed, not in the forecast).</summary>
            public bool IsConflict { get; init; }

            /// <summary>R1b: the budget is in the month's choice.</summary>
            public bool IsSelected { get; init; } = true;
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
                // R1b: a plan confirmed as the loan schedule is not a flow of its own — the loan payment counts instead.
                .Where(o => !o.RepresentsLoan)
                // Вычитаются только планы, входящие в прогноз той же области: план кошелька вне области в прогноз не
                // попадает, поэтому оценку по бюджету он не уменьшает (ревью #58, R3; ADR-0017 §13).
                .Where(o => MembershipOf(o.WalletId) == PlanScopeMembership.InScope)
                .Select(o => (Occurrence: o, Projection: OverduePolicy.Carry(o.EffectiveDate, _asOf)))
                .ToList();

            // R1b (ADR-0020 §2): the still expected loan payments of the scope count against the category of the loan's explicit
            // expense type; a loan without the mapping makes the budget coverage of its months partial.
            var loanTypes = input.Loans.ToDictionary(l => l.LoanId);
            var loanPayments = _items
                .Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem && i.ScopeMembership == PlanScopeMembership.InScope
                            && i.Remaining.Amount > 0m && i.EffectiveDate is not null)
                .Select(i => (Item: i, Loan: loanTypes[i.LoanId!.Value], Projection: OverduePolicy.Carry(i.EffectiveDate!.Value, _asOf)))
                .ToList();
            var selections = input.BudgetSelectionList.ToDictionary(s => new DateOnly(s.Month.Year, s.Month.Month, 1));

            foreach (var budget in input.BudgetList.OrderBy(b => b.Month))
            {
                var monthStart = new DateOnly(budget.Month.Year, budget.Month.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                selections.TryGetValue(monthStart, out var selection);
                var budgetSelected = selection?.EffectiveBudgetIds.Contains(budget.BudgetId) ?? true;
                foreach (var category in budget.Categories)
                {
                    var conflict = selection?.ConflictCategoryIds.Contains(category.ExpenseCategoryId) ?? false;
                    if (monthEnd < _asOf)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, 0m, null, null, null, false, false, false)
                        {
                            IsConflict = conflict,
                            IsSelected = budgetSelected,
                        });
                        continue;
                    }

                    var types = category.OperationTypeIds.ToHashSet();
                    var planned = 0m;
                    var plannedMissing = false;
                    // #95 (ADR-0020 §2): a budget left out of the month's choice, or a conflicting category, never enters the
                    // forecast — an amount it misses (no rate) leaves only the budgets block incomplete, not the forecast or the
                    // (mandatory) trajectory of the chosen budgets.
                    PlanMetric[] missingMetrics = budgetSelected && !conflict ? [PlanMetric.Budgets, PlanMetric.Forecast] : [PlanMetric.Budgets];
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
                            o.Remaining, o.CurrencyId, PlanRateBasis.Latest, null, missingMetrics);
                    }

                    foreach (var (item, _, _) in loanPayments.Where(x => x.Projection >= monthStart && x.Projection <= monthEnd
                                                                         && x.Loan.ExpenseOperationTypeId is { } t && types.Contains(t)))
                    {
                        if (ToBudgetCurrency(item.Remaining.Amount, item.CurrencyId, budget.CurrencyId) is { } converted)
                        {
                            planned += converted;
                            continue;
                        }

                        plannedMissing = true;
                        valuation.Exclude(
                            PlanItemRef.LoanItem(item.LoanId!.Value, item.Position!.Value), item.Remaining.Amount, item.CurrencyId,
                            PlanRateBasis.Latest, null, PlanMetric.Budgets);
                    }

                    var estimateFrom = monthStart > _asOf ? monthStart : _asOf;
                    if (plannedMissing)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, null, null, estimateFrom, monthEnd, false, true, false)
                        {
                            IsConflict = conflict,
                            IsSelected = budgetSelected,
                        });
                        continue;
                    }

                    var estimate = Math.Max(0m, category.Limit - category.Actual - planned);
                    // R1b (ADR-0020 §2): only the chosen budgets, and a category limited by two of them is not summed.
                    var inForecast = _scope.UnassignedInScope && budgetSelected && !conflict;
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
                                _budgetOutflows.Add(new PlanBudgetOutflow(
                                    estimateFrom.AddDays(i), budget.BudgetId, category.ExpenseCategoryId, amount * rate, category.IsNecessary));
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
                        budget, category, monthStart, monthEnd, planned, estimate, estimateFrom, monthEnd, inForecast, false, estimateRateMissing)
                    {
                        IsConflict = conflict,
                        IsSelected = budgetSelected,
                    });
                }
            }

            // Months (current or future) whose chosen budgets exist and that have a payment of a loan without an expense type.
            foreach (var month in _budgetEstimates.Where(e => e.MonthEnd >= _asOf && e.IsSelected).Select(e => e.MonthStart).Distinct())
            {
                var monthEnd = month.AddMonths(1).AddDays(-1);
                foreach (var name in loanPayments
                             .Where(x => x.Loan.ExpenseOperationTypeId is null && x.Projection >= month && x.Projection <= monthEnd)
                             .Select(x => x.Loan.Name)
                             .Distinct())
                {
                    _unmappedLoanMonths.Add((month, name));
                }
            }

            _budgetOutflows.Sort((x, y) => x.Date.CompareTo(y.Date));
        }

        // ---- Assignments of the saved plan (ADR-0020 §5, R4) ----

        /// <summary>
        /// For every month of the applied plan up to the month of To: an everyday assignment — limit (plan currency),
        /// actual expenses of its types in the scope from the 1st to min(asOf, month end) by Latest rates, still expected planned
        /// expenses and loan payments of its types (as for a budget, ADR-0017 §13), residual estimate
        /// max(0, limit − actual − planned) spread evenly from max(asOf, 1st) to the month end as a discretionary outflow (not in
        /// the mandatory trajectory — B bounds the daily limit instead, no double deduction). A budget category link only reads
        /// the category's values from the chosen budgets of the month: the budget estimate is already in the forecast, nothing
        /// is added (one limit once). An everyday assignment overlapping a category of a chosen budget of the month is not in
        /// the forecast (Conflict). A closed month has only its limit.
        /// </summary>
        private void BuildAssignments()
        {
            // #114 (ADR-0024 §3): a legacy overlap of a month — no exact plan-dependent assignment there; the metrics that would
            // include it are partial (facts, schedules, obligations and reserves are counted as usual, once).
            var lastPlanMonth = new DateOnly(input.To.Year, input.To.Month, 1);
            foreach (var conflict in input.PlanConflicts.Where(c => c.Month <= lastPlanMonth && c.Month.AddMonths(1).AddDays(-1) >= _asOf))
            {
                AddGlobalReason(conflict.Reason ?? PlanApplicabilityPolicy.ConflictReason(conflict.Plans.Select(p => p.Name), conflict.Month));
            }

            if (input.AssignmentPlans.Count == 0)
            {
                return;
            }

            var lastMonth = new DateOnly(input.To.Year, input.To.Month, 1);
            var expected = input.Occurrences.Concat(input.BudgetTailOccurrenceList)
                .DistinctBy(o => MovementIdentity.Occurrence(o.PlannedTransactionId, o.OccurrenceDate))
                .Where(o => o.Direction == PlanDirection.Expense && o.Remaining > 0m && !o.PlanFinished && !o.RepresentsLoan)
                .Where(o => MembershipOf(o.WalletId) == PlanScopeMembership.InScope)
                .Select(o => (Occurrence: o, Projection: OverduePolicy.Carry(o.EffectiveDate, _asOf)))
                .ToList();
            var loanTypes = input.Loans.ToDictionary(l => l.LoanId);
            var loanPayments = _items
                .Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem && i.ScopeMembership == PlanScopeMembership.InScope
                            && i.Remaining.Amount > 0m && i.EffectiveDate is not null)
                .Select(i => (Item: i, Loan: loanTypes[i.LoanId!.Value], Projection: OverduePolicy.Carry(i.EffectiveDate!.Value, _asOf)))
                .ToList();

            foreach (var plan in input.AssignmentPlans)
            {
                _appliedPlans.Add(BuildAssignmentsOf(plan, lastMonth, expected, loanPayments));
            }

            _budgetOutflows.Sort((x, y) => x.Date.CompareTo(y.Date));
        }

        /// <summary>The assignments of one applied plan in the months it applies to (never two plans in one month).</summary>
        private PlanAssignments BuildAssignmentsOf(
            PlanAssignmentPlanInput plan,
            DateOnly lastMonth,
            IReadOnlyList<(PlanOccurrenceInput Occurrence, DateOnly Projection)> expected,
            IReadOnlyList<(PlanScheduleItemResult Item, LoanScheduleInput Loan, DateOnly Projection)> loanPayments)
        {
            var _assignments = new List<PlanAssignmentResult>();
            foreach (var month in plan.Months.Where(m => m.Month <= lastMonth).OrderBy(m => m.Month))
            {
                var monthStart = month.Month;
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                var closed = monthEnd < _asOf;
                var states = _budgetEstimates.Where(e => e.MonthStart == monthStart && e.IsSelected).ToList();
                foreach (var item in month.Items)
                {
                    if (item.Kind == PlanAssignmentKind.BudgetCategory)
                    {
                        // #98: the category types — what the matrix attributes to the link (its scheduled expenses are inside it).
                        var category = states.FirstOrDefault(e => e.Category.ExpenseCategoryId.Value == item.SourceId)?.Category;
                        _assignments.Add(BudgetLink(item, monthStart, closed, states, plan.CurrencyId) with
                        {
                            OperationTypeIds = category?.OperationTypeIds ?? [],
                        });
                        continue;
                    }


                    var limit = item.Amount ?? 0m;
                    var types = item.OperationTypeIds.ToHashSet();
                    var rateMissing = false;
                    var actual = 0m;
                    if (monthStart <= _asOf)
                    {
                        foreach (var fact in FactPolicy.CashFlow(_facts, monthStart, Min(monthEnd, _asOf), _scope)
                                     .Where(f => f.Class == MovementClass.Expense && f.Operation.OperationTypeId is { } t && types.Contains(t)))
                        {
                            if (ToBudgetCurrency(fact.Operation.Amount, fact.Operation.CurrencyId, plan.CurrencyId) is { } converted)
                            {
                                actual += converted;
                            }
                            else
                            {
                                rateMissing = true;
                            }
                        }
                    }

                    if (closed)
                    {
                        // R5: a closed month keeps its limit and shows its fact (plan/fact matrix); no estimate, nothing in the forecast.
                        _assignments.Add(new PlanAssignmentResult(
                            monthStart, item.Kind, item.SourceId, item.Name, limit, rateMissing ? null : actual, null, null, false,
                            PlanAssignmentStatus.Closed, rateMissing ? "Нет курса для части сумм" : null));
                        continue;
                    }

                    var planned = 0m;
                    foreach (var (o, _) in expected.Where(x => x.Projection >= monthStart && x.Projection <= monthEnd
                                                               && types.Contains(x.Occurrence.OperationTypeId)))
                    {
                        if (ToBudgetCurrency(o.Remaining, o.CurrencyId, plan.CurrencyId) is { } converted)
                        {
                            planned += converted;
                        }
                        else
                        {
                            rateMissing = true;
                        }
                    }

                    foreach (var (payment, _, _) in loanPayments.Where(x => x.Projection >= monthStart && x.Projection <= monthEnd
                                                                            && x.Loan.ExpenseOperationTypeId is { } t && types.Contains(t)))
                    {
                        if (ToBudgetCurrency(payment.Remaining.Amount, payment.CurrencyId, plan.CurrencyId) is { } converted)
                        {
                            planned += converted;
                        }
                        else
                        {
                            rateMissing = true;
                        }
                    }

                    if (rateMissing)
                    {
                        AddGlobalReason($"Назначение «{item.Name}» без курса — не в прогнозе");
                        _assignments.Add(new PlanAssignmentResult(
                            monthStart, item.Kind, item.SourceId, item.Name, limit, null, null, null, false, PlanAssignmentStatus.RateMissing,
                            "Нет курса для части сумм"));
                        continue;
                    }

                    var estimate = Math.Max(0m, limit - actual - planned);
                    var overlap = states.FirstOrDefault(e => !e.IsConflict && e.Category.OperationTypeIds.Any(types.Contains));
                    if (overlap is not null)
                    {
                        _assignments.Add(new PlanAssignmentResult(
                            monthStart, item.Kind, item.SourceId, item.Name, limit, actual, planned, estimate, false, PlanAssignmentStatus.Conflict,
                            $"Пересекается с бюджетом категории «{overlap.Category.Name}» — свяжите назначение с бюджетом"));
                        continue;
                    }

                    var inForecast = _scope.UnassignedInScope && estimate > 0m;
                    if (inForecast)
                    {
                        if (valuation.TryRate(plan.CurrencyId, PlanRateBasis.Latest, null, out var rate, out _))
                        {
                            var from = monthStart > _asOf ? monthStart : _asOf;
                            var days = monthEnd.DayNumber - from.DayNumber + 1;
                            var share = Math.Round(estimate / days, ShareDecimals, MidpointRounding.ToZero);
                            for (var i = 0; i < days; i++)
                            {
                                var amount = i == days - 1 ? estimate - share * (days - 1) : share;
                                _budgetOutflows.Add(new PlanBudgetOutflow(
                                    from.AddDays(i), default, default, amount * rate, false, item.SourceId));
                            }
                        }
                        else
                        {
                            AddGlobalReason($"Назначение «{item.Name}» без курса — не в прогнозе");
                            _assignments.Add(new PlanAssignmentResult(
                                monthStart, item.Kind, item.SourceId, item.Name, limit, actual, planned, estimate, false,
                                PlanAssignmentStatus.RateMissing, "Нет курса валюты плана"));
                            continue;
                        }
                    }

                    _assignments.Add(new PlanAssignmentResult(
                        monthStart, item.Kind, item.SourceId, item.Name, limit, actual, planned, estimate, inForecast, PlanAssignmentStatus.Ok, null));
                }
            }

            // #98: the types of an everyday assignment — what the matrix attributes to it (its scheduled expenses are inside it).
            for (var i = 0; i < _assignments.Count; i++)
            {
                var a = _assignments[i];
                if (a.Kind == PlanAssignmentKind.Everyday)
                {
                    var types = plan.Months.First(m => m.Month == a.Month).Items.First(x => x.Kind == a.Kind && x.SourceId == a.SourceId).OperationTypeIds;
                    _assignments[i] = a with { OperationTypeIds = types };
                }
            }

            return new PlanAssignments(
                plan.PlanId, plan.Name, plan.CurrencyId, plan.From, plan.To, plan.Months.Select(m => m.Month).OrderBy(m => m).ToList(),
                _assignments);
        }

        private void AddGlobalReason(string reason)
        {
            if (!_globalForecastReasons.Contains(reason))
            {
                _globalForecastReasons.Add(reason);
            }
        }

        /// <summary>A budget category link of a month: the values of the category in the chosen budgets, in the plan currency.</summary>
        private PlanAssignmentResult BudgetLink(
            PlanAssignmentInput item, DateOnly monthStart, bool closed, IReadOnlyList<BudgetEstimateState> states, CurrencyId planCurrency)
        {
            var categoryStates = states.Where(e => e.Category.ExpenseCategoryId.Value == item.SourceId).ToList();
            if (categoryStates.Count == 0)
            {
                return new PlanAssignmentResult(
                    monthStart, item.Kind, item.SourceId, item.Name, null, null, null, null, false, PlanAssignmentStatus.NoBudget,
                    "В бюджетах месяца нет лимита этой категории");
            }

            var state = categoryStates[0];
            var name = state.Category.Name;
            if (state.IsConflict)
            {
                return new PlanAssignmentResult(
                    monthStart, item.Kind, item.SourceId, name, null, null, null, null, false, PlanAssignmentStatus.Conflict,
                    "Категорию ограничивают два бюджета месяца — выберите один");
            }

            var currency = state.Budget.CurrencyId;
            var limit = ToBudgetCurrency(state.Category.Limit, currency, planCurrency);
            if (limit is null)
            {
                return new PlanAssignmentResult(
                    monthStart, item.Kind, item.SourceId, name, null, null, null, null, false, PlanAssignmentStatus.RateMissing,
                    "Нет курса валюты бюджета");
            }

            if (closed)
            {
                // R5: the fact of the closed month in the plan currency (null without a rate); no estimate.
                return new PlanAssignmentResult(
                    monthStart, item.Kind, item.SourceId, name, limit, ToBudgetCurrency(state.Category.Actual, currency, planCurrency), null, null,
                    false, PlanAssignmentStatus.Closed, null);
            }

            if (state.PlannedRateMissing || state.EstimateRateMissing)
            {
                return new PlanAssignmentResult(
                    monthStart, item.Kind, item.SourceId, name, limit, null, null, null, false, PlanAssignmentStatus.RateMissing,
                    "Нет курса для части сумм бюджета");
            }

            var actual = ToBudgetCurrency(state.Category.Actual, currency, planCurrency);
            var planned = state.Planned is { } p ? ToBudgetCurrency(p, currency, planCurrency) : null;
            var estimate = state.Estimate is { } e ? ToBudgetCurrency(e, currency, planCurrency) : null;
            return new PlanAssignmentResult(
                monthStart, item.Kind, item.SourceId, name, limit, actual, planned, estimate, state.InForecast, PlanAssignmentStatus.Ok, null);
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
                                        remainingDays)
                                    {
                                        Necessary = e.Category.IsNecessary,
                                        IsConflict = e.IsConflict,
                                    };
                                }).ToList(),
                                budget.UnbudgetedActual,
                                budget.ExcludedOperationCount)
                            {
                                IsSelected = g.First().IsSelected,
                            };
                        })
                        .ToList();
                    var selection = input.BudgetSelectionList.FirstOrDefault(s => new DateOnly(s.Month.Year, s.Month.Month, 1) == monthStart);
                    return new PlanBudgetMonth($"{monthStart:yyyy-MM}", budgets)
                    {
                        Selection = new PlanBudgetMonthSelection(
                            selection?.IsExplicit ?? false,
                            selection is { ConflictCategoryIds.Count: > 0 },
                            selection?.ConflictCategoryIds.OrderBy(c => c.Value).ToList() ?? [],
                            selection?.MissingBudgetIds.OrderBy(b => b.Value).ToList() ?? []),
                    };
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

            // R1b (ADR-0020 §2): overlapping chosen budgets are not summed; a loan payment without an expense type is not counted.
            var conflicts = states.Where(e => e.IsConflict && e.MonthEnd >= _asOf).Select(e => e.Category.ExpenseCategoryId).Distinct().Count();
            if (conflicts > 0)
            {
                reasons.Add($"Бюджеты пересекаются по категориям: {conflicts}");
            }

            reasons.AddRange(_unmappedLoanMonths
                .Where(m => m.MonthStart <= to && m.MonthStart.AddMonths(1).AddDays(-1) >= from)
                .Select(m => $"Кредит без типа расхода: «{m.LoanName}»")
                .Distinct());
            return reasons;
        }

        private IEnumerable<string> BudgetForecastReasons(DateOnly from, DateOnly to)
        {
            var start = Max(from, _asOf);
            // #95: only the budgets that may enter the forecast (chosen, not in conflict) can leave it incomplete.
            if (_budgetEstimates.Any(e => (e.PlannedRateMissing || e.EstimateRateMissing) && e.IsSelected && !e.IsConflict && e.Overlaps(start, to)))
            {
                yield return "Оценка бюджетов без курса";
            }

            if (_budgetEstimates.Any(e => e.IsConflict && e.IsSelected && e.Overlaps(start, to)))
            {
                yield return "Бюджеты пересекаются — выберите набор";
            }
        }

        // ---- R1b (ADR-0020 §2): explicit links — Pending duplicates and payments whose account is unknown ----

        /// <summary>
        /// Pending plan ↔ loan pairs taking part in [from, to]: both the plan and the loan have a forecast movement there. Only
        /// there the forecast may count one payment twice; elsewhere (and without a link) the flows are independent.
        /// </summary>
        private IEnumerable<string> PendingDuplicateReasons(DateOnly from, DateOnly to) =>
            _pendingPairs.Count == 0
                ? []
                : LoanLinkAttribution.PossibleDuplicateReasons(
                    _pendingPairs,
                    _attributedMovements ??= _movements
                        .Where(m => m.SourceType is PlanScheduleSourceType.PlannedOccurrence or PlanScheduleSourceType.LoanScheduleItem)
                        .Select(m => m.SourceType == PlanScheduleSourceType.LoanScheduleItem
                            ? AttributedMovement.Loan(m.LoanId!.Value, m.ProjectionDate)
                            : AttributedMovement.Plan(m.PlannedTransactionId!.Value, m.ProjectionDate))
                        .ToList(),
                    Max(from, _asOf),
                    to);

        private List<AttributedMovement>? _attributedMovements;

        /// <summary>A fund-linked forecast payment in [asOf, to] without a known account: its reserve is not released.</summary>
        private bool UnknownReleaseUpTo(DateOnly to) =>
            _movements.Any(m => m.ReserveRelease == PlanReserveReleaseStatus.UnknownSource && m.ProjectionDate <= to);

        /// <summary>
        /// Reason of a free coverage that is only a conservative lower bound (a reserve not released, ADR-0020 §2); the daily
        /// limit (R2) stays a value with it, unlike the other reasons.
        /// </summary>
        public const string UnknownReleaseText = FinancialPlanCalculator.UnknownReleaseReason;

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
                forecastReasons.AddRange(PendingDuplicateReasons(from, to).Distinct());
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

                    reservedReasons.AddRange(PlannedReserveReasons(to));

                    // R1b (ADR-0020 §2): a linked payment without a known account releases nothing — only the dependent
                    // metrics (reserved, free) are partial; cash is complete.
                    if (UnknownReleaseUpTo(to))
                    {
                        reservedReasons.Add(UnknownReleaseText);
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
            || BudgetForecastReasons(_asOf, to).Any()
            || PendingDuplicateReasons(_asOf, to).Any();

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

            // R1b: the reason of a Pending duplicate is named, so a consumer (the daily limit, R2) can show why it is blocked.
            cash.AddRange(PendingDuplicateReasons(_asOf, to).Distinct());

            var free = new List<string>(cash);
            if (UnknownReleaseUpTo(to))
            {
                free.Add(UnknownReleaseText);
            }

            if (valuation.Exclusions.Any(e => e.Item.SourceType == PlanExclusionSource.FundAllocation))
            {
                free.Add("Аллокации фондов без курса не учтены");
            }

            var unvalued = _plannedReserves.Count(p => p.Reserved is null && p.Date <= to);
            if (unvalued > 0)
            {
                free.Add($"Плановые резервы без курса: {unvalued}");
            }

            free.AddRange(PlannedReserveReasons(to));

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
        /// (the carried balance) and every date with movements, budget shares or covered planned reserves. Reserved grows by the
        /// covered planned reserves and falls by the releases of payments with a known account (R1b, ADR-0020 §2), so the
        /// minimum of free has its own date.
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

            if (input.BudgetSelectionList.Any(sel => sel.MissingBudgetIds.Count > 0))
            {
                result.Add("Выбранный бюджет удалён — исключён");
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

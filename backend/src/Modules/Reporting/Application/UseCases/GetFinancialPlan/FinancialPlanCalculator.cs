using LupexWallet.Funds.Application;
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
        private readonly List<PlanCoverageReason> _globalForecastReasons = [];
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
        // #160: the reserve pairs without a rate — of the coverage now (position) and of the forecast releases (pair and amount).
        private readonly List<PlanCoverageReason> _reserveRateReasons = [];
        private readonly List<(DateOnly Date, PlanCoverageReason Reason)> _releaseRateReasons = [];

        public FinancialPlanResult Execute()
        {
            BuildPosition();
            BuildSchedule();
            BuildLoans();
            BuildActual();
            BuildMovements();
            BuildBudgetEstimates();
            BuildAssignments();
            BuildPlannedReserves();
            BuildTrajectory();
            CollectGlobalForecastReasons();

            var timeframe = TimeframeOf(input.From, input.To, _asOf);
            // Before the totals: its exclusions (fund allocations without a rate) mark the coverage of ReservedBalance.
            var reserves = BuildReserves(timeframe);
            var totals = Totals(input.From, input.To);
            // #142: an exclusion names every metric of the period it really leaves incomplete — the ones whose coverage refers to
            // it (a movement without a rate: the forecast, and through it the cash and the free at the end of the period).
            foreach (var metric in totals.Coverage)
            {
                valuation.AddMetric(
                    metric.Details.Where(d => d.Scope == PlanReasonScope.Metric).SelectMany(d => d.ExclusionIds), metric.Metric);
            }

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
                ReserveRateReasons = _reserveRateReasons.ToList(),
                LoanExpenseTypes = input.Loans
                    .Where(l => l.ExpenseOperationTypeId is not null)
                    .ToDictionary(l => l.LoanId, l => l.ExpenseOperationTypeId!.Value),
            };
        }

        private bool InPeriod(DateOnly? date) => date is { } d && d >= input.From && d <= input.To;

        // ---- Position (ADR-0017 §5, «Остатки»): cash and reserves of the scope accounts, Latest basis ----

        private void BuildPosition()
        {
            // #160 (ADR-0032 §3): the reserved of an account after the coverage of its wallet (the same numbers as free-funds) —
            // whole-wallet positions included; without a coverage (calculator tests) the addressed positions in the account currency.
            var position = PositionPolicy.Calculate(
                _scopeAccounts.Select(a => new PositionAccount(
                    a.WalletId, a.AccountId, a.CurrencyId, a.CurrentBalance,
                    input.AccountReservations is { } reservations
                        ? reservations.GetValueOrDefault(a.AccountId)
                        : input.FundAllocations
                            .Where(f => f.AccountId == a.AccountId && (f.CurrencyId is null || f.CurrencyId == a.CurrencyId))
                            .Sum(f => f.Amount))),
                currencyId => valuation.TryRate(currencyId, PlanRateBasis.Latest, null, out var rate, out _) ? rate : null);
            foreach (var account in position.Excluded)
            {
                valuation.Exclude(
                    PlanItemRef.Account(account.WalletId, account.AccountId), account.Balance, account.CurrencyId,
                    PlanRateBasis.Latest, null, PlanMetric.CashBalance, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
            }

            _positionPartial = position.IsPartial;
            // #160: a pair without a rate in the coverage of a scope wallet — the reserve is not zero, reserved/free are partial.
            _reserveRateReasons.Clear();
            foreach (var missing in input.ReserveMissingRates
                         .Where(m => _scope.WalletIds.Contains(m.WalletId))
                         .GroupBy(m => (m.FromCurrencyId, m.ToCurrencyId)))
            {
                var amount = missing.Sum(m => m.Amount);
                _reserveRateReasons.Add(new PlanCoverageReason(
                    PlanReasonCodes.ReserveRateMissing,
                    $"Нет курса {valuation.Rates.CodeOf(missing.Key.FromCurrencyId)}→{valuation.Rates.CodeOf(missing.Key.ToCurrencyId)}: резерв {amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {valuation.Rates.CodeOf(missing.Key.FromCurrencyId)} не оценён",
                    PlanReasonKind.Problem)
                {
                    RateCurrencyId = missing.Key.FromCurrencyId,
                    RateToCurrencyId = missing.Key.ToCurrencyId,
                    Amount = amount,
                });
            }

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
            // partial). #95: a fund counts as linked when it has a reserve to release — a real allocation now (#139: a fund has no
            // contribution schedule of its own any more); the amounts are simulated chronologically by ApplyReleases
            // (ReserveReleaseSimulator over the real allocations and the covered planned reserves).
            var fundsWithReserve = input.FundAllocations.Where(f => f.Amount > 0m).Select(f => f.FundId).ToHashSet();
            var activeFunds = input.FundList.ToDictionary(f => f.FundId);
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
                                                                && activeFunds.ContainsKey(fundId) && fundsWithReserve.Contains(fundId) => [fundId],
                    PlanScheduleSourceType.LoanScheduleItem => input.FundAllocations
                        .Where(f => f.LinkedLoanId == item.LoanId && f.Amount > 0m)
                        .Select(f => f.FundId)
                        .Concat(input.FundList.Where(f => f.LinkedLoanId == item.LoanId && fundsWithReserve.Contains(f.FundId)).Select(f => f.FundId))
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

                _releaseRequests.Add((MovementKey.Of(item), new ForecastReleasePayment(
                    _releaseRequests.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), date, item.WalletId!.Value, account.Value,
                    item.CurrencyId, item.Remaining.Amount, funds)));
                _movements.Add(Movement(item, date, PlanScopeMembership.InScope, PlanReserveReleaseStatus.Released));
            }

            ApplyReleases();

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
        private readonly List<(MovementKey Key, ForecastReleasePayment Request)> _releaseRequests = [];

        /// <summary>
        /// #95 (replaces the «current allocations only» limit of ADR-0022 §3): releases of the fund-linked payments simulated
        /// chronologically by date, fund and account over the real allocations — never more than the payment and what is reserved
        /// there and not released yet; the real allocations are not changed. Sets <see cref="PlanForecastMovement.Releases"/>. #139: the
        /// planned reserves (budget items of a saved plan) have no account, so they never top up a release.
        /// </summary>
        private void ApplyReleases()
        {
            // #160 (ADR-0032 §4; contract #159/#160): the single rule of a linked payment (PaymentReleasePlanner.Plan) over the
            // virtual positions — addressed and whole-wallet, any currency — payment by payment; rates of kind Current from the one
            // set of this plan (cross through the calculation currency; a future date has no rate, ADR-0004).
            var simulation = ReserveReleaseSimulator.SimulatePayments(
                ReleasableFunds(), _releaseRequests.Select(r => r.Request).ToList(), ReleaseRatesOf());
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
                            .Select(r => new PlanMovementRelease(r.FundId, r.SourceAccountId, Latest(r.SourceAmount, movement.CurrencyId))
                            {
                                AllocationId = r.AllocationId,
                                PositionCurrencyId = PositionCurrencyOf(r.AllocationId) ?? movement.CurrencyId,
                                PositionAmount = r.Amount,
                            })
                            .ToList(),
                        ReleaseMissingRates = outcome.MissingRates,
                    };
                    foreach (var missing in outcome.MissingRates)
                    {
                        // Contract acceptance (#174): an incomplete estimate with the reason and the amount, never a false zero —
                        // the reserve stays in the trajectory (nothing released), reserved/free are partial from this date.
                        var from = valuation.Rates.CodeOf(missing.FromCurrencyId);
                        _releaseRateReasons.Add((movement.ProjectionDate, new PlanCoverageReason(
                            PlanReasonCodes.ReserveReleaseRateMissing,
                            $"Нет курса {from}→{valuation.Rates.CodeOf(missing.ToCurrencyId)}: освобождение резерва по платежу {missing.Amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {from} не оценено",
                            PlanReasonKind.Problem)
                        {
                            RateCurrencyId = missing.FromCurrencyId,
                            RateToCurrencyId = missing.ToCurrencyId,
                            Amount = missing.Amount,
                        }));
                    }
                }
            }

            _attributedMovements = null;
        }

        /// <summary>#160: the reasons of the forecast releases without a rate up to <paramref name="to"/>, one per sentence.</summary>
        private List<PlanCoverageReason> ReleaseRateReasons(DateOnly to) =>
            Merge(_releaseRateReasons.Where(r => r.Date <= to).Select(r => r.Reason));

        /// <summary>The currency of a position (its own, or the currency of its account for the legacy input shape).</summary>
        private CurrencyId? PositionCurrency(PlanFundAllocationInput a) =>
            a.CurrencyId ?? (a.AccountId is { } id && _accounts.TryGetValue(id, out var account) ? account.CurrencyId : null);

        /// <summary>The wallet of a position (its own, or the wallet of its account).</summary>
        private WalletId? PositionWallet(PlanFundAllocationInput a) =>
            a.WalletId ?? (a.AccountId is { } id && _accounts.TryGetValue(id, out var account) ? account.WalletId : null);

        private readonly Dictionary<Guid, CurrencyId> _positionCurrencies = [];

        private CurrencyId? PositionCurrencyOf(Guid allocationId) =>
            _positionCurrencies.TryGetValue(allocationId, out var currency) ? currency : null;

        /// <summary>The positions of the active funds as the planner sees them (a missing id — a stable synthetic one).</summary>
        private List<ReleasableFund> ReleasableFunds()
        {
            _positionCurrencies.Clear();
            var funds = input.FundList.ToDictionary(f => f.FundId);
            var positions = new List<ReservePosition>();
            var index = 0;
            foreach (var a in input.FundAllocations)
            {
                index++;
                if (a.Amount <= 0m || !funds.ContainsKey(a.FundId) || PositionWallet(a) is not { } wallet || PositionCurrency(a) is not { } currency)
                {
                    continue;
                }

                var id = a.AllocationId != Guid.Empty ? a.AllocationId : new Guid(index, 0, 0, new byte[8]);
                _positionCurrencies[id] = currency;
                positions.Add(new ReservePosition(id, a.FundId, wallet, a.AccountId, currency, a.Amount));
            }

            return positions
                .GroupBy(p => p.FundId)
                .Select(g => new ReleasableFund(g.Key, funds[g.Key].CreatedAt, g.ToList()))
                .ToList();
        }

        /// <summary>
        /// #160: the rates of the forecast releases — every (payment currency, position currency) pair through the Latest rates of
        /// this plan into the calculation currency (kind Current); a side without a rate — no rate (never 1:1).
        /// </summary>
        private ReleaseRates ReleaseRatesOf()
        {
            var rates = new Dictionary<(CurrencyId, CurrencyId), ReleaseRate>();
            var codes = new Dictionary<CurrencyId, string>();
            var paymentCurrencies = _releaseRequests.Select(r => r.Request.CurrencyId).Distinct().ToList();
            var positionCurrencies = input.FundAllocations.Select(PositionCurrency).OfType<CurrencyId>().Distinct().ToList();
            foreach (var currency in paymentCurrencies.Concat(positionCurrencies).Distinct())
            {
                var code = valuation.Rates.CodeOf(currency);
                if (code != currency.Value.ToString())
                {
                    codes[currency] = code;
                }
            }

            foreach (var from in paymentCurrencies)
            {
                foreach (var to in positionCurrencies.Where(c => c != from))
                {
                    if (valuation.TryRate(from, PlanRateBasis.Latest, null, out var fromRate, out var fromDate)
                        && valuation.TryRate(to, PlanRateBasis.Latest, null, out var toRate, out var toDate)
                        && toRate != 0m)
                    {
                        rates[(from, to)] = ForecastReleaseRate.Current(fromRate / toRate, fromDate < toDate ? fromDate : toDate);
                    }
                }
            }

            return new ReleaseRates(rates, codes);
        }

        private void CollectGlobalForecastReasons()
        {
            if (_items.Any(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled && i.Remaining.Amount > 0m))
            {
                _globalForecastReasons.Add(new PlanCoverageReason(
                    PlanReasonCodes.LoanUnscheduled, "Часть кредита без графика — не в прогнозе", PlanReasonKind.Problem));
            }

            if (_items.Any(i => i.ScopeMembership == PlanScopeMembership.Unassigned && i.Remaining.Amount > 0m
                                && i.SourceType != PlanScheduleSourceType.LoanUnscheduled))
            {
                _globalForecastReasons.Add(new PlanCoverageReason(
                    PlanReasonCodes.UnassignedPlans, "Планы без кошелька и кредиты — вне прогноза", PlanReasonKind.Problem));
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
                    // #160: every position — addressed (on an account of the scope) and whole-wallet (a wallet of the scope) — in its
                    // own currency.
                    if (PositionWallet(allocation) is not { } wallet || PositionCurrency(allocation) is not { } currency)
                    {
                        continue;
                    }

                    if (ToBudgetCurrency(allocation.Amount, currency, fund.CurrencyId) is null)
                    {
                        valuation.ExcludeConversion(
                            PlanItemRef.FundAllocation(fund.FundId, wallet, allocation.AccountId), allocation.Amount, currency,
                            fund.CurrencyId, PlanMetric.ReservedBalance);
                    }

                    var inScopeReserve = allocation.AccountId is { } accountId
                        ? scopeAccounts.ContainsKey(accountId)
                        : _scope.WalletIds.Contains(wallet);
                    if (inScopeReserve)
                    {
                        // A position without a rate leaves the value of the fund in the scope unknown (null), never 0; its known
                        // part bounds a release.
                        if (valuation.TryRate(currency, PlanRateBasis.Latest, null, out var rate, out _))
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
            foreach (var a in input.FundAllocations.Where(a => a.FundId == fund.FundId && PositionCurrency(a) is not null))
            {
                if (ToBudgetCurrency(a.Amount, PositionCurrency(a)!.Value, fund.CurrencyId) is not { } converted)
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
                .Where(a => a.FundId == fund.FundId && PositionCurrency(a) is not null)
                .Sum(a => ToBudgetCurrency(a.Amount, PositionCurrency(a)!.Value, fund.CurrencyId) ?? 0m);

        // ---- Reserve plans in the forecast (ADR-0017 §14) ----

        /// <summary>Planned reserves valued in the calculation currency — the ones of the trajectory.</summary>
        private IEnumerable<PlanPlannedReserve> ValuedPlannedReserves() => _plannedReserves.Where(p => p.Reserved is not null);

        /// <summary>Projected reserved at the end of <paramref name="date"/> (date ≥ asOf − 1): reservedNow plus the covered planned reserves up to the date.</summary>
        private decimal ProjectedReserved(DateOnly date) => _trajectory.ReservedAt(date);

        /// <summary>
        /// #126/#127, #139: the planned reserves are the distributions of the budget items of the applied saved plans («Погашение
        /// долгов», «Накопление на цель») within [asOf, To] — a fund has no contribution schedule of its own any more (the legacy
        /// reserve plans and strategies are never read). Each distribution shares the same «left to set aside» of every fund, so a
        /// contribution is never reserved twice.
        /// </summary>
        private void BuildPlannedReserves()
        {
            _plannedReserves.Clear();
            _fundBudgets.Clear();
            _fundCoveredOn.Clear();
            _fundRateMissing.Clear();
            if (input.To < _asOf || input.FundBudgets.Count == 0)
            {
                return;
            }

            var funds = input.FundList.ToDictionary(f => f.FundId);
            var leftToSetAside = new Dictionary<FundId, decimal>();
            foreach (var budget in BudgetEvents())
            {
                DistributeBudget(budget.Input, budget.Date, budget.Distributable, funds, leftToSetAside);
            }
        }

        // ---- #126/#127: budget items of the saved plan (debt repayment queue, goal saving) ----

        private readonly List<PlanFundBudgetResult> _fundBudgets = [];
        private IReadOnlyList<PlanFundBudgetInput>? _budgets;

        /// <summary>
        /// The budget items with their actual: the contributions of the month (the reserve movements netted per fund, never below 0 —
        /// #139) attributed by the fund kind at the time of the line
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
            // #139: the movements of one fund in the month are netted — a reserve released on one account and reserved on another (a
            // move between accounts) or released back (a correction) is not a new contribution — and a fund never contributes less than
            // 0 (a withdrawal never enlarges the budget of the month, critic C1).
            foreach (var fund in lines.GroupBy(l => l.FundId))
            {
                decimal? fundActual = 0m;
                decimal? fundConverted = 0m;
                foreach (var line in fund)
                {
                    var converted = closed
                        ? ToCurrencyAt(line.Amount, line.CurrencyId, b.CurrencyId, line.Date)
                        : ToBudgetCurrency(line.Amount, line.CurrencyId, b.CurrencyId);
                    fundActual = fundActual is { } sum && converted is { } c ? sum + c : null;
                    fundConverted = fundConverted is { } total && ToCurrencyAt(line.Amount, line.CurrencyId, valuation.TargetCurrencyId, line.Date) is { } t
                        ? total + t
                        : null;
                }

                actual = actual is { } a && fundActual is { } f ? a + Math.Max(0m, f) : null;
                actualConverted = actualConverted is { } ac && fundConverted is { } fc ? ac + Math.Max(0m, fc) : null;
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
                        valuation.ExcludeConversion(
                            PlanItemRef.FundReservePlan(budget.EntryId, fund.FundId, null, null, date), available, budget.CurrencyId,
                            fund.CurrencyId, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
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
                    valuation.ExcludeConversion(
                        PlanItemRef.FundReservePlan(budget.EntryId, fund.FundId, null, null, date), available, budget.CurrencyId,
                        fund.CurrencyId, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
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

        /// <summary>
        /// Reasons that make the reserves (and free) partial up to <paramref name="to"/>. #142: a budget item of the plan without an
        /// account or a day of its own (<see cref="PlanPlannedReserveStatus.Estimated"/>) is the regular case — the whole amount
        /// of the month is in the reserve once, so it leaves nothing partial; the missing account and day are told only in the
        /// breakdown (reserves.plannedReserves[]: status Estimated, accountId null).
        /// </summary>
        private IEnumerable<PlanCoverageReason> PlannedReserveReasons(DateOnly to)
        {
            if (_fundBudgets.Any(b => b.Status == "RateMissing" && b.Month <= to))
            {
                yield return new PlanCoverageReason(
                    PlanReasonCodes.DebtBudgetRateMissing, "Погашение долгов: нет курса для части распределения", PlanReasonKind.RateMissing)
                {
                    ExclusionIds = ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.FundReservePlan && e.Item.OccurrenceDate <= to),
                };
            }
        }

        /// <summary>#142: the ids of the exclusions found so far that match — what a rate reason of a coverage refers to.</summary>
        private List<int> ExclusionIds(Func<PlanExclusion, bool> predicate) =>
            valuation.Exclusions.Where(predicate).Select(e => e.Id).ToList();

        private static PlanCoverageReason RateReason(string text, List<int> exclusionIds, PlanReasonScope scope = PlanReasonScope.Metric) =>
            new(PlanReasonCodes.RateMissing, text, PlanReasonKind.RateMissing) { ExclusionIds = exclusionIds, Scope = scope };

        /// <summary>The exclusions of schedule items (a planned occurrence, a loan item) with the metric.</summary>
        private List<int> ItemExclusionIds(IEnumerable<PlanScheduleItemResult> items, PlanMetric metric)
        {
            var list = items.ToList();
            var occurrences = list
                .Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence)
                .Select(i => (i.PlannedTransactionId, i.OccurrenceDate))
                .ToHashSet();
            var loanItems = list
                .Where(i => i.SourceType == PlanScheduleSourceType.LoanScheduleItem)
                .Select(i => (i.LoanId, i.Position))
                .ToHashSet();
            var unscheduled = list.Where(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled).Select(i => i.LoanId).ToHashSet();
            return ExclusionIds(e => e.Metrics.Contains(metric) && e.Item.SourceType switch
            {
                PlanExclusionSource.PlannedOccurrence => occurrences.Contains((e.Item.PlannedTransactionId, e.Item.OccurrenceDate)),
                PlanExclusionSource.LoanScheduleItem => loanItems.Contains((e.Item.LoanId, e.Item.Position)),
                PlanExclusionSource.LoanUnscheduled => unscheduled.Contains(e.Item.LoanId),
                _ => false,
            });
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

            /// <summary>
            /// #143 (ADR-0030): the applied saved plan has its own limit for this category in the month — the plan's amount is the one
            /// in the forecast, the estimate of the budget stays in the budgets block only (one limit once, never both).
            /// </summary>
            public bool SupersededByPlan { get; init; }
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
            // #143: the category limits of the applied plans (an amount is set) — their months take the plan's amount, not the budget's.
            var planLimits = input.AssignmentPlans
                .SelectMany(p => p.Months.SelectMany(m => m.Items
                    .Where(i => i.Kind == PlanAssignmentKind.BudgetCategory && i.Amount is not null)
                    .Select(i => (m.Month, i.SourceId))))
                .ToHashSet();

            foreach (var budget in input.BudgetList.OrderBy(b => b.Month))
            {
                var monthStart = new DateOnly(budget.Month.Year, budget.Month.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                selections.TryGetValue(monthStart, out var selection);
                var budgetSelected = selection?.EffectiveBudgetIds.Contains(budget.BudgetId) ?? true;
                foreach (var category in budget.Categories)
                {
                    var conflict = selection?.ConflictCategoryIds.Contains(category.ExpenseCategoryId) ?? false;
                    var superseded = planLimits.Contains((monthStart, category.ExpenseCategoryId.Value));
                    if (monthEnd < _asOf)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, 0m, null, null, null, false, false, false)
                        {
                            IsConflict = conflict,
                            IsSelected = budgetSelected,
                            SupersededByPlan = superseded,
                        });
                        continue;
                    }

                    var types = category.OperationTypeIds.ToHashSet();
                    var planned = 0m;
                    var plannedMissing = false;
                    // #95 (ADR-0020 §2): a budget left out of the month's choice, or a conflicting category, never enters the
                    // forecast — an amount it misses (no rate) leaves only the budgets block incomplete, not the forecast or the
                    // (mandatory) trajectory of the chosen budgets.
                    // #143: nor does the estimate of a category the applied plan limits itself.
                    PlanMetric[] missingMetrics = budgetSelected && !conflict && !superseded ? [PlanMetric.Budgets, PlanMetric.Forecast] : [PlanMetric.Budgets];
                    foreach (var (o, _) in expected.Where(x => x.Projection >= monthStart && x.Projection <= monthEnd
                                                               && types.Contains(x.Occurrence.OperationTypeId)))
                    {
                        if (ToBudgetCurrency(o.Remaining, o.CurrencyId, budget.CurrencyId) is { } converted)
                        {
                            planned += converted;
                            continue;
                        }

                        plannedMissing = true;
                        valuation.ExcludeConversion(
                            PlanItemRef.BudgetPlannedExpense(budget.BudgetId, category.ExpenseCategoryId, o.PlannedTransactionId, o.OccurrenceDate, o.WalletId),
                            o.Remaining, o.CurrencyId, budget.CurrencyId, missingMetrics);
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
                        valuation.ExcludeConversion(
                            PlanItemRef.LoanItem(item.LoanId!.Value, item.Position!.Value), item.Remaining.Amount, item.CurrencyId,
                            budget.CurrencyId, PlanMetric.Budgets);
                    }

                    var estimateFrom = monthStart > _asOf ? monthStart : _asOf;
                    if (plannedMissing)
                    {
                        _budgetEstimates.Add(new BudgetEstimateState(
                            budget, category, monthStart, monthEnd, null, null, estimateFrom, monthEnd, false, true, false)
                        {
                            IsConflict = conflict,
                            IsSelected = budgetSelected,
                            SupersededByPlan = superseded,
                        });
                        continue;
                    }

                    var estimate = Math.Max(0m, category.Limit - category.Actual - planned);
                    // R1b (ADR-0020 §2): only the chosen budgets, and a category limited by two of them is not summed.
                    var inForecast = _scope.UnassignedInScope && budgetSelected && !conflict && !superseded;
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
                        SupersededByPlan = superseded,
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
        /// the mandatory trajectory — B bounds the daily limit instead, no double deduction). A category limit (#143, ADR-0030) is
        /// calculated by the same rules: its amount is the plan's own (the override of the month, then the template; absent —
        /// <see cref="PlanAssignmentStatus.NoAmount"/>, nothing is assumed), its types are the coverage of the category by the
        /// branches of the type tree (#141), whatever the monthly budgets hold; a budget of the month that limits the same category
        /// leaves the forecast for the plan's amount (<c>SupersededByPlan</c>: one limit once), and the residual of a necessary
        /// category stays in the mandatory trajectory. An everyday assignment overlapping a category of a chosen budget of the month
        /// is not in the forecast (Conflict). A closed month has only its limit.
        /// </summary>
        private void BuildAssignments()
        {
            // #114 (ADR-0024 §3): a legacy overlap of a month — no exact plan-dependent assignment there; the metrics that would
            // include it are partial (facts, schedules, obligations and reserves are counted as usual, once).
            var lastPlanMonth = new DateOnly(input.To.Year, input.To.Month, 1);
            foreach (var conflict in input.PlanConflicts.Where(c => c.Month <= lastPlanMonth && c.Month.AddMonths(1).AddDays(-1) >= _asOf))
            {
                AddGlobalReason(new PlanCoverageReason(
                    PlanReasonCodes.PlanConflict,
                    conflict.Reason ?? PlanApplicabilityPolicy.ConflictReason(conflict.Plans.Select(p => p.Name), conflict.Month),
                    PlanReasonKind.Problem));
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
                    var categoryLimit = item.Kind == PlanAssignmentKind.BudgetCategory;
                    if (categoryLimit && item.Amount is null)
                    {
                        // #143: no amount of the plan for this month (a link made before #143 without a template) — nothing is
                        // assumed from a budget and nothing enters the forecast; an absent amount is never a 0.
                        _assignments.Add(new PlanAssignmentResult(
                            monthStart, item.Kind, item.SourceId, item.Name, null, null, null, null, false, PlanAssignmentStatus.NoAmount, null));
                        continue;
                    }

                    var limit = item.Amount ?? 0m;
                    if (item.CurrencyId is { } own && own != plan.CurrencyId)
                    {
                        // #143: an amount carried over in the currency of its budget (no rate at the migration) — by Latest, never 1:1.
                        if (ToBudgetCurrency(limit, own, plan.CurrencyId) is { } converted)
                        {
                            limit = converted;
                        }
                        else
                        {
                            if (!closed)
                            {
                                AddGlobalReason(AssignmentRateReason(plan, item, MissingRateCurrency(own, plan.CurrencyId)));
                            }

                            _assignments.Add(new PlanAssignmentResult(
                                monthStart, item.Kind, item.SourceId, item.Name, null, null, null, null, false, PlanAssignmentStatus.RateMissing,
                                "Нет курса валюты лимита"));
                            continue;
                        }
                    }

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
                        AddGlobalReason(AssignmentRateReason(plan, item, null));
                        _assignments.Add(new PlanAssignmentResult(
                            monthStart, item.Kind, item.SourceId, item.Name, limit, null, null, null, false, PlanAssignmentStatus.RateMissing,
                            "Нет курса для части сумм"));
                        continue;
                    }

                    var estimate = Math.Max(0m, limit - actual - planned);
                    // A category limit never conflicts with a budget: the budget of its category is superseded, the other categories
                    // share no type with it (#141: a type belongs to one category).
                    var overlap = categoryLimit ? null : states.FirstOrDefault(e => !e.IsConflict && e.Category.OperationTypeIds.Any(types.Contains));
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
                                    from.AddDays(i), default, default, amount * rate, item.IsNecessary, item.SourceId));
                            }
                        }
                        else
                        {
                            AddGlobalReason(AssignmentRateReason(plan, item, plan.CurrencyId));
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

            // #98: the types of a limit (an everyday assignment's own, a category's coverage) — what the matrix attributes to it (its
            // scheduled expenses are inside it).
            for (var i = 0; i < _assignments.Count; i++)
            {
                var a = _assignments[i];
                var item = plan.Months.First(m => m.Month == a.Month).Items.First(x => x.Kind == a.Kind && x.SourceId == a.SourceId);
                _assignments[i] = a with { OperationTypeIds = item.OperationTypeIds, IsNecessary = item.IsNecessary };
            }

            return new PlanAssignments(
                plan.PlanId, plan.Name, plan.CurrencyId, plan.From, plan.To, plan.Months.Select(m => m.Month).OrderBy(m => m).ToList(),
                _assignments);
        }

        /// <summary>The currency of a conversion through the calculation currency that has no Latest rate (the first of the two).</summary>
        private CurrencyId MissingRateCurrency(CurrencyId from, CurrencyId to) =>
            valuation.HasRate(from, PlanRateBasis.Latest, null) ? to : from;

        private static PlanCoverageReason AssignmentRateReason(PlanAssignmentPlanInput plan, PlanAssignmentInput item, CurrencyId? rateCurrencyId) =>
            new(PlanReasonCodes.AssignmentRateMissing, $"Назначение «{item.Name}» без курса — не в прогнозе", PlanReasonKind.Problem)
            {
                PlanId = plan.PlanId,
                EntryId = item.SourceId,
                RateCurrencyId = rateCurrencyId,
            };

        private void AddGlobalReason(PlanCoverageReason reason)
        {
            if (_globalForecastReasons.All(r => r.Text != reason.Text))
            {
                _globalForecastReasons.Add(reason);
            }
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

        private List<PlanCoverageReason> BudgetReasons(DateOnly from, DateOnly to)
        {
            var reasons = new List<PlanCoverageReason>();
            var states = _budgetEstimates.Where(e => e.Overlaps(from, to)).ToList();
            var excludedOperations = states.Select(e => e.Budget).DistinctBy(b => b.BudgetId).Sum(b => b.ExcludedOperationCount);
            if (excludedOperations > 0)
            {
                reasons.Add(new PlanCoverageReason(
                    PlanReasonCodes.BudgetRateMissing, $"Операции без курса к валюте бюджета: {excludedOperations}", PlanReasonKind.Problem));
            }

            if (states.Any(e => e.PlannedRateMissing))
            {
                reasons.Add(RateReason("Плановые расходы категории без курса", BudgetPlannedExclusionIds(states.Where(e => e.PlannedRateMissing).ToList())));
            }

            if (states.Any(e => e.EstimateRateMissing))
            {
                reasons.Add(RateReason("Оценка бюджета без курса", BudgetEstimateExclusionIds(states.Where(e => e.EstimateRateMissing).ToList())));
            }

            // R1b (ADR-0020 §2): overlapping chosen budgets are not summed; a loan payment without an expense type is not counted.
            var conflicts = states.Where(e => e.IsConflict && e.MonthEnd >= _asOf).Select(e => e.Category.ExpenseCategoryId).Distinct().Count();
            if (conflicts > 0)
            {
                reasons.Add(new PlanCoverageReason(
                    PlanReasonCodes.BudgetsOverlap, $"Бюджеты пересекаются по категориям: {conflicts}", PlanReasonKind.Problem));
            }

            reasons.AddRange(_unmappedLoanMonths
                .Where(m => m.MonthStart <= to && m.MonthStart.AddMonths(1).AddDays(-1) >= from)
                .Select(m => $"Кредит без типа расхода: «{m.LoanName}»")
                .Distinct()
                .Select(text => new PlanCoverageReason(PlanReasonCodes.LoanWithoutExpenseType, text, PlanReasonKind.Problem)));
            return reasons;
        }

        /// <summary>The planned expenses of budget categories left out for a rate (planned occurrences and loan payments).</summary>
        /// <summary>
        /// The planned expenses left out for a rate in the given budget months: a planned occurrence by its budget, category and
        /// month (an overdue one is carried into the current month); a loan payment carries no budget key and stays whenever one of the months misses a planned expense.
        /// </summary>
        private List<int> BudgetPlannedExclusionIds(IReadOnlyCollection<BudgetEstimateState> states) =>
            ExclusionIds(e => e.Metrics.Contains(PlanMetric.Budgets) && e.Item.SourceType switch
            {
                PlanExclusionSource.BudgetPlannedExpense => states.Any(s =>
                    s.Budget.BudgetId == e.Item.BudgetId && s.Category.ExpenseCategoryId == e.Item.ExpenseCategoryId
                    && e.Item.OccurrenceDate is { } date && date <= s.MonthEnd && (date >= s.MonthStart || s.MonthStart <= _asOf)),
                PlanExclusionSource.LoanScheduleItem => states.Count > 0,
                _ => false,
            });

        /// <summary>The estimates left out for a rate, of the given budget categories only.</summary>
        private List<int> BudgetEstimateExclusionIds(IReadOnlyCollection<BudgetEstimateState> states) =>
            ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.BudgetEstimate && states.Any(s =>
                s.Budget.BudgetId == e.Item.BudgetId && s.Category.ExpenseCategoryId == e.Item.ExpenseCategoryId));

        private IEnumerable<PlanCoverageReason> BudgetForecastReasons(DateOnly from, DateOnly to)
        {
            var start = Max(from, _asOf);
            // #95: only the budgets that may enter the forecast (chosen, not in conflict) can leave it incomplete.
            var missing = _budgetEstimates
                .Where(e => (e.PlannedRateMissing || e.EstimateRateMissing) && e.IsSelected && !e.IsConflict && !e.SupersededByPlan && e.Overlaps(start, to))
                .ToList();
            if (missing.Count > 0)
            {
                // Only the items of the budgets that leave this forecast incomplete: another period's or an unchosen budget's are not its cause.
                yield return RateReason(
                    "Оценка бюджетов без курса",
                    BudgetPlannedExclusionIds(missing.Where(e => e.PlannedRateMissing).ToList())
                        .Concat(BudgetEstimateExclusionIds(missing.Where(e => e.EstimateRateMissing).ToList())).Distinct().ToList());
            }

            if (_budgetEstimates.Any(e => e.IsConflict && e.IsSelected && e.Overlaps(start, to)))
            {
                yield return new PlanCoverageReason(PlanReasonCodes.BudgetsOverlap, "Бюджеты пересекаются — выберите набор", PlanReasonKind.Problem);
            }
        }

        // ---- R1b (ADR-0020 §2): explicit links — Pending duplicates and payments whose account is unknown ----

        /// <summary>
        /// Pending plan ↔ loan pairs taking part in [from, to]: both the plan and the loan have a forecast movement there. Only
        /// there the forecast may count one payment twice; elsewhere (and without a link) the flows are independent.
        /// </summary>
        private IEnumerable<PlanCoverageReason> PendingDuplicateReasons(DateOnly from, DateOnly to) =>
            PendingDuplicateTexts(from, to)
                .Distinct()
                .Select(text => new PlanCoverageReason(PlanReasonCodes.PossibleLoanDuplicate, text, PlanReasonKind.Problem));

        private IEnumerable<string> PendingDuplicateTexts(DateOnly from, DateOnly to) =>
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
            var actualIds = _actual.Where(a => a.OperationDate >= from && a.OperationDate <= to).Select(a => (OperationId?)a.OperationId).ToHashSet();

            var coverage = new List<PlanMetricCoverage>
            {
                Coverage(PlanMetric.Schedule, scheduleExcluded.Count > 0
                    ? [RateReason($"Позиции без курса: {scheduleExcluded.Count}", ItemExclusionIds(scheduleExcluded, PlanMetric.Schedule))]
                    : []),
                Coverage(PlanMetric.Actual, actualExcluded > 0
                    ? [RateReason(
                        $"Операции без курса: {actualExcluded}",
                        ExclusionIds(e => e.Basis == PlanRateBasis.Latest && e.Item.SourceType == PlanExclusionSource.Operation && actualIds.Contains(e.Item.OperationId)))]
                    : []),
                Coverage(PlanMetric.ActualHistorical, actualHistoricalExcluded > 0
                    ? [RateReason(
                        $"Операции без курса на дату: {actualHistoricalExcluded}",
                        ExclusionIds(e => e.Basis == PlanRateBasis.Historical && e.Item.SourceType == PlanExclusionSource.Operation && actualIds.Contains(e.Item.OperationId)))]
                    : []),
            };

            var forecastReasons = new List<PlanCoverageReason>();
            if (timeframe != PlanTimeframe.Past)
            {
                if (forecastExcluded.Count > 0)
                {
                    forecastReasons.Add(RateReason($"Движения без курса: {forecastExcluded.Count}", ItemExclusionIds(forecastExcluded, PlanMetric.Forecast)));
                }

                forecastReasons.AddRange(_globalForecastReasons);
                forecastReasons.AddRange(BudgetForecastReasons(from, to));
                forecastReasons.AddRange(PendingDuplicateReasons(from, to));
            }

            coverage.Add(Coverage(PlanMetric.Forecast, forecastReasons));

            // #142: the reasons of the cash at the end of the segment (the position and the trajectory up to it) are kept apart
            // from the reasons of its start value (a historical close without a rate): only the former reach the free at the end.
            var cashEndReasons = new List<PlanCoverageReason>();
            if (timeframe != PlanTimeframe.Past)
            {
                if (_positionPartial)
                {
                    cashEndReasons.Add(RateReason("Счета без курса не учтены", PositionExclusionIds()));
                }

                // Остатки сегмента переносятся по всей траектории от asOf до его конца: исключение (нет курса) или
                // оценка бюджета без курса между asOf и началом будущего сегмента сдвигает его начальный и конечный
                // остаток, хотя в прогноз самого сегмента не входит (ревью PR #63). #142: причины самого прогноза названы
                // здесь же — у остатка видно, чего в нём нет, а не только «прогноз неполный».
                var roots = Merge(forecastReasons, TrajectoryReasons(to));
                if (roots.Count > 0)
                {
                    cashEndReasons.AddRange(roots);
                    cashEndReasons.Add(new PlanCoverageReason(PlanReasonCodes.ForecastIncomplete, "Прогноз остатка неполный", PlanReasonKind.Derived)
                    {
                        ExclusionIds = roots.SelectMany(r => r.ExclusionIds).Distinct().Order().ToList(),
                    });
                }
            }

            coverage.Add(Coverage(PlanMetric.CashBalance, Merge(cashReasons, cashEndReasons)));

            var noHistory = new PlanCoverageReason(PlanReasonCodes.ReserveHistoryNotStored, "История резервов не хранится", PlanReasonKind.Limitation);
            switch (timeframe)
            {
                case PlanTimeframe.Past:
                    coverage.Add(new PlanMetricCoverage(PlanMetric.ReservedBalance, PlanCoverageStatus.Unavailable, [noHistory]));
                    coverage.Add(new PlanMetricCoverage(PlanMetric.FreeBalance, PlanCoverageStatus.Unavailable, [noHistory]));
                    break;
                default:
                    // #142: the reserve at the start of the current period is unknown (no reserve history) — that is told at the
                    // start values (balances.reservedStartReason), not as a reason of the reserve and the free at the end.
                    var reservedReasons = new List<PlanCoverageReason>();
                    if (_positionPartial)
                    {
                        reservedReasons.Add(RateReason("Резервы счетов без курса не учтены", PositionExclusionIds()));
                    }

                    // A fund allocation without a rate to the fund currency leaves reserves.funds[].reserved incomplete
                    // (ADR-0017 §7): the metric named by the exclusion is never shown as complete.
                    var allocations = ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.FundAllocation);
                    if (allocations.Count > 0)
                    {
                        reservedReasons.Add(RateReason("Аллокации фондов без курса не учтены", allocations));
                    }

                    var unvalued = _plannedReserves.Count(p => p.Reserved is null && p.Date <= to);
                    if (unvalued > 0)
                    {
                        reservedReasons.Add(RateReason($"Плановые резервы без курса: {unvalued}", PlannedReserveExclusionIds(to)));
                    }

                    reservedReasons.AddRange(PlannedReserveReasons(to));
                    // #160: reserve pairs without a rate (pair and amount) — of the coverage now and of the forecast releases.
                    reservedReasons.AddRange(_reserveRateReasons);
                    reservedReasons.AddRange(ReleaseRateReasons(to));

                    // R1b (ADR-0020 §2): a linked payment without a known account releases nothing — only the dependent
                    // metrics (reserved, free) are partial; cash is complete.
                    if (UnknownReleaseUpTo(to))
                    {
                        reservedReasons.Add(new PlanCoverageReason(PlanReasonCodes.ReserveReleaseAccountUnknown, UnknownReleaseText, PlanReasonKind.Problem));
                    }

                    // Допущение «резерв не высвобожден» (ADR-0017 §7) само по себе не делает free неполным: суммы
                    // полные, это консервативный сценарий. Оно отдаётся отдельным флагом
                    // reserves.reserveNotReleasedAssumption и строкой assumptions[]; Partial — только при исключениях
                    // и нераспределённых суммах (ревью #58, R6).
                    coverage.Add(Coverage(PlanMetric.ReservedBalance, reservedReasons));
                    coverage.Add(Coverage(PlanMetric.FreeBalance, Merge(reservedReasons, cashEndReasons)));
                    break;
            }

            coverage.Add(timeframe == PlanTimeframe.Future
                ? new PlanMetricCoverage(
                    PlanMetric.Reconciliation, PlanCoverageStatus.Unavailable,
                    [new PlanCoverageReason(PlanReasonCodes.FutureNotReconciled, "Сверка будущего периода не выполняется", PlanReasonKind.Limitation)])
                : Coverage(PlanMetric.Reconciliation, reconciliationExcluded
                    ? [RateReason(
                        "Суммы без курса не вошли в сверку",
                        ExclusionIds(e => e.Metrics.Contains(PlanMetric.Reconciliation) && e.ValuationDate is { } d && d >= from.AddDays(-1) && d <= to))]
                    : []));
            coverage.Add(Coverage(PlanMetric.Budgets, BudgetReasons(from, to)));

            return new PlanTotals(schedule, actual, forecast, balances, coverage);
        }

        private List<int> PositionExclusionIds() =>
            ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.Account && e.Basis == PlanRateBasis.Latest);

        private List<int> PlannedReserveExclusionIds(DateOnly to) =>
            ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.FundReservePlan && e.Item.OccurrenceDate <= to);

        /// <summary>The reasons of several lists, one per sentence (the exclusions of a repeated sentence are united).</summary>
        private static List<PlanCoverageReason> Merge(params IEnumerable<PlanCoverageReason>[] lists)
        {
            var merged = new List<PlanCoverageReason>();
            foreach (var reason in lists.SelectMany(l => l))
            {
                var index = merged.FindIndex(r => r.Text == reason.Text);
                if (index < 0)
                {
                    merged.Add(reason);
                }
                else if (reason.ExclusionIds.Count > 0)
                {
                    merged[index] = merged[index].WithExclusions(reason.ExclusionIds);
                }
            }

            return merged;
        }

        /// <summary>
        /// What the projected trajectory of balances [asOf, to] misses: a movement without a rate, a budget estimate without a
        /// rate or a global forecast gap (an unscheduled loan part, plans outside the forecast).
        /// </summary>
        private List<PlanCoverageReason> TrajectoryReasons(DateOnly to)
        {
            var reasons = new List<PlanCoverageReason>(_globalForecastReasons);
            var unvalued = _items.Where(i => !i.IsValued && i.ProjectionDate is { } p && p >= _asOf && p <= to).ToList();
            if (unvalued.Count > 0)
            {
                reasons.Add(RateReason($"Движения без курса: {unvalued.Count}", ItemExclusionIds(unvalued, PlanMetric.Forecast)));
            }

            reasons.AddRange(BudgetForecastReasons(_asOf, to));
            reasons.AddRange(PendingDuplicateReasons(_asOf, to));
            return reasons;
        }

        private bool TrajectoryIncomplete(DateOnly to) => TrajectoryReasons(to).Count > 0;

        /// <summary>
        /// Coverage of the trajectory itself over [asOf, to] (cash and free), without the period-start limits of the totals
        /// (no reserve history): partial only when an amount of the position or of the forecast is missing.
        /// </summary>
        private IReadOnlyList<PlanMetricCoverage> TrajectoryCoverage(DateOnly to)
        {
            var cash = new List<PlanCoverageReason>();
            if (_positionPartial)
            {
                cash.Add(RateReason("Счета без курса не учтены", PositionExclusionIds()));
            }

            if (TrajectoryIncomplete(to))
            {
                cash.Add(new PlanCoverageReason(PlanReasonCodes.ForecastIncomplete, "Прогноз остатка неполный", PlanReasonKind.Derived));
            }

            // R1b: the reason of a Pending duplicate is named, so a consumer (the daily limit, R2) can show why it is blocked.
            cash.AddRange(PendingDuplicateReasons(_asOf, to));

            var free = new List<PlanCoverageReason>(cash);
            if (UnknownReleaseUpTo(to))
            {
                free.Add(new PlanCoverageReason(PlanReasonCodes.ReserveReleaseAccountUnknown, UnknownReleaseText, PlanReasonKind.Problem));
            }

            var allocations = ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.FundAllocation);
            if (allocations.Count > 0)
            {
                free.Add(RateReason("Аллокации фондов без курса не учтены", allocations));
            }

            var unvalued = _plannedReserves.Count(p => p.Reserved is null && p.Date <= to);
            if (unvalued > 0)
            {
                free.Add(RateReason($"Плановые резервы без курса: {unvalued}", PlannedReserveExclusionIds(to)));
            }

            free.AddRange(PlannedReserveReasons(to));
            free.AddRange(_reserveRateReasons);
            free.AddRange(ReleaseRateReasons(to));

            return [Coverage(PlanMetric.CashBalance, cash), Coverage(PlanMetric.FreeBalance, free)];
        }

        private static PlanMetricCoverage Coverage(PlanMetric metric, IReadOnlyList<PlanCoverageReason> reasons) =>
            new(metric, reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reasons);

        private (PlanScheduleTotals Totals, List<PlanScheduleItemResult> Excluded) ScheduleTotals(DateOnly from, DateOnly to, PlanScopeMembership membership)
        {
            var items = _items
                .Where(i => i.SourceType != PlanScheduleSourceType.LoanUnscheduled)
                .Where(i => i.ScopeMembership == membership && i.EffectiveDate >= from && i.EffectiveDate <= to)
                .ToList();
            return (PlanScheduleTotals.Of(items), items.Where(i => !i.IsValued).ToList());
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

        private (PlanForecastTotals Totals, List<PlanScheduleItemResult> Excluded) ForecastTotals(DateOnly from, DateOnly to, PlanActualTotals actual)
        {
            var start = Max(from, _asOf);
            var movements = _movements.Where(m => m.ProjectionDate >= start && m.ProjectionDate <= to).ToList();
            var excluded = _items.Where(i => !i.IsValued && i.ProjectionDate is { } p && p >= start && p <= to).ToList();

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

        private (PlanBalances Balances, List<PlanCoverageReason> Reasons) Balances(DateOnly from, DateOnly to, PlanTimeframe timeframe)
        {
            var reasons = new List<PlanCoverageReason>();
            var noMin = new PlanDatedAmount(null, null);
            switch (timeframe)
            {
                case PlanTimeframe.Past:
                {
                    var start = HistoricalClose(from.AddDays(-1), reasons, PlanReasonScope.Start);
                    var end = HistoricalClose(to, reasons, PlanReasonScope.Metric);
                    var other = Reconcile(from, to).Result.Lines.Sum(l => l.Amount);
                    return (new PlanBalances(
                        PlanBalanceBasis.HistoricalClose, PlanBalanceBasis.HistoricalClose,
                        start, end, null, null, null, null, other, noMin, noMin, null, null), reasons);
                }

                case PlanTimeframe.Current:
                {
                    var start = HistoricalClose(from.AddDays(-1), reasons, PlanReasonScope.Start);
                    var end = ProjectedClose(to);
                    var other = Reconcile(from, _asOf).Result.Lines.Sum(l => l.Amount);
                    var reservedEnd = ProjectedReserved(to);
                    var (minCash, minFree, firstCash, firstFree) = Minimum(_asOf, to);
                    return (new PlanBalances(
                        PlanBalanceBasis.HistoricalClose, PlanBalanceBasis.ProjectedClose,
                        start, end, null, reservedEnd, null, end - reservedEnd, other,
                        minCash, minFree, firstCash, firstFree)
                    {
                        ReservedStartReason = new PlanCoverageReason(
                            PlanReasonCodes.ReserveHistoryNotStored, "История резервов не хранится", PlanReasonKind.Limitation)
                        {
                            Scope = PlanReasonScope.Start,
                        },
                    }, reasons);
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
        private decimal HistoricalClose(DateOnly date, List<PlanCoverageReason> reasons, PlanReasonScope scope)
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
                    var text = $"Остаток счёта без курса на {date:yyyy-MM-dd}";
                    var ids = ExclusionIds(e => e.Item.SourceType == PlanExclusionSource.Account && e.Item.AccountId == account.AccountId
                                                && e.Basis == PlanRateBasis.Historical && e.ValuationDate == date);
                    var index = reasons.FindIndex(r => r.Text == text);
                    if (index < 0)
                    {
                        reasons.Add(RateReason(text, ids, scope));
                    }
                    else
                    {
                        reasons[index] = reasons[index].WithExclusions(ids);
                    }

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

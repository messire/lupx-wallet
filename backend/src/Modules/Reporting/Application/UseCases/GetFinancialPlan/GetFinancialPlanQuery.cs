using LupexWallet.BalanceHistory.Application;
using LupexWallet.Budgeting.Application;
using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/financial-plan (ADR-0017): period [From, To] (both or none — then the current calendar month of asOf),
/// calculation currency (null — the display currency of the primary wallet), scope and its wallets. Read in one
/// consistent snapshot (<see cref="ISnapshotQuery{TResponse}"/>, ADR-0017 §9).
/// </summary>
public sealed record GetFinancialPlanQuery(
    DateOnly? From,
    DateOnly? To,
    Guid? CurrencyId,
    PlanScopeKind Scope,
    IReadOnlyList<Guid> WalletIds) : IRequest<FinancialPlanQueryResult>, ISnapshotQuery<FinancialPlanQueryResult>
{
    /// <summary>Longest period (12 calendar months with a leap year, ADR-0017 §2).</summary>
    public const int MaxPeriodDays = 366;

    /// <summary>The latest allowed end of the period: asOf + 731 days (the limit of GET /planned-occurrences).</summary>
    public const int MaxHorizonDays = 731;

    /// <summary>openapi: walletIds maxItems.</summary>
    public const int MaxWalletIds = 100;

    /// <summary>
    /// R4 (ADR-0020 §5): the saved plan to apply instead of the active one (the expansion of a plan or of a revision); null —
    /// the active plan, applied only when its scope is the scope of the request.
    /// </summary>
    public FinancialPlanDefinitionView? SavedPlan { get; init; }
}

/// <summary>A calculated plan with the resolved scope (FinancialPlan.scope).</summary>
public sealed record FinancialPlanView(FinancialPlanResult Plan, PlanScopeInput Scope, bool UsesCurrentInclusionFlags);

/// <summary>Outcome of <see cref="GetFinancialPlanQuery"/>: a plan, a validation error (400) or no primary wallet (404).</summary>
public sealed record FinancialPlanQueryResult(FinancialPlanView? View, string? ValidationError, bool PrimaryWalletMissing)
{
    public static FinancialPlanQueryResult Ok(FinancialPlanView view) => new(view, null, false);

    public static FinancialPlanQueryResult Invalid(string detail) => new(null, detail, false);

    public static readonly FinancialPlanQueryResult NoPrimaryWallet = new(null, null, true);
}

/// <summary>
/// Adapter of the owners' ports to the pure <see cref="FinancialPlanCalculator"/>: asOf is read once from
/// <see cref="IBusinessDateProvider"/> (business date, ADR-0020 §1), every port is read once, strictly one after another — the snapshot of the request
/// is one connection and one transaction, so nothing is read in parallel (ADR-0017 §9). The number of queries does not
/// depend on the number of plans, loans or operations (batched ports, one rate read per currency).
/// </summary>
public sealed class GetFinancialPlanQueryHandler(
    IBusinessDateProvider businessDateProvider,
    IWalletScopeSource walletScopeSource,
    IPlanScheduleSource planScheduleSource,
    ILoanScheduleSource loanScheduleSource,
    IOperationLedgerLookup operationLedgerLookup,
    IFundReservesSource fundReservesSource,
    IFundReservationsLookup fundReservationsLookup,
    IFundContributionFactsSource fundContributionFacts,
    IAccountClosingBalancesLookup closingBalancesLookup,
    IBudgetAnalyticsSource budgetAnalyticsSource,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IOperationTypeTreeLookup operationTypeTree,
    IFinancialPlansSource financialPlansSource) : IRequestHandler<GetFinancialPlanQuery, FinancialPlanQueryResult>
{
    public async Task<FinancialPlanQueryResult> Handle(GetFinancialPlanQuery request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDateProvider.GetAsync(cancellationToken)).Today;

        // ---- Parameters that do not need data ----
        if (request.From.HasValue != request.To.HasValue)
        {
            return FinancialPlanQueryResult.Invalid("Параметры from и to задаются вместе.");
        }

        var from = request.From ?? new DateOnly(asOf.Year, asOf.Month, 1);
        var to = request.To ?? from.AddMonths(1).AddDays(-1);
        if (from > to)
        {
            return FinancialPlanQueryResult.Invalid("Параметр from не может быть позже to.");
        }

        if (to.DayNumber - from.DayNumber + 1 > GetFinancialPlanQuery.MaxPeriodDays)
        {
            return FinancialPlanQueryResult.Invalid($"Период не может быть длиннее {GetFinancialPlanQuery.MaxPeriodDays} дней.");
        }

        if (to > asOf.AddDays(GetFinancialPlanQuery.MaxHorizonDays))
        {
            return FinancialPlanQueryResult.Invalid(
                $"Параметр to не может быть позже {asOf.AddDays(GetFinancialPlanQuery.MaxHorizonDays):yyyy-MM-dd} (сегодня + {GetFinancialPlanQuery.MaxHorizonDays} дней).");
        }

        if (request.Scope == PlanScopeKind.Wallets && request.WalletIds.Count == 0)
        {
            return FinancialPlanQueryResult.Invalid("При scope=Wallets параметр walletIds обязателен и не может быть пустым.");
        }

        if (request.Scope != PlanScopeKind.Wallets && request.WalletIds.Count > 0)
        {
            return FinancialPlanQueryResult.Invalid("Параметр walletIds задаётся только при scope=Wallets.");
        }

        if (request.WalletIds.Count > GetFinancialPlanQuery.MaxWalletIds)
        {
            return FinancialPlanQueryResult.Invalid($"Параметр walletIds — не больше {GetFinancialPlanQuery.MaxWalletIds} кошельков.");
        }

        // ---- Wallets: primary wallet, scope ----
        var wallets = await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken);
        var primary = wallets.Primary();
        if (primary is null)
        {
            return FinancialPlanQueryResult.NoPrimaryWallet;
        }

        var currencyId = primary.DisplayCurrencyId;
        if (request.CurrencyId is { } requested)
        {
            if (await currencyLookup.GetAsync(new CurrencyId(requested), cancellationToken) is null)
            {
                return FinancialPlanQueryResult.Invalid("Валюта расчёта currencyId неизвестна или неактивна.");
            }

            currencyId = new CurrencyId(requested);
        }

        var known = wallets.Select(w => w.WalletId).ToHashSet();
        var unknown = request.WalletIds.Where(id => !known.Contains(new WalletId(id))).ToList();
        if (unknown.Count > 0)
        {
            return FinancialPlanQueryResult.Invalid($"Неизвестный кошелёк: {string.Join(", ", unknown.Distinct())}.");
        }

        // The single scope rule of Reporting (ADR-0020 §3): legacy scopes as before, SpendableIncluded without archived wallets
        // and accounts.
        var chosen = request.WalletIds.Select(id => new WalletId(id)).ToHashSet();
        var scope = ReportingScopePolicy.Resolve(
            request.Scope,
            wallets.Select(w => new ScopeWallet(w.WalletId, w.IncludeInTotal, w.IsArchived, w.Accounts.Select(a => new ScopeAccount(a.AccountId, a.IsArchived)).ToList())),
            chosen);

        // ---- Owners' data, strictly sequential (one snapshot, one connection) ----
        // #114 (ADR-0024 §3): the saved plans whose assignments take part — the requested one (all its months), or month by month
        // the single open plan of the request scope covering the month. The months from min(From, asOf) on: a future period
        // starts from the trajectory of the months between asOf and From.
        var application = request.SavedPlan is { } saved
            ? ApplySavedPlan(saved, from, to)
            : ApplyOpenPlans(
                await financialPlansSource.ListOpenAsync(MonthStart(from < asOf ? from : asOf), to, cancellationToken),
                request.Scope, from, to, asOf);
        var (applicability, assignmentPlans, planConflicts) = application;

        var schedule = await planScheduleSource.ListScheduleAsync(from, to, asOf, cancellationToken);
        // Every still expected occurrence before the period — overdue of any age and, for a future period, the months
        // between asOf and From — is part of the trajectory (no overdue window, decision of 2026-12-06).
        var outstanding = await planScheduleSource.ListOutstandingBeforeAsync(from, asOf, cancellationToken);
        var loans = await loanScheduleSource.ListLoanSchedulesAsync(asOf, cancellationToken);
        var actualTo = to < asOf ? to : asOf;
        // R4: the actual of the everyday assignments of the month of asOf needs the facts from its 1st day (outside the period
        // they are not part of the period's actual — every period figure filters by From).
        var monthOfAsOf = new DateOnly(asOf.Year, asOf.Month, 1);
        var ledgerFrom = assignmentPlans.Count > 0 && to >= asOf && monthOfAsOf < from ? monthOfAsOf : from;
        var ledger = ledgerFrom <= asOf
            ? await operationLedgerLookup.ListLedgerAsync(ledgerFrom, actualTo, cancellationToken)
            : [];
        var funds = await fundReservesSource.ListActiveFundReservesAsync(cancellationToken);
        // #160 (ADR-0032 §3): the reserved amount per account after the coverage of each wallet — the single rule of the free-funds
        // overview, over the positions just read (no positions query of its own), so the plan and the dashboard never differ.
        var reservations = await fundReservationsLookup.GetReservedByAccountAsync(
            wallets.Select(w => new WalletAccountsTotalInfo(
                w.WalletId, w.DisplayCurrencyId, w.IncludeInTotal, w.IsPrimary, w.IsArchived,
                w.Accounts.Select(a => new AccountTotalInfo(a.AccountId, a.CurrencyId, a.CurrentBalance, a.IsArchived)).ToList())).ToList(),
            funds,
            cancellationToken);
        // #126/#127: the debt repayment / goal saving items of the applied plans and the dated reserve movements of their months (only
        // with such an item: one more query). #139: a fund has no contribution schedule of its own — these items are the only planned
        // reserves.
        var fundBudgets = assignmentPlans.SelectMany(p => p.FundBudgets).ToList();
        var goalIds = fundBudgets.Where(b => b.Kind == PlanFundBudgetKind.GoalSaving && b.GoalFundId is not null).Select(b => b.GoalFundId!.Value).Distinct().ToList();
        if (goalIds.Count > 0)
        {
            // Codex review of #133: the journal start of every referenced goal, also a closed one (not in the active fund list).
            var journalStarts = await fundReservesSource.ListReserveJournalStartsAsync(goalIds, cancellationToken);
            fundBudgets = fundBudgets
                .Select(b => b.GoalFundId is { } goal && journalStarts.TryGetValue(goal, out var start) ? b with { GoalJournalFrom = start } : b)
                .ToList();
        }
        var fundContributions = new List<PlanFundContributionInput>();
        if (fundBudgets.Count > 0)
        {
            var scopeWalletOf = wallets.SelectMany(w => w.Accounts.Select(a => (a.AccountId, w.WalletId))).ToDictionary(x => x.AccountId, x => x.WalletId);
            var firstMonth = fundBudgets.Min(b => b.Month);
            var lastMonthEnd = fundBudgets.Max(b => b.Month).AddMonths(1).AddDays(-1);
            foreach (var line in await fundContributionFacts.ListReserveMovementsAsync(firstMonth, lastMonthEnd < asOf ? lastMonthEnd : asOf, cancellationToken))
            {
                // #160: a whole-wallet line counts when its wallet is in the scope; an addressed one by its account, as before.
                if (line.AccountId is { } lineAccount
                        ? scopeWalletOf.TryGetValue(lineAccount, out var walletId) && scope.ContainsAccount(walletId, lineAccount)
                        : scope.WalletIds.Contains(line.WalletId))
                {
                    fundContributions.Add(new PlanFundContributionInput(line.FundId, line.CurrencyId, line.Date, line.Amount, line.IsDebt));
                }
            }
        }
        // Budgets (ADR-0017 §13): the months from min(from, asOf) — a future period starts from the trajectory of the
        // months between asOf and From — to the month of To. The still expected planned expenses of a category are those
        // of the whole month, so the occurrences after To up to the end of its month are read as well.
        var budgetExecutions = await budgetAnalyticsSource.ListMonthExecutionsAsync(from < asOf ? from : asOf, to, cancellationToken);
        // #143 (ADR-0030): the composition of a category limit of an applied plan is read whether the months have budgets or not.
        var categoryLimits = assignmentPlans.Any(p => p.Months.Any(m => m.Items.Any(i => i.Kind == PlanAssignmentKind.BudgetCategory)));
        var memberships = budgetExecutions.Count == 0 && !categoryLimits
            ? []
            : await budgetAnalyticsSource.ListCategoryMembershipAsync(cancellationToken);
        if (categoryLimits)
        {
            assignmentPlans = assignmentPlans.Select(p => WithCategoryCoverage(p, memberships)).ToList();
        }

        // R1b (ADR-0020 §2): the budget choice of the months is the owner's (Budgeting) — read only when there are budgets.
        var selections = budgetExecutions.Count == 0
            ? []
            : await budgetAnalyticsSource.ListMonthSelectionsAsync(from < asOf ? from : asOf, to, cancellationToken);
        var toMonthEnd = new DateOnly(to.Year, to.Month, 1).AddMonths(1).AddDays(-1);
        // The expected expenses of the whole month of To are needed by the budgets and, R4, by the everyday assignments of the
        // active plan (their residual is limit − actual − planned of the month), budgets or not (review of PR #90).
        var monthTailNeeded = budgetExecutions.Count > 0
                              || assignmentPlans.Any(p => p.Months.Any(m => m.Items.Count > 0));
        var budgetTail = monthTailNeeded && to < toMonthEnd && toMonthEnd >= asOf
            ? await planScheduleSource.ListScheduleAsync(to.AddDays(1), toMonthEnd, asOf, cancellationToken)
            : [];

        var accounts = wallets
            .SelectMany(w => w.Accounts.Select(a => new PlanAccountInput(
                a.AccountId, w.WalletId, a.CurrencyId, a.CurrentBalance, a.InitialBalance, a.AccountingStartDate,
                a.IsArchived || w.IsArchived)))
            .ToList();
        var scopeAccounts = accounts.Where(a => scope.ContainsAccount(a.WalletId, a.AccountId)).ToList();
        var closingDates = FinancialPlanCalculator.RequiredClosingDates(from, to, asOf);
        var closings = scopeAccounts.Count == 0 || closingDates.Count == 0
            ? []
            : await closingBalancesLookup.GetClosingBalancesAsync(
                scopeAccounts.Select(a => a.AccountId).ToList(), closingDates, cancellationToken);

        // ---- Inputs of the calculator ----
        var ledgerById = ledger.Where(o => !o.IsDeleted).GroupBy(o => o.OperationId).ToDictionary(g => g.Key, g => g.First());
        // Fund spendings among the income/expense facts of the period (actual[].fundId); one query, after the other reads.
        var spendingLinks = await fundReservesSource.ListSpendingLinksAsync(
            ledgerById.Values.Where(o => o.Kind == OperationKind.Expense).Select(o => o.OperationId).ToList(), cancellationToken);
        var fundLinks = spendingLinks
            .GroupBy(l => l.OperationId)
            .ToDictionary(g => g.Key, g => g.First().FundId);
        // Critic C2: a debt return by the fund type when the spending was recorded (per operation, never by the current fund type).
        var debtReturnOperationIds = spendingLinks.Where(l => l.IsDebt).Select(l => l.OperationId).ToHashSet();
        var occurrences = schedule.Concat(outstanding).Select(o => ToOccurrence(o, ledgerById)).ToList();
        // Связи «факт → план» — из порта Planning по операциям журнала (один запрос), а не только по наступлениям
        // расписания и просрочки: операция периода может исполнять наступление вне периода (ревью #58, R2).
        var planLinks = (await planScheduleSource.ListExecutionLinksAsync(
                ledgerById.Values.Where(o => o.Kind is OperationKind.Income or OperationKind.Expense).ToList(), cancellationToken))
            .GroupBy(l => l.OperationId)
            .ToDictionary(g => g.Key, g => (g.Key, g.First().PlannedTransactionId, g.First().OccurrenceDate));
        var loanLinks = loans
            .SelectMany(l => l.Payments.Where(p => p.IsCounted).Select(p => (p.OperationId, LoanId: new LoanId(l.LoanId))))
            .GroupBy(l => l.OperationId)
            .ToDictionary(g => g.Key, g => g.First().LoanId);

        var input = new FinancialPlanInput(
            asOf,
            from,
            to,
            scope,
            accounts,
            closings.ToDictionary(c => new PlanAccountDate(c.AccountId, c.Date), c => c.Balance),
            occurrences,
            loans.Select(ToLoan).ToList(),
            ledgerById.Values.Select(o => ToLedger(o, planLinks, loanLinks, fundLinks)).ToList(),
            funds.SelectMany(f => f.Positions.Select(p => new PlanFundAllocationInput(
                f.FundId, p.AccountId, p.Amount, f.LinkedLoanId is { } loanId ? new LoanId(loanId) : null)
            {
                AllocationId = p.AllocationId,
                WalletId = p.WalletId,
                CurrencyId = p.CurrencyId,
            })).ToList(),
            budgetExecutions.Select(b => ToBudget(b, memberships)).ToList(),
            budgetTail.Select(o => ToOccurrence(o, ledgerById)).ToList(),
            funds.Select(f => new PlanFundInput(
                f.FundId, f.Name, f.CurrencyId, f.TargetAmount, f.RemainingToTarget,
                f.LinkedLoanId is { } linked ? new LoanId(linked) : null, f.CreatedAt)
            {
                InDebtQueue = f.InDebtQueue,
                Kind = f.Kind,
                Priority = f.Priority,
                TargetDate = f.TargetDate,
                ReserveJournalFrom = f.ReserveJournalFrom,
            }).ToList(),
            selections.Select(r => new PlanBudgetSelectionInput(
                r.Month,
                r.IsExplicit,
                r.EffectiveBudgetIds.ToList(),
                r.ConflictCategoryIds.ToList(),
                r.MissingBudgetIds.ToList())).ToList())
        {
            AssignmentPlans = assignmentPlans,
            PlanConflicts = planConflicts,
            FundBudgets = fundBudgets,
            FundContributions = fundContributions,
            DebtReturnOperationIds = debtReturnOperationIds,
            AccountReservations = reservations
                .GroupBy(r => r.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved)),
            ReserveMissingRates = reservations
                .SelectMany(r => r.MissingRates.Select(m => new PlanReserveMissingRate(r.WalletId, m.FromCurrencyId, m.ToCurrencyId, m.Amount)))
                .ToList(),
        };

        // ---- Rates: one Latest read per currency, one batched history read per currency ----
        var latestCurrencies = scopeAccounts.Select(a => a.CurrencyId)
            .Concat(occurrences.Select(o => o.CurrencyId))
            .Concat(input.Loans.Select(l => l.CurrencyId))
            .Concat(input.Ledger.Select(o => o.CurrencyId))
            .Concat(input.BudgetList.Select(b => b.CurrencyId))
            .Concat(input.BudgetTailOccurrenceList.Select(o => o.CurrencyId))
            .Concat(input.FundList.Select(f => f.CurrencyId))
            .Concat(accounts.Where(a => input.FundAllocations.Any(f => f.AccountId == a.AccountId)).Select(a => a.CurrencyId))
            // #160: the position currencies (a position in another currency than its account, a whole-wallet position) and the
            // currencies of the reserve pairs without a coverage rate (their amounts are named in the reasons).
            .Concat(input.FundAllocations.Where(f => f.CurrencyId is not null).Select(f => f.CurrencyId!.Value))
            .Concat(input.ReserveMissingRates.SelectMany(m => new[] { m.FromCurrencyId, m.ToCurrencyId }))
            .Concat(assignmentPlans.Select(p => p.CurrencyId))
            .Concat(assignmentPlans.SelectMany(p => p.Months).SelectMany(m => m.Items).Where(i => i.CurrencyId is not null).Select(i => i.CurrencyId!.Value))
            .Concat(fundBudgets.Select(b => b.CurrencyId))
            .Concat(fundContributions.Select(c => c.CurrencyId))
            .Distinct()
            .ToList();
        var historicalDates = new List<(CurrencyId, DateOnly)>();
        if (from <= asOf)
        {
            var historicalCurrencies = scopeAccounts.Select(a => a.CurrencyId)
                .Concat(input.Ledger.SelectMany(o => o.Postings.Select(p => p.CurrencyId).Append(o.CurrencyId)))
                .Distinct();
            foreach (var currency in historicalCurrencies)
            {
                historicalDates.Add((currency, from.AddDays(-1)));
                historicalDates.Add((currency, actualTo));
            }
        }

        // Critic M3: a closed month of a budget item is valued historically — the planned amount at the month end, each contribution
        // (into the item currency and the plan currency) at its own date.
        foreach (var budget in fundBudgets.Where(b => b.Month.AddMonths(1).AddDays(-1) < asOf))
        {
            var monthEnd = budget.Month.AddMonths(1).AddDays(-1);
            historicalDates.Add((budget.CurrencyId, monthEnd));
            foreach (var line in fundContributions.Where(c => c.Date >= budget.Month && c.Date <= monthEnd))
            {
                historicalDates.Add((line.CurrencyId, line.Date));
                historicalDates.Add((budget.CurrencyId, line.Date));
            }
        }

        var rates = await PlanRateTable.LoadAsync(
            exchangeRateLookup, currencyLookup, currencyId, asOf, latestCurrencies, historicalDates, cancellationToken);

        var plan = FinancialPlanCalculator.Calculate(input, rates);
        // ADR-0018 §2: the same actual facts grouped by the branches of the current type tree. One more read, always —
        // the number of queries does not depend on the data (FinancialPlanApiTests.SqlCommandCount_*).
        plan = plan with
        {
            TypeBranches = FinancialPlanTypeBranches.Build(plan.Actual, await operationTypeTree.ListAsync(cancellationToken)),
            PlanApplicability = applicability,
        };

        return FinancialPlanQueryResult.Ok(new FinancialPlanView(plan, scope, FinancialPlanCalculator.UsesCurrentInclusionFlags(input)));
    }

    /// <summary>
    /// #114 (ADR-0024 §3): the open plans applied month by month — for every month from min(From, asOf) (a future period starts
    /// from the trajectory of the months between asOf and From) to the month of To, only the single open plan of the request scope
    /// covering it; each applied plan keeps only its applied months; overlapping months are conflicts. The applicability is
    /// reported for the months of the request.
    /// </summary>
    public static PlanApplication ApplyOpenPlans(
        IReadOnlyList<FinancialPlanDefinitionView> open, PlanScopeKind scope, DateOnly from, DateOnly to, DateOnly asOf)
    {
        var resolved = PlanApplicabilityPolicy.Resolve(open, scope, MonthStart(from < asOf ? from : asOf), MonthStart(to));
        var plans = resolved
            .Where(m => m.Status == PlanApplicabilityStatus.Applied)
            .GroupBy(m => m.Plans[0].PlanId)
            .Select(g =>
            {
                var months = g.Select(m => m.Month).ToHashSet();
                var plan = ToAssignmentPlan(open.First(p => p.Id == g.Key));
                return plan with
                {
                    Months = plan.Months.Where(m => months.Contains(m.Month)).ToList(),
                    FundBudgets = plan.FundBudgets.Where(b => months.Contains(b.Month)).ToList(),
                };
            })
            .ToList();
        return new PlanApplication(
            resolved.Where(m => m.Month >= MonthStart(from)).ToList(),
            plans,
            resolved.Where(m => m.Status == PlanApplicabilityStatus.Conflict).ToList());
    }

    /// <summary>The matrix and the rolling forecast of one plan: it applies to all its months whatever its status or overlaps.</summary>
    public static PlanApplication ApplySavedPlan(FinancialPlanDefinitionView saved, DateOnly from, DateOnly to)
    {
        var months = new List<PlanMonthApplicability>();
        for (var m = MonthStart(from); m <= MonthStart(to); m = m.AddMonths(1))
        {
            months.Add(saved.From <= m && m <= saved.To
                ? new PlanMonthApplicability(m, PlanApplicabilityStatus.Applied, [new PlanApplicabilityPlan(saved.Id, saved.Name)], null)
                : new PlanMonthApplicability(m, PlanApplicabilityStatus.NoPlan, [], null));
        }

        return new PlanApplication(months, [ToAssignmentPlan(saved)], []);
    }

    private static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);


    /// <summary>
    /// #143 (ADR-0030): the category limits of a plan with what the category covers — its types by the branches of the type tree
    /// (#141; independent of any monthly budget), its current name and whether it is necessary. A category that no longer exists
    /// limits nothing: its amount is dropped from the projection (the plan shows the link as unavailable).
    /// </summary>
    public static PlanAssignmentPlanInput WithCategoryCoverage(PlanAssignmentPlanInput plan, IReadOnlyList<ExpenseCategoryMembership> memberships)
    {
        var categories = memberships.ToDictionary(m => m.ExpenseCategoryId.Value);
        return plan with
        {
            Months = plan.Months.Select(m => m with
            {
                Items = m.Items.Select(i => i.Kind != PlanAssignmentKind.BudgetCategory
                    ? i
                    : categories.TryGetValue(i.SourceId, out var category)
                        ? i with
                        {
                            Name = i.Name.Length > 0 ? i.Name : category.Name,
                            OperationTypeIds = category.OperationTypeIds,
                            IsNecessary = category.IsNecessary,
                        }
                        : i with { Amount = null, CurrencyId = null }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>The assignments of a plan (everyday limits and category limits); the other entries are references only.</summary>
    public static PlanAssignmentPlanInput ToAssignmentPlan(FinancialPlanDefinitionView plan) =>
        new PlanAssignmentPlanInput(plan.Id, plan.Name, plan.CurrencyId, plan.From, plan.To, plan.Months.Select(m => new PlanAssignmentMonthInput(
            m.Month,
            m.Entries
                .Where(e => e.Kind is FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.BudgetCategory)
                .Select(e => new PlanAssignmentInput(
                    e.Kind == FinancialPlanEntryKind.Everyday ? PlanAssignmentKind.Everyday : PlanAssignmentKind.BudgetCategory,
                    e.SourceId,
                    e.Name ?? string.Empty,
                    e.Amount,
                    e.OperationTypeIds.Select(t => new OperationTypeId(t)).ToList())
                {
                    CurrencyId = e.Kind == FinancialPlanEntryKind.BudgetCategory && e.CurrencyId is { } currency ? new CurrencyId(currency) : null,
                })
                .ToList())).ToList())
        {
            FundBudgets = FundBudgetsOf(plan),
        };

    /// <summary>#126/#127: the debt repayment and goal saving items of every month of the plan (amount in the item currency).</summary>
    public static IReadOnlyList<PlanFundBudgetInput> FundBudgetsOf(FinancialPlanDefinitionView plan) =>
        plan.Months
            .SelectMany(m => m.Entries
                .Where(e => e.Kind is FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving && e.Amount is not null)
                .Select(e => new PlanFundBudgetInput(
                    plan.Id, m.Month,
                    e.Kind == FinancialPlanEntryKind.DebtRepayment ? PlanFundBudgetKind.DebtRepayment : PlanFundBudgetKind.GoalSaving,
                    e.SourceId,
                    e.Kind == FinancialPlanEntryKind.GoalSaving ? new FundId(e.SourceId) : null,
                    e.Amount!.Value,
                    e.CurrencyId is { } currency ? new CurrencyId(currency) : plan.CurrencyId)))
            .ToList();

    private static PlanOccurrenceInput ToOccurrence(PlanScheduleItem o, IReadOnlyDictionary<OperationId, OperationFact> ledger) =>
        new(
            o.PlannedTransactionId,
            o.OccurrenceDate,
            o.EffectiveDate,
            o.OperationTypeId,
            o.Direction == PlanScheduleDirection.Income ? PlanDirection.Income : PlanDirection.Expense,
            o.CurrencyId,
            o.WalletId,
            o.PlanStatus == PlanScheduleStatus.Finished,
            o.OccurrenceStatus switch
            {
                PlanScheduleOccurrenceStatus.PartiallyExecuted => PlanItemStatus.PartiallyExecuted,
                PlanScheduleOccurrenceStatus.Executed => PlanItemStatus.Executed,
                PlanScheduleOccurrenceStatus.Skipped => PlanItemStatus.Skipped,
                _ => PlanItemStatus.Expected,
            },
            o.PlannedAmount,
            o.ExecutedAmount,
            o.ExpectedAmount,
            o.CancelledAmount,
            o.OverpaidAmount,
            // The date of an execution is known when the operation is in the ledger of the period; otherwise null.
            o.Executions.Select(e => new PlanExecutionInput(
                e.OperationId, ledger.TryGetValue(e.OperationId, out var fact) ? fact.OperationDate : null, e.Amount, e.IsCounted)).ToList(),
            o.IsMoved,
            o.IsAmountChanged)
        {
            LinkedLoanId = o.LoanId,
            LoanLinkState = o.LoanLinkState is { } state ? (PlanLoanLinkState)(int)state : null,
            FundId = o.FundId,
        };

    private static PlanBudgetInput ToBudget(BudgetMonthExecution budget, IReadOnlyList<ExpenseCategoryMembership> memberships)
    {
        var categories = memberships.ToDictionary(m => m.ExpenseCategoryId.Value);
        return new PlanBudgetInput(
            budget.BudgetId,
            budget.Month,
            budget.CurrencyId,
            budget.Execution.Categories.Select(c => new PlanBudgetCategoryInput(
                new ExpenseCategoryId(c.ExpenseCategoryId), c.Name, c.Limit, c.Actual,
                categories.TryGetValue(c.ExpenseCategoryId, out var m) ? m.OperationTypeIds : [])
            {
                IsNecessary = m?.IsNecessary ?? false,
            }).ToList(),
            budget.Execution.UnbudgetedActual,
            budget.Execution.ExcludedOperations.Count);
    }

    private static LoanScheduleInput ToLoan(LoanScheduleView loan) =>
        new(
            new LoanId(loan.LoanId),
            loan.Name,
            loan.CurrencyId,
            // ADR-0026 §10: an executed item (settled at creation without payments) is neither a fact nor expected — it takes
            // no part in the plan, its forecast, the matrix, budgets, fund releases or loan link attribution.
            loan.Items.Where(i => !i.IsExecuted).Select(i => new LoanScheduleItemInput(
                i.Position,
                i.DueDate,
                i.Amount,
                i.PayableAmount,
                i.OverLimitAmount,
                i.PaidAmount,
                i.RemainingAmount,
                i.CancelledAmount,
                Enum.Parse<PlanItemStatus>(i.Status),
                Enum.Parse<PlanItemStatus>(i.OriginalStatus))).ToList(),
            loan.UnscheduledAmount,
            loan.UnscheduledPaid,
            loan.UnscheduledRemaining,
            loan.UnscheduledCancelled,
            loan.OverpaidAmount)
        {
            DefaultWalletId = loan.DefaultWalletId,
            ExpenseOperationTypeId = loan.ExpenseOperationTypeId,
        };

    private static PlanLedgerOperationInput ToLedger(
        OperationFact fact,
        IReadOnlyDictionary<OperationId, (OperationId OperationId, PlannedTransactionId PlannedTransactionId, DateOnly OccurrenceDate)> planLinks,
        IReadOnlyDictionary<OperationId, LoanId> loanLinks,
        IReadOnlyDictionary<OperationId, FundId> fundLinks)
    {
        var linked = planLinks.TryGetValue(fact.OperationId, out var link);
        return new PlanLedgerOperationInput(
            fact.OperationId,
            fact.Kind switch
            {
                OperationKind.Income => PlanLedgerKind.Income,
                OperationKind.Expense => PlanLedgerKind.Expense,
                OperationKind.Transfer => PlanLedgerKind.Transfer,
                OperationKind.DeltaAdjustment => PlanLedgerKind.DeltaAdjustment,
                _ => PlanLedgerKind.StatedBalanceCorrection,
            },
            fact.OperationDate,
            fact.CurrencyId,
            fact.Amount,
            fact.OperationTypeId,
            fact.Postings.Select(p => new PlanPostingInput(p.AccountId, p.WalletId, p.CurrencyId, p.Amount)).ToList(),
            linked ? link.PlannedTransactionId : null,
            linked ? link.OccurrenceDate : null,
            loanLinks.TryGetValue(fact.OperationId, out var loanId) ? loanId : null,
            fundLinks.TryGetValue(fact.OperationId, out var fundId) ? fundId : null);
    }
}

/// <summary>
/// The saved plans of one projection (#114): the applicability of the request months, the applied plans (each with its applied
/// months only) and the months of a legacy overlap.
/// </summary>
public sealed record PlanApplication(
    IReadOnlyList<PlanMonthApplicability> Applicability,
    IReadOnlyList<PlanAssignmentPlanInput> AssignmentPlans,
    IReadOnlyList<PlanMonthApplicability> Conflicts);

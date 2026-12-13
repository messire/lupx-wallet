using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// CashFlowForecast read model (ADR-0010 §7, #10), computed on request and not stored. Calculation
/// currency = primary-wallet currency; latest known rates with their dates and source.
/// </summary>
public sealed record CashFlowForecastDto(
    Guid CurrencyId,
    DateOnly From,
    DateOnly To,
    int HorizonMonths,
    decimal StartBalance,
    decimal EndBalance,
    decimal MinBalance,
    DateOnly MinBalanceDate,
    DateOnly? FirstNegativeDate,
    IReadOnlyList<NegativePeriodDto> NegativePeriods,
    IReadOnlyList<ForecastDayDto> Days,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateDto> Rates,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<ExcludedWalletDto> ExcludedWallets,
    IReadOnlyList<MissingRateDto> MissingRates)
{
    /// <summary>
    /// Release blocker #95 (ADR-0020 §2): Partial when a Pending plan ↔ loan pair both take part in the forecast (a possible
    /// duplicate, both flows stay); otherwise Complete. Amounts without a rate stay in <see cref="MissingRates"/> as before.
    /// </summary>
    public ReportCoverageDto Coverage { get; init; } = ReportCoverageDto.Complete;
}

/// <summary>GET /reporting/cash-flow-forecast?months=1|3|6|12 (default 3). Null — no primary wallet yet.</summary>
public sealed record GetCashFlowForecastQuery(int Months = GetCashFlowForecastQuery.DefaultMonths)
    : IRequest<CashFlowForecastDto?>, IQuery<CashFlowForecastDto?>
{
    public const int DefaultMonths = 3;
    public static readonly IReadOnlyList<int> AllowedMonths = [1, 3, 6, 12];
}

public sealed class GetCashFlowForecastQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IPlannedOccurrencesSource plannedOccurrencesSource,
    IDebtObligationsLookup debtObligationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetCashFlowForecastQuery, CashFlowForecastDto?>
{
    public async Task<CashFlowForecastDto?> Handle(GetCashFlowForecastQuery request, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var primary = wallets.FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var to = today.AddMonths(request.Months);
        var converter = new LatestRateConverter(exchangeRateLookup, currencyLookup, primary.DisplayCurrencyId);

        // Shared policies (ADR-0020 §2): legacy scope IncludedInTotal (archived accounts included, К8), position = actual
        // balances of the scope accounts — reserves do not leave the account, so the forecast starts from cash.
        var scope = ReportingScopePolicy.Resolve(PlanScopeKind.IncludedInTotal, wallets.Select(GetFreeFundsQueryHandler.ToScopeWallet));
        var scopeAccounts = wallets
            .SelectMany(w => w.Accounts.Select(a => new PositionAccount(w.WalletId, a.AccountId, a.CurrencyId, a.CurrentBalance, 0m)))
            .Where(a => scope.ContainsAccount(a.WalletId, a.AccountId))
            .ToList();
        var position = PositionPolicy.Calculate(
            scopeAccounts, await converter.PreloadAsync(scopeAccounts.Select(a => a.CurrencyId), cancellationToken));
        var exclusions = new AccountExclusions();
        foreach (var account in position.Excluded)
        {
            exclusions.Add(account.WalletId, account.AccountId, account.CurrencyId, await converter.NoRateReasonAsync(account.CurrencyId, cancellationToken));
        }

        // The forecast contract keeps its shape (no excludedAccounts): a wallet none of whose accounts entered the start balance
        // is in excludedWallets, as before; an account left out of a wallet that still counts is reported in missingRates (one
        // item per account), so no exclusion is silent.
        var includedWallets = wallets.Where(w => scope.WalletIds.Contains(w.WalletId)).ToList();
        var excludedWallets = exclusions.FullyExcludedWallets(includedWallets);
        var fullyExcluded = excludedWallets.Select(w => new WalletId(w.WalletId)).ToHashSet();
        foreach (var account in exclusions.Accounts.Where(a => !fullyExcluded.Contains(new WalletId(a.WalletId))))
        {
            converter.CountMissing(new CurrencyId(account.CurrencyId));
        }

        // A planned item bound to a wallet outside the scope (or to a wallet excluded for a missing rate) does not move the
        // total; walletless plans and loan payments are in the scope (shared membership rule).
        var trajectoryScope = scope with { WalletIds = scope.WalletIds.Where(w => !fullyExcluded.Contains(w)).ToHashSet() };

        // Normalized movements (shared identity and overdue rules): the remaining part only, an overdue item carried to today
        // once; the overdue window of this legacy report is the lower bound of the read (OverdueLookbackDays).
        var planned = await plannedOccurrencesSource.ListExpectedAsync(
            today.AddDays(-GetUpcomingPaymentsQuery.OverdueLookbackDays), to, cancellationToken);
        var loanItems = await debtObligationsLookup.ListUnpaidScheduleItemsAsync(to, cancellationToken);
        // The shared plan ↔ loan attribution (ADR-0020 §2, #95): a plan Confirmed as the loan schedule is not a second flow.
        var normalized = ForecastMovementPolicy.Distinct(
            planned
                .Where(o => LoanLinkAttribution.RoleOf(o.LoanId, o.LoanLinkState) != LoanLinkRole.RepresentsLoan)
                .Where(o => trajectoryScope.MembershipOf(o.WalletId) == PlanScopeMembership.InScope)
                .Select(o => ForecastMovementPolicy.FromOccurrence(
                    o.PlannedTransactionId, o.OccurrenceDate, o.EffectiveDate,
                    o.SignedAmount >= 0m ? PlanDirection.Income : PlanDirection.Expense,
                    Math.Abs(o.SignedAmount), o.CurrencyId, o.WalletId, today, o.IsOverdue))
                .Concat(loanItems
                    .GroupBy(i => (i.LoanId, i.DueDate))
                    .SelectMany(g => g.Select((item, ordinal) => ForecastMovementPolicy.FromLoanItem(
                        MovementIdentity.LoanDue(item.LoanId, item.DueDate, ordinal),
                        item.DueDate, item.OutstandingAmount, item.CurrencyId, today, item.IsOverdue)))));
        var loanNames = loanItems.GroupBy(i => i.LoanId).ToDictionary(g => g.Key, g => g.First().LoanName);

        var movements = new List<ForecastMovementDto>();
        foreach (var m in normalized)
        {
            var converted = await converter.ConvertAsync(m.SignedAmount, m.CurrencyId, cancellationToken);
            if (converted is null)
            {
                continue;
            }

            var isLoan = m.Identity.Source == MovementSource.LoanScheduleItem;
            movements.Add(new ForecastMovementDto(
                isLoan ? MovementKinds.LoanPayment : m.Class == MovementClass.Income ? MovementKinds.PlannedIncome : MovementKinds.PlannedExpense,
                m.ProjectionDate, m.OriginalDate, m.IsOverdue, m.SignedAmount, m.CurrencyId.Value, converted.Value,
                isLoan ? null : m.Identity.SourceId, m.WalletId?.Value,
                isLoan ? m.Identity.SourceId : null,
                isLoan ? loanNames[m.Identity.SourceId] : null));
        }

        var projection = CashFlowForecastCalculator.Project(today, to, position.Cash, movements);
        // Pending pairs: both flows stay; partial only when both the plan and the loan are movements of this forecast.
        var coverage = ReportCoverageDto.Of(LoanLinkAttribution.PossibleDuplicateReasons(
            PendingPairs(planned, loanNames),
            movements
                .Select(m => m.LoanId is { } loanId
                    ? AttributedMovement.Loan(new LoanId(loanId), m.Date)
                    : AttributedMovement.Plan(new PlannedTransactionId(m.PlannedTransactionId!.Value), m.Date))
                .ToList(),
            today,
            to));
        var ratesAsOf = converter.RatesAsOfDate(today);

        return new CashFlowForecastDto(
            primary.DisplayCurrencyId.Value,
            today,
            to,
            request.Months,
            position.Cash,
            projection.EndBalance,
            projection.MinBalance,
            projection.MinBalanceDate,
            projection.FirstNegativeDate,
            projection.NegativePeriods,
            projection.Days,
            ratesAsOf,
            LatestRateConverter.Source,
            converter.AppliedRates,
            Assumptions(ratesAsOf, converter.AppliedRates.Count > 0),
            excludedWallets,
            await converter.MissingRatesAsync(cancellationToken))
        {
            Coverage = coverage,
        };
    }

    /// <summary>The Pending plan ↔ loan pairs among the expected occurrences (shared with <c>upcoming-payments</c>).</summary>
    internal static IEnumerable<PendingLoanPair> PendingPairs(
        IEnumerable<ExpectedPlannedOccurrence> planned, IReadOnlyDictionary<Guid, string> loanNames) =>
        planned
            .Where(o => LoanLinkAttribution.RoleOf(o.LoanId, o.LoanLinkState) == LoanLinkRole.PossibleDuplicate)
            .Select(o => new PendingLoanPair(o.PlannedTransactionId, o.LoanId!.Value, loanNames.GetValueOrDefault(o.LoanId!.Value.Value, string.Empty)))
            .Distinct();

    private static IReadOnlyList<string> Assumptions(DateOnly ratesAsOf, bool anyRates)
    {
        var list = new List<string>
        {
            "Начальный остаток — текущие фактические балансы счетов кошельков с признаком «в общей сумме» (включая архивные счета); резервы фондов деньги со счёта не выводят.",
            "Учитываются ожидаемые наступления плановых операций (с пропусками, переносами и частичным исполнением) и неоплаченные платежи по графикам кредитов.",
            $"Просроченные плановые операции (не старше {GetUpcomingPaymentsQuery.OverdueLookbackDays} дней) и платежи по кредитам учитываются на сегодня.",
            "Плановая операция, подтверждённая как платёж кредита, учитывается один раз — по графику кредита.",
            "Плановые операции кошельков вне общей суммы не учитываются; плановые операции без кошелька учитываются.",
        };
        list.Add(anyRates
            ? $"Курсы валют — последние известные на {ratesAsOf:yyyy-MM-dd} (источник Frankfurter); будущие изменения курсов не учитываются."
            : "Все суммы в валюте основного кошелька — пересчёт курсов не потребовался.");
        return list;
    }
}

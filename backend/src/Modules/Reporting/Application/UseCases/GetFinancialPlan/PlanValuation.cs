using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Valuation basis of an amount (docs/api/openapi.yaml, FinancialPlanAmount.rateBasis; ADR-0017 §4).</summary>
public enum PlanRateBasis
{
    /// <summary>The amount is already in the calculation currency.</summary>
    Identity,

    /// <summary>The newest known rate on or before asOf: future movements, current balances, reserves, schedule, comparable facts.</summary>
    Latest,

    /// <summary>The rate of a date, or the closest earlier one: historical cash flow, historical balances, reconciliation.</summary>
    Historical,
}

/// <summary>A metric of the financial plan whose completeness is reported (FinancialPlanMetricCoverage.metric).</summary>
public enum PlanMetric
{
    Schedule,
    Actual,
    ActualHistorical,
    Forecast,
    CashBalance,
    ReservedBalance,
    FreeBalance,
    Reconciliation,
    Budgets,
}

/// <summary>Kind of a source item left out of the totals (FinancialPlanExclusion.sourceType).</summary>
public enum PlanExclusionSource
{
    Account,
    PlannedOccurrence,
    LoanScheduleItem,
    LoanUnscheduled,
    Operation,
    FundAllocation,
    BudgetPlannedExpense,
    BudgetEstimate,
    FundReservePlan,
}

/// <summary>A rate of one currency to the calculation currency and the date it belongs to.</summary>
public sealed record PlanRate(decimal Rate, DateOnly RateDate);

/// <summary>
/// An amount in its source currency and its valuation in the calculation currency (FinancialPlanAmount).
/// <paramref name="ConvertedAmount"/> and <paramref name="ValuationDate"/> are null without a rate.
/// </summary>
public sealed record PlanAmount(decimal Amount, decimal? ConvertedAmount, DateOnly? ValuationDate, PlanRateBasis RateBasis);

/// <summary>A rate actually applied by the projection (FinancialPlanAppliedRate).</summary>
public sealed record PlanAppliedRate(
    CurrencyId FromCurrencyId, CurrencyId ToCurrencyId, decimal Rate, DateOnly RateDate, PlanRateBasis Basis, string Source);

/// <summary>Identifier of the source item of an amount — the keys of FinancialPlanExclusion.</summary>
public sealed record PlanItemRef(
    PlanExclusionSource SourceType,
    WalletId? WalletId = null,
    AccountId? AccountId = null,
    PlannedTransactionId? PlannedTransactionId = null,
    DateOnly? OccurrenceDate = null,
    LoanId? LoanId = null,
    int? Position = null,
    OperationId? OperationId = null,
    FundId? FundId = null,
    BudgetId? BudgetId = null,
    ExpenseCategoryId? ExpenseCategoryId = null,
    Guid? ReservePlanId = null)
{
    public static PlanItemRef Occurrence(PlannedTransactionId planId, DateOnly occurrenceDate, WalletId? walletId) =>
        new(PlanExclusionSource.PlannedOccurrence, WalletId: walletId, PlannedTransactionId: planId, OccurrenceDate: occurrenceDate);

    public static PlanItemRef LoanItem(LoanId loanId, int position) =>
        new(PlanExclusionSource.LoanScheduleItem, LoanId: loanId, Position: position);

    public static PlanItemRef LoanUnscheduled(LoanId loanId) => new(PlanExclusionSource.LoanUnscheduled, LoanId: loanId);

    public static PlanItemRef Account(WalletId walletId, AccountId accountId) =>
        new(PlanExclusionSource.Account, WalletId: walletId, AccountId: accountId);

    public static PlanItemRef Operation(OperationId operationId, WalletId? walletId) =>
        new(PlanExclusionSource.Operation, WalletId: walletId, OperationId: operationId);

    public static PlanItemRef BudgetPlannedExpense(
        BudgetId budgetId, ExpenseCategoryId categoryId, PlannedTransactionId planId, DateOnly occurrenceDate, WalletId? walletId) =>
        new(PlanExclusionSource.BudgetPlannedExpense, WalletId: walletId, PlannedTransactionId: planId, OccurrenceDate: occurrenceDate,
            BudgetId: budgetId, ExpenseCategoryId: categoryId);

    public static PlanItemRef BudgetEstimate(BudgetId budgetId, ExpenseCategoryId categoryId) =>
        new(PlanExclusionSource.BudgetEstimate, BudgetId: budgetId, ExpenseCategoryId: categoryId);

    public static PlanItemRef FundReservePlan(Guid reservePlanId, FundId fundId, WalletId? walletId, AccountId? accountId, DateOnly date) =>
        new(PlanExclusionSource.FundReservePlan, WalletId: walletId, AccountId: accountId, OccurrenceDate: date, FundId: fundId,
            ReservePlanId: reservePlanId);

    public static PlanItemRef FundAllocation(FundId fundId, WalletId walletId, AccountId? accountId) =>
        new(PlanExclusionSource.FundAllocation, WalletId: walletId, AccountId: accountId, FundId: fundId);
}

/// <summary>
/// An item left out of the totals for a missing rate, with its source amount and currency (ADR-0017 §4):
/// the missing amount is not zero. <paramref name="ValuationDate"/> is null for the Latest basis.
/// </summary>
public sealed record PlanExclusion(
    PlanItemRef Item,
    decimal Amount,
    CurrencyId CurrencyId,
    DateOnly? ValuationDate,
    PlanRateBasis Basis,
    string Reason,
    IReadOnlyList<PlanMetric> Metrics)
{
    /// <summary>#142: the number of the exclusion within one projection (1-based, stable): coverage reasons refer to it.</summary>
    public int Id { get; init; }

    /// <summary>
    /// #142: the currency whose rate to the calculation currency is missing — the amount's own currency, or the other leg of a
    /// conversion through the calculation currency (a fund or a budget currency). The missing pair is
    /// <c>RateCurrencyId → calculation currency</c> on <see cref="ValuationDate"/> (null — the latest known rate, no date).
    /// </summary>
    public CurrencyId RateCurrencyId { get; init; } = CurrencyId;
}

/// <summary>
/// Immutable rates of one financial-plan request (ADR-0017 §4): the Latest rate per currency (the newest
/// rate dated on or before asOf) and historical rates per (currency, date). Cross rates through the primary
/// currency come from ExchangeRates (<see cref="IExchangeRateLookup"/>, ADR-0013 §6) and are not recomputed
/// here; there is no 1:1 assumption for any currency (USDT included).
/// </summary>
public sealed class PlanRateTable
{
    /// <summary>Rate source of every rate (ADR-0004: the only rate provider).</summary>
    public const string Source = LatestRateConverter.Source;

    private readonly Dictionary<CurrencyId, PlanRate> _latest;
    private readonly Dictionary<CurrencyId, SortedList<DateOnly, PlanRate>> _historical;
    private readonly Dictionary<CurrencyId, string> _codes;

    private PlanRateTable(
        CurrencyId targetCurrencyId,
        DateOnly asOf,
        Dictionary<CurrencyId, PlanRate> latest,
        Dictionary<CurrencyId, SortedList<DateOnly, PlanRate>> historical,
        Dictionary<CurrencyId, string> codes)
    {
        TargetCurrencyId = targetCurrencyId;
        AsOf = asOf;
        _latest = latest;
        _historical = historical;
        _codes = codes;
    }

    public CurrencyId TargetCurrencyId { get; }
    public DateOnly AsOf { get; }

    /// <summary>The Latest rate of a currency other than the target, or null when unknown.</summary>
    public PlanRate? Latest(CurrencyId currencyId) => _latest.TryGetValue(currencyId, out var rate) ? rate : null;

    /// <summary>The rate of the date or of the closest earlier loaded date; null when nothing is on or before the date.</summary>
    public PlanRate? Historical(CurrencyId currencyId, DateOnly date)
    {
        if (!_historical.TryGetValue(currencyId, out var byDate) || byDate.Count == 0)
        {
            return null;
        }

        var keys = byDate.Keys;
        int lo = 0, hi = keys.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (keys[mid] <= date)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found < 0 ? null : byDate.Values[found];
    }

    /// <summary>Currency code for messages; the id when the code is unknown.</summary>
    public string CodeOf(CurrencyId currencyId) => _codes.TryGetValue(currencyId, out var code) ? code : currencyId.Value.ToString();

    /// <summary>
    /// Loads the rates of one request: per currency one Latest read and one batched history read over the
    /// range of the requested dates (no N+1, review W3 R3). Latest is the newest of "history on asOf" and
    /// "latest quote" whose date is not after asOf (ADR-0017 §4: the same rate as the historical valuation of asOf).
    /// With <paramref name="historicalWindows"/> (disjoint date intervals) the history is read once per currency and
    /// window that holds its dates, so the gaps between distant windows are not read (ADR-0019, review R3).
    /// </summary>
    public static async Task<PlanRateTable> LoadAsync(
        IExchangeRateLookup exchangeRateLookup,
        ICurrencyLookup currencyLookup,
        CurrencyId targetCurrencyId,
        DateOnly asOf,
        IEnumerable<CurrencyId> latestCurrencies,
        IEnumerable<(CurrencyId CurrencyId, DateOnly Date)> historicalDates,
        CancellationToken cancellationToken,
        IReadOnlyList<(DateOnly From, DateOnly To)>? historicalWindows = null)
    {
        var latest = new Dictionary<CurrencyId, PlanRate>();
        var historical = new Dictionary<CurrencyId, SortedList<DateOnly, PlanRate>>();
        var codes = new Dictionary<CurrencyId, string>();
        var historicalNeeds = historicalDates
            .Where(d => d.CurrencyId != targetCurrencyId)
            .GroupBy(d => d.CurrencyId)
            .ToList();
        var currencies = latestCurrencies.Where(c => c != targetCurrencyId)
            .Concat(historicalNeeds.Select(g => g.Key))
            .Distinct()
            .ToList();

        // #160: one read of the codes (the calculation currency included — the reserve pair reasons and the digits of a forecast
        // release name it), only when some currency other than the target is needed; never more commands than one per currency.
        if (currencies.Count > 0)
        {
            foreach (var code in await currencyLookup.GetAllAsync(cancellationToken) ?? [])
            {
                codes[code.Id] = code.Code;
            }
        }

        foreach (var currencyId in latestCurrencies.Where(c => c != targetCurrencyId).Distinct())
        {
            var onAsOf = await exchangeRateLookup.GetHistoricalRateAsync(currencyId, targetCurrencyId, asOf, cancellationToken);
            var quote = await exchangeRateLookup.GetLatestRateWithDateAsync(currencyId, targetCurrencyId, cancellationToken);
            PlanRate? best = onAsOf is { } h ? new PlanRate(h.Rate, h.RatesAsOfDate) : null;
            if (quote is { } q && q.RatesAsOfDate <= asOf && (best is null || q.RatesAsOfDate > best.RateDate))
            {
                best = new PlanRate(q.Rate, q.RatesAsOfDate);
            }

            if (best is not null)
            {
                latest[currencyId] = best;
            }
        }

        foreach (var group in historicalNeeds)
        {
            var ranges = historicalWindows is null
                ? [(From: group.Min(d => d.Date), To: group.Max(d => d.Date))]
                : historicalWindows
                    .Select(w => group.Where(d => d.Date >= w.From && d.Date <= w.To).Select(d => d.Date).ToList())
                    .Where(dates => dates.Count > 0)
                    .Select(dates => (From: dates.Min(), To: dates.Max()))
                    .ToList();
            var byDate = new SortedList<DateOnly, PlanRate>();
            foreach (var (from, to) in ranges)
            {
                var rates = await exchangeRateLookup.GetHistoricalRatesAsync(group.Key, targetCurrencyId, from, to, cancellationToken);
                foreach (var (date, rate) in rates)
                {
                    byDate[date] = new PlanRate(rate.Rate, rate.RatesAsOfDate);
                }
            }

            historical[group.Key] = byDate;
        }

        return new PlanRateTable(targetCurrencyId, asOf, latest, historical, codes);
    }

    /// <summary>Builds a table from given rates (unit tests, synthetic rates such as "1 USDT = 1 USD" in a test only).</summary>
    public sealed class Builder(CurrencyId targetCurrencyId, DateOnly asOf)
    {
        private readonly Dictionary<CurrencyId, PlanRate> _latest = [];
        private readonly Dictionary<CurrencyId, SortedList<DateOnly, PlanRate>> _historical = [];
        private readonly Dictionary<CurrencyId, string> _codes = [];

        public Builder WithLatest(CurrencyId currencyId, decimal rate, DateOnly rateDate)
        {
            _latest[currencyId] = new PlanRate(rate, rateDate);
            return this;
        }

        public Builder WithHistorical(CurrencyId currencyId, DateOnly date, decimal rate)
        {
            if (!_historical.TryGetValue(currencyId, out var byDate))
            {
                byDate = new SortedList<DateOnly, PlanRate>();
                _historical[currencyId] = byDate;
            }

            byDate[date] = new PlanRate(rate, date);
            return this;
        }

        public Builder WithCode(CurrencyId currencyId, string code)
        {
            _codes[currencyId] = code;
            return this;
        }

        public PlanRateTable Build() => new(targetCurrencyId, asOf, new(_latest), new(_historical), new(_codes));
    }
}

/// <summary>
/// Valuer of one financial-plan request (ADR-0017 §4): converts amounts on the Latest or the Historical basis
/// from a <see cref="PlanRateTable"/>, keeps the journal of applied rates and of excluded items with their
/// source amount, currency and identifiers. Arithmetic is decimal without rounding (ADR-0005).
/// <see cref="LatestRateConverter"/> and the older reports are not affected.
/// </summary>
public sealed class PlanValuation(PlanRateTable rates)
{
    private readonly Dictionary<(CurrencyId, PlanRateBasis, DateOnly), PlanAppliedRate> _applied = [];
    private readonly List<PlanExclusion> _exclusions = [];

    public PlanRateTable Rates => rates;
    public CurrencyId TargetCurrencyId => rates.TargetCurrencyId;
    public DateOnly AsOf => rates.AsOf;

    /// <summary>Applied rates (Latest first), ordered by currency and date.</summary>
    public IReadOnlyList<PlanAppliedRate> AppliedRates =>
        _applied.Values
            .OrderBy(r => r.Basis)
            .ThenBy(r => r.FromCurrencyId.Value)
            .ThenBy(r => r.RateDate)
            .ToList();

    /// <summary>Exclusions in the order they were found; one entry per (item, currency, basis, date).</summary>
    public IReadOnlyList<PlanExclusion> Exclusions => _exclusions;

    /// <summary>The earliest applied Latest rate date; asOf when no Latest rate was needed (FinancialPlan.latestRatesAsOfDate).</summary>
    public DateOnly LatestRatesAsOfDate =>
        _applied.Values.Where(r => r.Basis == PlanRateBasis.Latest).Select(r => r.RateDate).DefaultIfEmpty(AsOf).Min();

    /// <summary>
    /// Rate of <paramref name="currencyId"/> to the calculation currency on the basis (1 for the target itself).
    /// Journals the applied rate. <paramref name="date"/> is required for the Historical basis.
    /// </summary>
    public bool TryRate(CurrencyId currencyId, PlanRateBasis basis, DateOnly? date, out decimal rate, out DateOnly rateDate)
    {
        var valuationDate = basis == PlanRateBasis.Historical
            ? date ?? throw new ArgumentException("A historical valuation needs a date.", nameof(date))
            : AsOf;
        if (currencyId == TargetCurrencyId)
        {
            rate = 1m;
            rateDate = valuationDate;
            return true;
        }

        var found = basis == PlanRateBasis.Historical
            ? rates.Historical(currencyId, valuationDate)
            : rates.Latest(currencyId);
        if (found is null)
        {
            rate = 0m;
            rateDate = default;
            return false;
        }

        var journalBasis = basis == PlanRateBasis.Historical ? PlanRateBasis.Historical : PlanRateBasis.Latest;
        _applied.TryAdd(
            (currencyId, journalBasis, found.RateDate),
            new PlanAppliedRate(currencyId, TargetCurrencyId, found.Rate, found.RateDate, journalBasis, PlanRateTable.Source));
        rate = found.Rate;
        rateDate = found.RateDate;
        return true;
    }

    /// <summary>True when the amount can be valued on the basis.</summary>
    public bool HasRate(CurrencyId currencyId, PlanRateBasis basis, DateOnly? date) =>
        TryRate(currencyId, basis, date, out _, out _);

    /// <summary>
    /// Values the amount; without a rate the converted amount is null (never 1:1). Exclusions are recorded
    /// explicitly with <see cref="Exclude"/> so that every excluded item appears once with its main amount.
    /// </summary>
    public PlanAmount Value(decimal amount, CurrencyId currencyId, PlanRateBasis basis, DateOnly? date)
    {
        if (!TryRate(currencyId, basis, date, out var rate, out var rateDate))
        {
            return new PlanAmount(amount, null, null, basis);
        }

        var appliedBasis = currencyId == TargetCurrencyId ? PlanRateBasis.Identity : basis;
        return new PlanAmount(amount, amount * rate, rateDate, appliedBasis);
    }

    /// <summary>Records an excluded item; a repeated (item, currency, basis, date) only adds metrics.</summary>
    public void Exclude(
        PlanItemRef item, decimal amount, CurrencyId currencyId, PlanRateBasis basis, DateOnly? date, params PlanMetric[] metrics) =>
        Exclude(item, amount, currencyId, basis, date, matchAmount: false, null, metrics);

    /// <summary>
    /// #142: an exclusion of a conversion through the calculation currency (<paramref name="currencyId"/> → <paramref name="otherCurrencyId"/>,
    /// Latest): the missing rate is the one of the leg that has none (the amount's own currency first).
    /// </summary>
    public void ExcludeConversion(
        PlanItemRef item, decimal amount, CurrencyId currencyId, CurrencyId otherCurrencyId, params PlanMetric[] metrics) =>
        Exclude(
            item, amount, currencyId, PlanRateBasis.Latest, null, matchAmount: false,
            HasRate(currencyId, PlanRateBasis.Latest, null) ? otherCurrencyId : currencyId, metrics);

    /// <summary>#142: adds a metric to the exclusions with the given ids (a coverage reason of the period names them).</summary>
    public void AddMetric(IEnumerable<int> exclusionIds, PlanMetric metric)
    {
        foreach (var id in exclusionIds)
        {
            var existing = _exclusions[id - 1];
            if (!existing.Metrics.Contains(metric))
            {
                _exclusions[id - 1] = existing with { Metrics = existing.Metrics.Append(metric).Order().ToList() };
            }
        }
    }

    /// <summary>
    /// Как <see cref="Exclude(PlanItemRef, decimal, CurrencyId, PlanRateBasis, DateOnly?, PlanMetric[])"/>, но запись
    /// с другой суммой не сливается: у позиции расписания метрика Schedule несёт назначенную сумму, а Forecast — остаток
    /// к исполнению (ревью #58, N2). Совпадающие суммы дают одну запись с обеими метриками.
    /// </summary>
    public void ExcludeWithAmount(
        PlanItemRef item, decimal amount, CurrencyId currencyId, PlanRateBasis basis, DateOnly? date, params PlanMetric[] metrics) =>
        Exclude(item, amount, currencyId, basis, date, matchAmount: true, null, metrics);

    private void Exclude(
        PlanItemRef item, decimal amount, CurrencyId currencyId, PlanRateBasis basis, DateOnly? date, bool matchAmount,
        CurrencyId? rateCurrencyId, PlanMetric[] metrics)
    {
        var valuationDate = basis == PlanRateBasis.Historical ? date : null;
        var index = _exclusions.FindIndex(e =>
            e.Item == item && e.CurrencyId == currencyId && e.Basis == basis && e.ValuationDate == valuationDate
            && (!matchAmount || e.Amount == amount));
        if (index >= 0)
        {
            var existing = _exclusions[index];
            _exclusions[index] = existing with
            {
                Metrics = existing.Metrics.Concat(metrics).Distinct().Order().ToList(),
            };
            return;
        }

        var rateCurrency = rateCurrencyId ?? currencyId;
        var code = rates.CodeOf(rateCurrency);
        var reason = valuationDate is { } d
            ? $"Курс валюты {code} на дату {d:yyyy-MM-dd} недоступен."
            : $"Курс валюты {code} недоступен.";
        _exclusions.Add(new PlanExclusion(item, amount, currencyId, valuationDate, basis, reason, metrics.Distinct().Order().ToList())
        {
            Id = _exclusions.Count + 1,
            RateCurrencyId = rateCurrency,
        });
    }
}

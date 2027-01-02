using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// The actual contributions of the funds for a saved plan (#139; ADR-0025 §2, ADR-0027 §4) on the accounts of the plan scope, valued
/// by the Latest rate in the plan currency (null — no rate, never 0): the movements of the reserve journal (a reserve, the undo of a
/// legacy execution, a release by the user) and, before the journal of a fund started, the legacy execution records (R3) by their
/// occurrence date — the part already in the journal is never counted twice. Netted per fund and month, never below 0: a reserve moved
/// between accounts (released on one, reserved on another) or released back is not a new contribution. Also the legacy records
/// themselves (their planned nominal — the planned intent of the closed months before the capture). Never the current allocation.
/// </summary>
public sealed class SavedPlanFundFacts(IFundContributionFactsSource funds, IExchangeRateLookup rates, IWalletScopeSource walletScopeSource)
{
    /// <summary>The contributions of the funds linked by the plan (legacy «Fund» entries) up to asOf, by month (the rolling forecast).</summary>
    public async Task<IReadOnlyList<MatrixFundMonthFact>> ListAsync(FinancialPlanDefinitionView plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var fundIds = plan.Months.SelectMany(m => m.Entries).Where(e => e.Kind == FinancialPlanEntryKind.Fund).Select(e => e.SourceId).ToHashSet();
        if (fundIds.Count == 0 || plan.From > asOf)
        {
            return [];
        }

        var facts = await ReadAsync(plan, asOf, cancellationToken);
        return facts.MonthFacts.Where(f => fundIds.Contains(f.FundId)).ToList();
    }

    /// <summary>The contributions of every fund in the plan period up to asOf (month facts) and the legacy records of the period.</summary>
    public async Task<SavedPlanFundInputs> ReadAsync(FinancialPlanDefinitionView plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var to = plan.To < asOf ? plan.To : asOf;
        var records = await funds.ListContributionRecordsAsync(plan.From, plan.To, cancellationToken);
        var movements = plan.From <= to ? await funds.ListReserveMovementsAsync(plan.From, to, cancellationToken) : [];
        if (records.Count == 0 && movements.Count == 0)
        {
            return SavedPlanFundInputs.Empty;
        }

        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var wallets = await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken);
        var projectionScope = ReportingScopePolicy.Resolve(
            scope,
            wallets.Select(w => new ScopeWallet(w.WalletId, w.IncludeInTotal, w.IsArchived, w.Accounts.Select(a => new ScopeAccount(a.AccountId, a.IsArchived)).ToList())));
        var walletOf = wallets.SelectMany(w => w.Accounts.Select(a => (a.AccountId, w.WalletId))).ToDictionary(x => x.AccountId, x => x.WalletId);
        bool InScope(AccountId accountId) => walletOf.TryGetValue(accountId, out var walletId) && projectionScope.ContainsAccount(walletId, accountId);

        var currencyRates = new Dictionary<CurrencyId, decimal?>();
        async Task<decimal?> RateAsync(CurrencyId currency)
        {
            if (!currencyRates.TryGetValue(currency, out var rate))
            {
                rate = currency == plan.CurrencyId ? 1m : await rates.GetRateAsync(currency, plan.CurrencyId, cancellationToken);
                currencyRates[currency] = rate;
            }

            return rate;
        }

        var result = new List<MatrixFundRecord>();
        var lines = new List<(Guid FundId, bool IsDebt, MatrixFundFact Line)>();
        foreach (var record in records.Where(r => InScope(r.AccountId)))
        {
            var rate = await RateAsync(record.CurrencyId);
            result.Add(new MatrixFundRecord(
                record.FundId.Value, record.ScheduleId,
                $"{record.ScheduleId}:{record.Revision}:{record.OriginalDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}",
                record.OriginalDate, record.CurrencyId, record.PlannedAmount, record.ExecutedAmount,
                record.PlannedAmount is { } planned && rate is { } p ? planned * p : null,
                rate is { } r ? record.ExecutedAmount * r : null,
                record.RemainderCancelled));
            if (record.PreJournalAmount != 0m && record.OriginalDate <= to)
            {
                // A legacy fund before the journal was never a Debt (the journal migration classified every fund as Unclassified).
                lines.Add((record.FundId.Value, false, new MatrixFundFact(
                    record.FundId.Value, record.OriginalDate, rate is { } h ? record.PreJournalAmount * h : null)));
            }
        }

        // #160: a whole-wallet movement counts when its wallet is in the scope.
        foreach (var movement in movements.Where(m => m.AccountId is { } account ? InScope(account) : projectionScope.WalletIds.Contains(m.WalletId)))
        {
            var rate = await RateAsync(movement.CurrencyId);
            lines.Add((movement.FundId.Value, movement.IsDebt, new MatrixFundFact(
                movement.FundId.Value, movement.Date, rate is { } m ? movement.Amount * m : null)));
        }

        var months = lines
            .GroupBy(l => (l.FundId, l.IsDebt, Month: new DateOnly(l.Line.Date.Year, l.Line.Date.Month, 1)))
            .Select(g =>
            {
                var items = g.Select(l => l.Line).OrderBy(l => l.Date).ToList();
                decimal? amount = items.Any(l => l.Amount is null) ? null : Math.Max(0m, items.Sum(l => l.Amount!.Value));
                return new MatrixFundMonthFact(g.Key.FundId, g.Key.Month, g.Key.IsDebt, amount, items);
            })
            .ToList();
        return new SavedPlanFundInputs(result, months);
    }
}

/// <summary>The legacy execution records of the plan period and the actual contributions of every fund by month (plan currency).</summary>
public sealed record SavedPlanFundInputs(IReadOnlyList<MatrixFundRecord> Records, IReadOnlyList<MatrixFundMonthFact> MonthFacts)
{
    public static readonly SavedPlanFundInputs Empty = new([], []);
}

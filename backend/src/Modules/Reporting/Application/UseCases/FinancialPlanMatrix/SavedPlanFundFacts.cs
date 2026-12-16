using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// The fund contribution records of a saved plan (R5; release blocker #98; #115 — ADR-0025 §2): the execution records of every
/// fund whose occurrence date is in the plan period, executed on an account of the plan scope (review of PR #91), valued by the
/// Latest rate in the plan currency (null — no rate, never 0). The executed part is the fact (the working assignment of a fund
/// for the rolling forecast too); the planned amount is the nominal of an executed occurrence; the records of funds outside the
/// plan of a month are the reconciliation line «взносы вне плана».
/// </summary>
public sealed class SavedPlanFundFacts(IFundReservePlansSource fundPlans, IExchangeRateLookup rates, IWalletScopeSource walletScopeSource)
{
    /// <summary>The executed contributions of the funds of the plan up to asOf (the facts of the rolling forecast).</summary>
    public async Task<IReadOnlyList<MatrixFundFact>> ListAsync(FinancialPlanDefinitionView plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var fundIds = plan.Months.SelectMany(m => m.Entries).Where(e => e.Kind == FinancialPlanEntryKind.Fund).Select(e => e.SourceId).ToHashSet();
        if (fundIds.Count == 0)
        {
            return [];
        }

        return (await ListRecordsAsync(plan, cancellationToken))
            .Where(r => fundIds.Contains(r.FundId) && r.ExecutedAmount > 0m && r.OriginalDate <= asOf)
            .Select(r => new MatrixFundFact(r.FundId, r.OriginalDate, r.Executed))
            .ToList();
    }

    /// <summary>Every execution record of the plan period on an account of the plan scope, in the plan currency.</summary>
    public async Task<IReadOnlyList<MatrixFundRecord>> ListRecordsAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken)
    {
        var records = await fundPlans.ListContributionRecordsAsync(plan.From, plan.To, cancellationToken);
        if (records.Count == 0)
        {
            return [];
        }

        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var wallets = await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken);
        var projectionScope = ReportingScopePolicy.Resolve(
            scope,
            wallets.Select(w => new ScopeWallet(w.WalletId, w.IncludeInTotal, w.IsArchived, w.Accounts.Select(a => new ScopeAccount(a.AccountId, a.IsArchived)).ToList())));
        var walletOf = wallets.SelectMany(w => w.Accounts.Select(a => (a.AccountId, w.WalletId))).ToDictionary(x => x.AccountId, x => x.WalletId);
        var currencyRates = new Dictionary<CurrencyId, decimal?>();
        var result = new List<MatrixFundRecord>();
        foreach (var record in records)
        {
            if (!walletOf.TryGetValue(record.AccountId, out var walletId) || !projectionScope.ContainsAccount(walletId, record.AccountId))
            {
                continue;
            }

            if (!currencyRates.TryGetValue(record.CurrencyId, out var rate))
            {
                rate = record.CurrencyId == plan.CurrencyId ? 1m : await rates.GetRateAsync(record.CurrencyId, plan.CurrencyId, cancellationToken);
                currencyRates[record.CurrencyId] = rate;
            }

            result.Add(new MatrixFundRecord(
                record.FundId.Value, record.ScheduleId,
                $"{record.ScheduleId}:{record.Revision}:{record.OriginalDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}",
                record.OriginalDate, record.CurrencyId, record.PlannedAmount, record.ExecutedAmount,
                record.PlannedAmount is { } planned && rate is { } p ? planned * p : null,
                rate is { } r ? record.ExecutedAmount * r : null,
                record.RemainderCancelled));
        }

        return result;
    }
}

using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// The executed fund contributions of a saved plan (R5; release blocker #98 — also the working assignment of a fund, so the
/// rolling forecast, the approved revision and the matrix read the same facts): the funds of the plan (and of its baseline), the
/// occurrence dates in [plan from, min(plan to, asOf)], executed on an account of the plan scope (review of PR #91), valued by
/// the Latest rate in the plan currency (null — no rate, never 0).
/// </summary>
public sealed class SavedPlanFundFacts(IFundReservePlansSource fundPlans, IExchangeRateLookup rates, IWalletScopeSource walletScopeSource)
{
    public async Task<IReadOnlyList<MatrixFundFact>> ListAsync(
        FinancialPlanDefinitionView plan, IEnumerable<Guid> extraFundIds, DateOnly asOf, CancellationToken cancellationToken)
    {
        var fundIds = plan.Months.SelectMany(m => m.Entries).Where(e => e.Kind == FinancialPlanEntryKind.Fund).Select(e => e.SourceId)
            .Concat(extraFundIds)
            .ToHashSet();
        var factsTo = plan.To < asOf ? plan.To : asOf;
        if (fundIds.Count == 0 || factsTo < plan.From)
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
        var facts = new List<MatrixFundFact>();
        foreach (var fact in await fundPlans.ListContributionFactsAsync(plan.From, factsTo, cancellationToken))
        {
            if (!fundIds.Contains(fact.FundId.Value)
                || !walletOf.TryGetValue(fact.AccountId, out var walletId)
                || !projectionScope.ContainsAccount(walletId, fact.AccountId))
            {
                continue;
            }

            if (!currencyRates.TryGetValue(fact.CurrencyId, out var rate))
            {
                rate = await rates.GetRateAsync(fact.CurrencyId, plan.CurrencyId, cancellationToken);
                currencyRates[fact.CurrencyId] = rate;
            }

            facts.Add(new MatrixFundFact(fact.FundId.Value, fact.OriginalDate, rate is { } r ? fact.ExecutedAmount * r : null));
        }

        return facts;
    }
}

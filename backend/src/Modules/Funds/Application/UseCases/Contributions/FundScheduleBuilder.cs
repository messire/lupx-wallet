using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Runs the pure schedule rule (<see cref="FundContributionSchedule"/>, ADR-0020 §4; R3) for loaded funds: for an automatic
/// strategy it computes what is left to provide — max(0, target − counted spent − reserved), in the fund currency at the
/// current rates, then in the strategy's account currency (null when any rate is missing: never 1:1, ADR-0004 §9) — and
/// resolves the account of the strategy's wallet + currency (an archived account or wallet — none). A fixed number of
/// queries: the wallets with their accounts and the facts of the spendings of all funds.
/// </summary>
public sealed class FundScheduleBuilder(
    PaymentFactsReader factsReader,
    IExchangeRateLookup exchangeRateLookup,
    IBusinessDateProvider businessDateProvider,
    IWalletTotalsSource walletTotalsSource)
{
    public async Task<IReadOnlyDictionary<FundId, FundScheduleResult>> BuildAsync(
        IReadOnlyList<Fund> funds, DateOnly asOf, DateOnly to, CancellationToken cancellationToken)
    {
        var result = new Dictionary<FundId, FundScheduleResult>();
        if (funds.Count == 0)
        {
            return result;
        }

        var automatic = funds.Where(f => f.IsActive && f.Strategy != FundStrategy.Manual).ToList();
        var accounts = automatic.Count == 0 ? new Dictionary<(WalletId, CurrencyId), AccountId?>() : await AccountsAsync(cancellationToken);
        var facts = automatic.Count == 0
            ? null
            : await factsReader.ReadAsync(automatic.SelectMany(f => f.Spendings.Select(s => s.OperationId)), cancellationToken);
        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);

        foreach (var fund in funds)
        {
            FundStrategyContext? context = null;
            if (fund.IsActive && fund.Strategy != FundStrategy.Manual)
            {
                var accountId = accounts.GetValueOrDefault((fund.ContributionWalletId!.Value, fund.ContributionCurrencyId!.Value));
                context = new FundStrategyContext(await LeftToProvideAsync(fund, facts!, converter, cancellationToken), accountId);
            }

            result[fund.Id] = FundContributionSchedule.Build(fund, asOf, to, context);
        }

        return result;
    }

    /// <summary>The account of the wallet + currency that may take a reserve (not archived, its wallet not archived), or null.</summary>
    public async Task<AccountId?> ResolveStrategyAccountAsync(Fund fund, CancellationToken cancellationToken) =>
        fund.Strategy == FundStrategy.Manual
            ? null
            : (await AccountsAsync(cancellationToken)).GetValueOrDefault((fund.ContributionWalletId!.Value, fund.ContributionCurrencyId!.Value));

    private async Task<Dictionary<(WalletId, CurrencyId), AccountId?>> AccountsAsync(CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var map = new Dictionary<(WalletId, CurrencyId), AccountId?>();
        foreach (var wallet in wallets)
        {
            foreach (var account in wallet.Accounts)
            {
                map[(wallet.WalletId, account.CurrencyId)] = wallet.IsArchived || account.IsArchived ? null : account.AccountId;
            }
        }

        return map;
    }

    private static async Task<decimal?> LeftToProvideAsync(
        Fund fund, PaymentFacts facts, CurrentRateConverter converter, CancellationToken cancellationToken)
    {
        var scope = converter.Into(fund.CurrencyId);
        var spent = await FundSpendingValuation.CountedSpentAsync(fund, facts, scope, cancellationToken);
        var reserved = 0m;
        foreach (var allocation in fund.Allocations.Where(a => a.Amount != 0m))
        {
            reserved += await scope.ConvertAsync(allocation.Amount, allocation.CurrencyId, cancellationToken) ?? 0m;
        }

        if (scope.MissingCurrencyIds.Count > 0)
        {
            return null;
        }

        var left = Math.Max(0m, fund.TargetAmount - spent - reserved);
        return await converter.Into(fund.ContributionCurrencyId!.Value).ConvertAsync(left, fund.CurrencyId, cancellationToken);
    }
}

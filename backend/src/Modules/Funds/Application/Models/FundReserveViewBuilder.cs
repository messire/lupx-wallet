using LupexWallet.SharedKernel;
using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Domain;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Builds <see cref="FundReserveView"/> (ADR-0017 §8) from loaded funds: one facts query for the spendings of all funds
/// and one rate lookup per currency pair (<see cref="CurrentRateConverter"/>), the remaining amount computed exactly as
/// in <see cref="FundViewBuilder"/> (<see cref="FundSpendingValuation"/>, <see cref="Fund.Remaining"/>).
/// </summary>
public sealed class FundReserveViewBuilder(PaymentFactsReader factsReader, IExchangeRateLookup exchangeRateLookup, IBusinessDateProvider businessDateProvider)
{
    public async Task<IReadOnlyList<FundReserveView>> BuildAsync(IReadOnlyList<Fund> funds, CancellationToken cancellationToken)
    {
        if (funds.Count == 0)
        {
            return [];
        }

        var facts = await factsReader.ReadAsync(funds.SelectMany(f => f.Spendings.Select(s => s.OperationId)), cancellationToken);
        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);

        var result = new List<FundReserveView>(funds.Count);
        foreach (var fund in funds.OrderBy(f => f.CreatedAt))
        {
            var scope = converter.Into(fund.CurrencyId);
            var spent = await FundSpendingValuation.CountedSpentAsync(fund, facts, scope, cancellationToken);

            result.Add(new FundReserveView(
                fund.Id,
                fund.Name,
                fund.CurrencyId,
                fund.TargetAmount,
                fund.Remaining(spent),
                fund.LinkedLoanId,
                fund.CreatedAt,
                // #157: only addressed positions reach Reporting; general positions (not written publicly before #158) come
                // with the revaluation of #160.
                fund.Allocations
                    .Where(a => a.Amount != 0m && a.AccountId is not null)
                    .OrderBy(a => a.CreatedAt)
                    .Select(a => new FundReserveAllocation(a.WalletId, a.AccountId!.Value, a.CurrencyId, a.Amount))
                    .ToList(),
                scope.MissingCurrencyIds)
            {
                Kind = fund.Kind.ToString(),
                InDebtQueue = fund.IsQueuedDebt,
                Priority = fund.Priority,
                TargetDate = fund.TargetDate,
                ReserveJournalFrom = fund.ReserveJournalFrom,
            });
        }

        return result;
    }
}

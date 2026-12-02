using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Builds fund and wallet views with the coverage deficit: reads current wallet balances
/// (IWalletTotalsSource, one query), the reserves of all active funds per wallet and the facts of the
/// spending operations (one query for all funds) — a spending of a deleted operation does not count.
/// </summary>
public sealed class FundViewBuilder(IFundRepository repository, IWalletTotalsSource walletTotalsSource, PaymentFactsReader factsReader)
{
    public async Task<FundDto> BuildAsync(Fund fund, CancellationToken cancellationToken) =>
        (await BuildAsync([fund], cancellationToken))[0];

    public async Task<IReadOnlyList<FundDto>> BuildAsync(IReadOnlyList<Fund> funds, CancellationToken cancellationToken)
    {
        if (funds.Count == 0)
        {
            return [];
        }

        var deficits = await GetWalletDeficitsAsync(cancellationToken);
        var facts = await factsReader.ReadAsync(funds.SelectMany(f => f.Spendings.Select(s => s.OperationId)), cancellationToken);
        return funds.Select(fund => ToDto(fund, deficits, facts)).ToList();
    }

    /// <summary>All wallets, including archived (their reserve is always 0, archiving requires releasing it).</summary>
    public async Task<IReadOnlyList<WalletReservationDto>> BuildWalletSummariesAsync(CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllAsync(cancellationToken);
        var reserved = await GetReservedAsync(cancellationToken);
        return wallets.Select(w => ToSummary(w.WalletId, w.CurrencyId, w.CurrentBalance, reserved)).ToList();
    }

    public async Task<WalletReservationDto?> BuildWalletSummaryAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllAsync(cancellationToken);
        var wallet = wallets.FirstOrDefault(w => w.WalletId == walletId);
        if (wallet is null)
        {
            return null;
        }

        var reserved = await repository.GetReservedOnWalletAsync(walletId, cancellationToken);
        return ToSummary(wallet.WalletId, wallet.CurrencyId, wallet.CurrentBalance, new Dictionary<WalletId, decimal> { [walletId] = reserved });
    }

    private static WalletReservationDto ToSummary(
        WalletId walletId, CurrencyId currencyId, decimal balance, IReadOnlyDictionary<WalletId, decimal> reservedByWallet)
    {
        var reserved = reservedByWallet.GetValueOrDefault(walletId);
        return new WalletReservationDto(
            walletId.Value,
            currencyId.Value,
            balance,
            reserved,
            ReservationCoverage.Free(balance, reserved),
            ReservationCoverage.WalletDeficit(balance, reserved));
    }

    private async Task<Dictionary<WalletId, decimal>> GetReservedAsync(CancellationToken cancellationToken) =>
        (await repository.GetReservedByWalletAsync(cancellationToken)).ToDictionary(r => r.WalletId, r => r.Reserved);

    private async Task<Dictionary<WalletId, decimal>> GetWalletDeficitsAsync(CancellationToken cancellationToken)
    {
        var reserved = await GetReservedAsync(cancellationToken);
        if (reserved.Count == 0)
        {
            return [];
        }

        var wallets = await walletTotalsSource.GetAllAsync(cancellationToken);
        return wallets
            .Where(w => reserved.ContainsKey(w.WalletId))
            .ToDictionary(w => w.WalletId, w => ReservationCoverage.WalletDeficit(w.CurrentBalance, reserved[w.WalletId]));
    }

    /// <summary>Sum of the spendings that currently count (ADR-0010 §4).</summary>
    public static decimal CountedSpent(Fund fund, PaymentFacts facts) =>
        facts.CountedTotal(fund.Spendings.Select(s => s.OperationId), fund.CurrencyId);

    private static FundDto ToDto(Fund fund, IReadOnlyDictionary<WalletId, decimal> walletDeficits, PaymentFacts facts)
    {
        var allocations = fund.Allocations
            .Where(a => a.Amount != 0m)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new FundAllocationDto(
                a.WalletId.Value,
                a.Amount,
                fund.IsActive ? ReservationCoverage.AllocationDeficit(a.Amount, walletDeficits.GetValueOrDefault(a.WalletId)) : 0m))
            .ToList();

        var spendings = fund.Spendings
            .Select(s =>
            {
                var fact = facts.Find(s.OperationId);
                return (s.CreatedAt, Dto: new FundSpendingDto(
                    s.OperationId.Value,
                    (fact?.WalletId ?? s.WalletId).Value,
                    fact?.Amount ?? s.Amount,
                    // The operation may have moved to a wallet of another currency (then isCounted = false): its amount
                    // is shown in its own currency, not labelled with the fund currency.
                    (fact?.CurrencyId ?? fund.CurrencyId).Value,
                    fact?.OperationDate ?? s.SpendingDate,
                    facts.IsCounted(s.OperationId, fund.CurrencyId)));
            })
            .OrderBy(x => x.Dto.SpendingDate).ThenBy(x => x.CreatedAt)
            .Select(x => x.Dto)
            .ToList();

        var reserved = fund.Reserved.Amount;
        var spent = CountedSpent(fund, facts);
        var remaining = fund.Remaining(spent);
        return new FundDto(
            fund.Id.Value,
            fund.Name,
            fund.CurrencyId.Value,
            fund.TargetAmount,
            reserved,
            spent,
            Math.Min(1m, (spent + reserved) / fund.TargetAmount),
            remaining,
            Math.Max(remaining - reserved, 0m),
            allocations.Sum(a => a.DeficitAmount),
            fund.IsReached(spent),
            fund.CreditorName,
            fund.StartDate,
            fund.LinkedLoanId,
            fund.Status,
            fund.HasAllocationHistory,
            fund.HasSpendings,
            allocations,
            spendings,
            fund.CreatedAt,
            fund.UpdatedAt,
            fund.ClosedAt);
    }
}

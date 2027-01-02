using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// The single implementation of the reserve coverage read port (#174 R3): Funds.Application.IFundReservationsLookup and,
/// through it, Operations.Application.IAccountReservedAmountSource (ADR-0012 М10, К2 = Б; ADR-0013 §3). Both answers come
/// from the single coverage calculator of ADR-0032 §3 (<see cref="ReservationCoverage.ForWallet"/> through
/// <see cref="ReserveCoverageReader"/>, #158): one positions query, no SQL of its own. Registered once; both interfaces
/// resolve to the same scoped instance (FundsModuleExtensions).
/// </summary>
public sealed class FundReserveCoverageSource(ReserveCoverageReader reader) : IFundReservationsLookup
{
    /// <summary>Reserves per account after the coverage, in the account currency — for Reporting.</summary>
    public async Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(
        IReadOnlyList<WalletAccountsTotalInfo> wallets, CancellationToken cancellationToken) =>
        await ReservedAsync(wallets, await reader.ListPositionsAsync(null, cancellationToken), cancellationToken);

    /// <summary>#160: the same over the positions the caller already read (<see cref="FundReserveView.Positions"/>).</summary>
    public Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(
        IReadOnlyList<WalletAccountsTotalInfo> wallets, IReadOnlyList<FundReserveView> funds, CancellationToken cancellationToken) =>
        ReservedAsync(
            wallets,
            funds.SelectMany(f => f.Positions
                    .Where(p => p.Amount != 0m)
                    .Select(p => new ReservePosition(p.AllocationId, f.FundId, p.WalletId, p.AccountId, p.CurrencyId, p.Amount)))
                .ToList(),
            cancellationToken);

    private async Task<IReadOnlyList<AccountReservation>> ReservedAsync(
        IReadOnlyList<WalletAccountsTotalInfo> wallets, IReadOnlyList<ReservePosition> positions, CancellationToken cancellationToken)
    {
        if (positions.Count == 0)
        {
            return [];
        }

        var coverage = await reader.ComputeAsync(wallets, positions, cancellationToken);
        var result = new List<AccountReservation>();
        foreach (var wallet in wallets)
        {
            if (!coverage.TryGetValue(wallet.WalletId, out var walletCoverage))
            {
                continue;
            }

            // #160: the pairs without a rate go once per wallet, on its primary account (the one that carries the uncovered rest of
            // the general positions), otherwise on its first account — so a consumer never shows such a reserve as zero.
            var carrier = walletCoverage.MissingRates.Count == 0
                ? (AccountId?)null
                : (wallet.Accounts.FirstOrDefault(a => a.CurrencyId == wallet.DisplayCurrencyId && !a.IsArchived) ?? wallet.Accounts.FirstOrDefault())?.AccountId;
            foreach (var account in walletCoverage.Accounts)
            {
                var missing = account.AccountId == carrier ? walletCoverage.MissingRates : [];
                if (account.Reserved == 0m && account.FreeIsProven && missing.Count == 0)
                {
                    continue;
                }

                result.Add(new AccountReservation(wallet.WalletId, account.AccountId, account.CurrencyId, account.Reserved, account.FreeIsProven)
                {
                    MissingRates = missing,
                });
            }
        }

        return result;
    }

    /// <summary>Free funds per given account after the coverage — the expense spill takes only free funds (Operations).</summary>
    public async Task<AccountFreeFunds> GetFreeAsync(
        WalletId walletId, IReadOnlyList<ReserveCoverageAccount> accounts, CancellationToken cancellationToken)
    {
        var coverage = await reader.ComputeAsync(
            walletId, accounts.Select(a => new CoverageAccount(a.AccountId, a.CurrencyId, a.Balance, a.IsActive)).ToList(), cancellationToken);
        return new AccountFreeFunds(
            coverage.Accounts.ToDictionary(a => a.AccountId, a => a.Free),
            coverage.Accounts.Where(a => !a.FreeIsProven).Select(a => a.AccountId).ToHashSet());
    }
}

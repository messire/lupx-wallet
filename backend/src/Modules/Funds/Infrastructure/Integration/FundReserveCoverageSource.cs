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
        IReadOnlyList<WalletAccountsTotalInfo> wallets, CancellationToken cancellationToken)
    {
        var positions = await reader.ListPositionsAsync(null, cancellationToken);
        if (positions.Count == 0)
        {
            return [];
        }

        var coverage = await reader.ComputeAsync(wallets, positions, cancellationToken);
        return coverage.Values
            .SelectMany(w => w.Accounts
                .Where(a => a.Reserved != 0m || !a.FreeIsProven)
                .Select(a => new AccountReservation(w.WalletId, a.AccountId, a.CurrencyId, a.Reserved, a.FreeIsProven)))
            .ToList();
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

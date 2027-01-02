using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>What a reserve increases: an addressed position (AccountId) or a general one of the whole wallet, in CurrencyId.</summary>
public sealed record ReserveTarget(WalletId WalletId, AccountId? AccountId, CurrencyId CurrencyId);

/// <summary>
/// ADR-0032 §3 (#158; replaces the per-account check of ADR-0010 §4, B7 / ADR-0012 М3, М10): a new or increased position must
/// not create or increase a deficit on any level — an account (its addressed positions) or the wallet (the general ones,
/// carried by the primary account). The coverage is computed by the single calculator (<see cref="ReservationCoverage.ForWallet"/>)
/// before and after the increase, over the balances and positions read again here: the caller holds the wallet lock
/// (IFundsUnitOfWork.AcquireWalletLockAsync), so two reserves of the wallet cannot spend the same free funds. The general
/// positions may be redistributed. A missing rate the coverage needs refuses the increase (the availability is not proven).
/// </summary>
public sealed class ReservationPolicy(ReserveCoverageReader coverageReader, IWalletTotalsSource walletTotalsSource)
{
    public async Task ReserveAsync(
        Fund fund,
        ReserveTarget target,
        decimal amount,
        CancellationToken cancellationToken,
        FundReserveReason reason = FundReserveReason.Manual)
    {
        fund.EnsureCanReserve(amount);

        // Read again under the wallet lock: balances, archive flags, the primary account and the positions.
        var wallet = (await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken)).FirstOrDefault(w => w.WalletId == target.WalletId)
            ?? throw new FundWalletNotFoundException();
        if (wallet.IsArchived)
        {
            throw new FundWalletArchivedException();
        }

        if (target.AccountId is { } accountId)
        {
            var account = wallet.Accounts.FirstOrDefault(a => a.AccountId == accountId) ?? throw new FundAccountNotInWalletException();
            if (account.IsArchived)
            {
                throw new FundAccountArchivedException();
            }
        }

        var positions = await coverageReader.ListPositionsAsync(target.WalletId, cancellationToken);
        var increased = WithIncrease(positions, fund.Id, target, amount);
        var (was, after) = await coverageReader.ComputeBeforeAfterAsync(
            wallet, positions, [.. positions.Where(p => p.Id != increased.Id), increased], target.CurrencyId, cancellationToken);

        if (!after.IsProven)
        {
            throw new FundReserveRateMissingException(
                after.MissingRates.Select(m => (m.FromCurrencyId.Value, m.ToCurrencyId.Value, m.Amount)).ToList());
        }

        var grows = after.GeneralDeficit > was.GeneralDeficit
                    || after.Accounts.Any(a => a.Deficit > (was.Account(a.AccountId)?.Deficit ?? 0m));
        if (grows)
        {
            var active = wallet.Accounts.Where(a => !a.IsArchived).Select(a => a.AccountId).ToHashSet();
            throw new FundInsufficientFreeFundsException(
                ReservationCoverage.Available(was, target.AccountId, target.CurrencyId, active));
        }

        fund.Reserve(target.WalletId, target.AccountId, target.CurrencyId, amount, reason);
    }

    /// <summary>The position of this fund, wallet, scope and currency after the increase (a new one when there is none).</summary>
    private static ReservePosition WithIncrease(IReadOnlyList<ReservePosition> positions, FundId fundId, ReserveTarget target, decimal amount)
    {
        var existing = positions.FirstOrDefault(p =>
            p.FundId == fundId && p.AccountId == target.AccountId && p.CurrencyId == target.CurrencyId);
        return existing is null
            ? new ReservePosition(Guid.NewGuid(), fundId, target.WalletId, target.AccountId, target.CurrencyId, amount)
            : existing with { Amount = existing.Amount + amount };
    }
}

/// <summary>
/// Resolves the account of a reserve or release request (issue #46, Р3: the account is required — the deprecated
/// "the only account of the wallet" form of ADR-0013 §10 is removed).
/// </summary>
public sealed class FundAccountResolver(IWalletBalanceGateway walletBalanceGateway)
{
    public async Task<AccountBalanceInfo> ResolveAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken) ?? throw new FundAccountNotFoundException();

    /// <summary>
    /// The account read again after the wallet lock was taken (its balance may have changed meanwhile). The gateway reads
    /// the database, not a copy tracked by <see cref="ResolveAsync"/> (review W3 C1).
    /// </summary>
    public async Task<AccountBalanceInfo> ReloadAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken) ?? throw new FundAccountNotFoundException();
}

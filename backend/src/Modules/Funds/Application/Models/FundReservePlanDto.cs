using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Reserve plan of a fund (ADR-0017 §14, schema FundReservePlan). Amount is in the account currency
/// (<see cref="CurrencyId"/>); <see cref="WalletId"/> — the account's wallet, null if the account was deleted.
/// </summary>
public sealed record FundReservePlanDto(
    Guid Id,
    Guid FundId,
    Guid AccountId,
    Guid? WalletId,
    decimal Amount,
    Guid CurrencyId,
    FundReservePlanFrequency Frequency,
    DateOnly StartDate,
    DateOnly? EndDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Builds <see cref="FundReservePlanDto"/>: the wallet of each account is read once for all plans (IWalletDirectory).</summary>
public sealed class FundReservePlanViewBuilder(IWalletDirectory walletDirectory)
{
    public async Task<IReadOnlyList<FundReservePlanDto>> BuildAsync(
        IReadOnlyCollection<FundReservePlan> plans, CancellationToken cancellationToken)
    {
        if (plans.Count == 0)
        {
            return [];
        }

        var wallets = await WalletsByAccountAsync(walletDirectory, cancellationToken);
        return plans.Select(p => Build(p, wallets.TryGetValue(p.AccountId, out var walletId) ? walletId : null)).ToList();
    }

    public static FundReservePlanDto Build(FundReservePlan plan, WalletId? walletId) => new(
        plan.Id.Value,
        plan.FundId.Value,
        plan.AccountId.Value,
        walletId?.Value,
        plan.Amount,
        plan.CurrencyId.Value,
        plan.Frequency,
        plan.StartDate,
        plan.EndDate,
        plan.CreatedAt,
        plan.UpdatedAt);

    /// <summary>Wallet of every account (archived included); a deleted account is absent.</summary>
    public static async Task<IReadOnlyDictionary<AccountId, WalletId>> WalletsByAccountAsync(
        IWalletDirectory walletDirectory, CancellationToken cancellationToken) =>
        (await walletDirectory.GetAllAccountsAsync(cancellationToken)).ToDictionary(a => a.AccountId, a => a.WalletId);
}

using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Reporting.Application;

/// <summary>A wallet excluded from a summary (ADR-0004 §9): user decision, happy path (not 409,
/// not a 1:1 rate) — the wallet is skipped and the reason is returned to the client. Since stage 2
/// (ADR-0012) — a wallet none of whose accounts entered the summary; details are in <see cref="ExcludedAccountDto"/>.</summary>
public sealed record ExcludedWalletDto(Guid WalletId, string Reason);

/// <summary>
/// An account left out of a summary because its currency has no rate to the summary currency
/// (docs/api/openapi.yaml, ExcludedAccount; ADR-0012, ADR-0013 §4). The reason carries the currency
/// code (and the date for a historical total).
/// </summary>
public sealed record ExcludedAccountDto(Guid WalletId, Guid AccountId, Guid CurrencyId, string Reason);

/// <summary>Collects excluded accounts and derives the compatibility list of fully excluded wallets.</summary>
public sealed class AccountExclusions
{
    private readonly List<ExcludedAccountDto> _accounts = [];

    public IReadOnlyList<ExcludedAccountDto> Accounts => _accounts;

    public void Add(WalletId walletId, AccountTotalInfo account, string reason) =>
        Add(walletId, account.AccountId, account.CurrencyId, reason);

    public void Add(WalletId walletId, AccountId accountId, CurrencyId currencyId, string reason) =>
        _accounts.Add(new ExcludedAccountDto(walletId.Value, accountId.Value, currencyId.Value, reason));

    public bool Contains(AccountId accountId) => _accounts.Any(a => a.AccountId == accountId.Value);

    /// <summary>
    /// Wallets (of the given ones) none of whose accounts entered the summary. The reason is the
    /// account's reason — for a migrated single-account wallet exactly the pre-stage-2 text; several
    /// different reasons are joined.
    /// </summary>
    public IReadOnlyList<ExcludedWalletDto> FullyExcludedWallets(IEnumerable<WalletAccountsTotalInfo> wallets)
    {
        var result = new List<ExcludedWalletDto>();
        foreach (var wallet in wallets)
        {
            var excluded = _accounts.Where(a => a.WalletId == wallet.WalletId.Value).ToList();
            if (wallet.Accounts.Count == 0 || excluded.Count < wallet.Accounts.Count)
            {
                continue;
            }

            result.Add(new ExcludedWalletDto(wallet.WalletId.Value, string.Join(" ", excluded.Select(a => a.Reason).Distinct())));
        }

        return result;
    }
}

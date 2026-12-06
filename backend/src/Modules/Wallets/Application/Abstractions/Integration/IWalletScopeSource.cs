using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Read-only port published by Wallets for Reporting (ADR-0017 §3, §8; ADR-0001 §2, way c): every wallet with its
/// accounts and what the scope of the financial plan needs — "included in the total", archiving, the primary wallet and
/// its display currency (the default currency of the plan), the initial balance and accounting start date of each account
/// (the balance bridge). Archived wallets and accounts are included; the consumer decides by the flags (К8, Q16).
/// </summary>
public interface IWalletScopeSource
{
    /// <summary>All wallets ordered as GET /wallets (DisplayOrder, then creation), accounts in creation order. One query.</summary>
    Task<IReadOnlyList<WalletScopeView>> GetWalletsWithAccountsAsync(CancellationToken cancellationToken);
}

public sealed record WalletScopeView(
    WalletId WalletId,
    string Name,
    CurrencyId DisplayCurrencyId,
    bool IncludeInTotal,
    bool IsPrimary,
    bool IsArchived,
    IReadOnlyList<AccountScopeView> Accounts);

/// <param name="InitialBalance">In <paramref name="CurrencyId"/> (the account currency), as of the end of <paramref name="AccountingStartDate"/>.</param>
/// <param name="CurrentBalance">In <paramref name="CurrencyId"/>.</param>
/// <param name="IsArchived">The account itself is archived (К8); the wallet's flag is on <see cref="WalletScopeView"/>.</param>
public sealed record AccountScopeView(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal InitialBalance,
    decimal CurrentBalance,
    DateOnly AccountingStartDate,
    bool IsArchived);

/// <summary>Helpers over the result of <see cref="IWalletScopeSource"/>.</summary>
public static class WalletScopeViewExtensions
{
    /// <summary>The primary wallet (at most one, ADR-0002); null when there is none.</summary>
    public static WalletScopeView? Primary(this IEnumerable<WalletScopeView> wallets) => wallets.FirstOrDefault(w => w.IsPrimary);
}

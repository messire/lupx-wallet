using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Narrow contract published by Wallets for Operations (ADR-0001) and BalanceHistory
/// (ADR-0003) — synchronous balance read/write. Operations needs the write effect for
/// create/update/delete/transfer commands; BalanceHistory only reads InitialBalance and
/// AccountingStartDate for cascading recalculation (ADR-0003). Shares WalletsDbContext /
/// SaveChangesAsync, so it participates in the command's ambient TransactionScope.
/// </summary>
public interface IWalletBalanceGateway
{
    Task<WalletBalanceInfo?> GetAsync(WalletId id, CancellationToken cancellationToken);

    /// <summary>Applies a signed delta (positive or negative) to CurrentBalance.</summary>
    Task ApplyDeltaAsync(WalletId id, Money delta, CancellationToken cancellationToken);

    // ---- Accounts (ADR-0012 §1, ADR-0013 §3). Stage 2 replaces the wallet-level members above;
    // they are kept until all consumers move to accounts (W1) and then removed. ----

    /// <summary>One account, archived included; null if not found.</summary>
    Task<AccountBalanceInfo?> GetAccountAsync(AccountId id, CancellationToken cancellationToken);

    /// <summary>All accounts of a wallet, archived included, in creation order; empty if the wallet is not found.</summary>
    Task<IReadOnlyList<AccountBalanceInfo>> GetAccountsAsync(WalletId walletId, CancellationToken cancellationToken);

    /// <summary>
    /// The wallet's account in <paramref name="currencyId"/>; creates it when missing (ADR-0012 М9, М15;
    /// К1, К7, question 8: initial balance 0, accounting start date = the wallet's). An archived account of
    /// that currency is returned from the archive automatically (К10 = Б; raises AccountUnarchived) — call it
    /// only for a NEW operation or transfer, not when re-applying effects of an existing one.
    /// The currency must be active. Saves through the shared unit of work (ambient transaction).
    /// </summary>
    Task<AccountBalanceInfo> EnsureAccountAsync(WalletId walletId, CurrencyId currencyId, CancellationToken cancellationToken);

    /// <summary>Applies a signed delta to the account's CurrentBalance; the delta currency must equal the account currency.</summary>
    Task ApplyAccountDeltaAsync(AccountId id, Money delta, CancellationToken cancellationToken);
}

/// <param name="IsArchived">The account itself is archived (К8).</param>
/// <param name="IsWalletArchived">The owning wallet is archived.</param>
public sealed record AccountBalanceInfo(
    AccountId Id,
    WalletId WalletId,
    CurrencyId CurrencyId,
    Money InitialBalance,
    Money CurrentBalance,
    DateOnly AccountingStartDate,
    bool IsArchived,
    bool IsWalletArchived);

public sealed record WalletBalanceInfo(
    WalletId Id,
    CurrencyId CurrencyId,
    Money InitialBalance,
    Money CurrentBalance,
    DateOnly AccountingStartDate,
    bool IsArchived);

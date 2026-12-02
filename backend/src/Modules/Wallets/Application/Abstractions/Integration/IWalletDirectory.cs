using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Read-only contract published by Wallets for BalanceHistory (ADR-0003) — enumerates all
/// accounts that need daily balance snapshots (scheduled job and gap backfill, ADR-0003).
/// Archived wallets are included — archiving does not remove balance history (ADR-0002).
/// </summary>
public interface IWalletDirectory
{
    /// <summary>
    /// All accounts of all wallets, archived ones included (ADR-0012: snapshots are kept per account,
    /// ADR-0013 §3).
    /// </summary>
    Task<IReadOnlyList<WalletAccountRef>> GetAllAccountsAsync(CancellationToken cancellationToken);
}

public sealed record WalletAccountRef(WalletId WalletId, AccountId AccountId);

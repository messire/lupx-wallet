using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Read-only contract published by Wallets for Reporting (Total Amount, UC-19/UC-21).
/// Top-down direction — Reporting.Application references Wallets.Application directly
/// (Reporting is the topmost module, no cycles), so this is the owner-declared port of ADR-0001, §2, way c (port
/// owned by the data owner, not the consumer).
/// </summary>
public interface IWalletTotalsSource
{
    /// <summary>
    /// All wallets, including archived (Q16: IncludeInTotal is independent of IsArchived —
    /// the consumer decides inclusion by IncludeInTotal, not archive status).
    /// </summary>
    Task<IReadOnlyList<WalletTotalInfo>> GetAllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// All wallets with their accounts (archived wallets and accounts included, К8: archived
    /// accounts still count). Stage 2 replacement of <see cref="GetAllAsync"/> (ADR-0013 §3).
    /// </summary>
    Task<IReadOnlyList<WalletAccountsTotalInfo>> GetAllWithAccountsAsync(CancellationToken cancellationToken);
}

public sealed record WalletAccountsTotalInfo(
    WalletId WalletId,
    CurrencyId DisplayCurrencyId,
    bool IncludeInTotal,
    bool IsPrimary,
    bool IsArchived,
    IReadOnlyList<AccountTotalInfo> Accounts);

public sealed record AccountTotalInfo(AccountId AccountId, CurrencyId CurrencyId, decimal CurrentBalance, bool IsArchived);

public sealed record WalletTotalInfo(
    WalletId WalletId,
    CurrencyId CurrencyId,
    decimal CurrentBalance,
    bool IncludeInTotal,
    bool IsPrimary);

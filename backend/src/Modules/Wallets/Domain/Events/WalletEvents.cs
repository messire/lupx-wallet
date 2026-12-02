using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Domain;

/// <summary>Domain events of the Wallet aggregate (ddd-model.md, §6, "Wallets").</summary>
public sealed record WalletCreated(WalletId WalletId) : DomainEvent;

public sealed record WalletUpdated(WalletId WalletId) : DomainEvent;

public sealed record WalletArchived(WalletId WalletId) : DomainEvent;

public sealed record WalletDeleted(WalletId WalletId) : DomainEvent;

public sealed record PrimaryWalletChanged(WalletId NewPrimaryWalletId, WalletId? PreviousPrimaryWalletId) : DomainEvent;

public sealed record WalletCurrencyChanged(WalletId WalletId, CurrencyId OldCurrencyId, CurrencyId NewCurrencyId) : DomainEvent;

/// <summary>Balance changed by applying a delta (ADR-0001); the source operation is not
/// included — BalanceHistory recalculates from Operation records, not from this event.
/// Stage 2 (ADR-0013 §1): AccountId — the account whose balance changed; null only until W1 fills it.</summary>
public sealed record WalletBalanceChanged(WalletId WalletId, Money Delta, AccountId? AccountId = null) : DomainEvent;

// ---- Stage 2: accounts (ADR-0012 §1, ADR-0013 §1). Declared in W0 so that subscribers (BalanceHistory,
// ExchangeRates, Audit) can be written in parallel in W1; raised by the Wallet aggregate from W1 on. ----

/// <summary>An account was added — explicitly, by an operation (К1, question 8) or by a transfer (К7).</summary>
public sealed record AccountAdded(
    WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, Money InitialBalance, DateOnly AccountingStartDate,
    bool IsAutomatic) : DomainEvent;

/// <summary>An account without history was deleted together with its snapshots and corrections (М16, К8).</summary>
public sealed record AccountRemoved(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId) : DomainEvent;

/// <summary>An account with history was archived (М16, К8).</summary>
public sealed record AccountArchived(WalletId WalletId, AccountId AccountId) : DomainEvent;

/// <summary>The wallet display currency changed (М4, М14, К6).</summary>
public sealed record WalletDisplayCurrencyChanged(WalletId WalletId, CurrencyId OldCurrencyId, CurrencyId NewCurrencyId) : DomainEvent;

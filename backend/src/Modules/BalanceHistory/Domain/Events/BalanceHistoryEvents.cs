using LupexWallet.SharedKernel;

namespace LupexWallet.BalanceHistory.Domain;

/// <summary>
/// BalanceSnapshot aggregate events (ddd-model.md, §6, BalanceHistory command table).
/// Subscriber — Audit: one record per created/updated/deleted snapshot.
/// BalanceSnapshotDeleted (ADR-0002, §2) is raised when snapshots are removed together with
/// their wallet or account (or rebuilt on a currency change) and carries the value before removal.
/// Stage 2 (ADR-0013 §8): AccountId — the account of the snapshot (always set by BalanceSnapshot; optional
/// in the signature only so that events built by older code and tests keep compiling); WalletId stays the
/// audit history owner (entity id), so audit links by wallet keep working.
/// </summary>
public sealed record BalanceSnapshotCreated(WalletId WalletId, DateOnly SnapshotDate, Money Balance, AccountId? AccountId = null) : DomainEvent;
public sealed record BalanceSnapshotUpdated(WalletId WalletId, DateOnly SnapshotDate, Money OldBalance, Money NewBalance, AccountId? AccountId = null) : DomainEvent;
public sealed record BalanceSnapshotDeleted(WalletId WalletId, DateOnly SnapshotDate, Money Balance, AccountId? AccountId = null) : DomainEvent;

using LupexWallet.SharedKernel;

namespace LupexWallet.BalanceHistory.Domain;

/// <summary>
/// BalanceSnapshot aggregate (ddd-model.md, §2.6) — the balance of one account at the end of a
/// day. Stage 2 (ADR-0012 М13, ADR-0013 §8): identified by the pair (AccountId, SnapshotDate),
/// not a separate surrogate Id ("no more than one record per account and date"); WalletId stays
/// as a denormalized column (listing by wallet, audit entity id, removal together with the
/// wallet). Unlike the other aggregates in the project it therefore does not inherit
/// AggregateRoot&lt;TId&gt; (built for a single Guid-wrapper Id) — it implements
/// IHasDomainEvents directly.
/// </summary>
public sealed class BalanceSnapshot : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];
    private decimal _balanceAmount;

    public AccountId AccountId { get; private set; }
    public WalletId WalletId { get; private set; }
    public DateOnly SnapshotDate { get; private set; }
    public CurrencyId CurrencyId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public Money Balance => new(_balanceAmount, CurrencyId);

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    private BalanceSnapshot()
    {
        // Только для EF Core.
    }

    /// <param name="balance">The account balance, in the account currency.</param>
    public static BalanceSnapshot Create(WalletId walletId, AccountId accountId, DateOnly snapshotDate, Money balance)
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = new BalanceSnapshot
        {
            AccountId = accountId,
            WalletId = walletId,
            SnapshotDate = snapshotDate,
            CurrencyId = balance.CurrencyId,
            _balanceAmount = balance.Amount,
            CreatedAt = now,
            UpdatedAt = now,
        };

        snapshot.Raise(new BalanceSnapshotCreated(walletId, snapshotDate, balance, accountId));
        return snapshot;
    }

    /// <summary>
    /// Recalculates the snapshot value (cascading recalculation, ADR-0003, or the scheduled/
    /// backfill job, ADR-0003) — the caller (BalanceRecalculationService) does not call this
    /// method when the new value matches the current one, to avoid extra audit entries when
    /// nothing actually changed.
    /// </summary>
    public void UpdateBalance(Money newBalance)
    {
        if (newBalance.CurrencyId != CurrencyId)
        {
            throw new InvalidOperationException(
                $"Нельзя изменить валюту существующего слепка баланса ({CurrencyId} → {newBalance.CurrencyId}).");
        }

        var oldBalance = Balance;
        _balanceAmount = newBalance.Amount;
        UpdatedAt = DateTimeOffset.UtcNow;

        Raise(new BalanceSnapshotUpdated(WalletId, SnapshotDate, oldBalance, newBalance, AccountId));
    }

    /// <summary>
    /// Raises <see cref="BalanceSnapshotDeleted"/> with the balance before removal (ADR-0002, §2).
    /// The caller removes the snapshot from the repository (wallet or account deletion, currency change).
    /// </summary>
    public void MarkAsDeleted() => Raise(new BalanceSnapshotDeleted(WalletId, SnapshotDate, Balance, AccountId));

    private void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

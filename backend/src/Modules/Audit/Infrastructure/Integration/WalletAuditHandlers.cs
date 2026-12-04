using System.Globalization;
using LupexWallet.Audit.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to Wallets domain events (ADR-0006, following ADR-0003) — live in
/// Infrastructure (reference DomainEventNotification&lt;T&gt; and Wallets.Domain, which the
/// Application layer must not reference, high-level-architecture.md, §2). Registered manually
/// in AuditModuleExtensions.
/// </summary>
public sealed class WalletCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletCreated>>
{
    public Task Handle(DomainEventNotification<WalletCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "Created", cancellationToken);
}

public sealed class WalletUpdatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletUpdated>>
{
    public Task Handle(DomainEventNotification<WalletUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "Updated", cancellationToken);
}

public sealed class WalletArchivedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletArchived>>
{
    public Task Handle(DomainEventNotification<WalletArchived> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "Archived", cancellationToken);
}

public sealed class WalletDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletDeleted>>
{
    public Task Handle(DomainEventNotification<WalletDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "Deleted", cancellationToken);
}

public sealed class PrimaryWalletChangedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<PrimaryWalletChanged>>
{
    public Task Handle(DomainEventNotification<PrimaryWalletChanged> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, "Wallet", notification.DomainEvent.NewPrimaryWalletId.Value, "PrimaryChanged", cancellationToken);
}

/// <summary>
/// Dead since issue #46 (ADR-0014 §7): Wallet.ChangeCurrency is removed, nothing raises WalletCurrencyChanged.
/// Kept only because its registration lives in AuditModuleExtensions (stream S1 removes it); the class is deleted
/// together with the event type in the S6 cleanup. Existing "CurrencyChanged" audit rows stay as they are (ADR-0006).
/// </summary>
[Obsolete("ADR-0014 §7: WalletCurrencyChanged is no longer raised. Removed in issue #46 (S6).")]
public sealed class WalletCurrencyChangedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletCurrencyChanged>>
{
    public Task Handle(DomainEventNotification<WalletCurrencyChanged> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "CurrencyChanged", cancellationToken);
}

/// <summary>
/// Covered by "ALL domain events" of the Wallets module and ddd-model.md §5
/// ("any mutating action ... must produce an AuditEntry") — the effect on a balance
/// (Operations → IWalletBalanceGateway, ADR-0001) is itself a mutation of the wallet record,
/// separate from OperationCreated (a different aggregate). Stage 2 (ADR-0013 §1): balances live in the
/// child Account rows, which the aggregate diff (Wallet row only) does not see — the entry is enriched
/// with the account and the delta from the event: <c>Account[&lt;accountId&gt;].BalanceDelta</c>.
/// </summary>
public sealed class WalletBalanceChangedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletBalanceChanged>>
{
    public Task Handle(DomainEventNotification<WalletBalanceChanged> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var accountId = (e.AccountId ?? AccountId.OfMigratedWallet(e.WalletId)).Value;
        var changes = new List<AuditFieldChange>
        {
            new($"Account[{accountId}].BalanceDelta", null, WalletAuditFormat.Money(e.Delta)),
        };

        return recorder.RecordAsync("Wallet", e.WalletId.Value, "BalanceChanged", changes, cancellationToken);
    }
}

// ---- Stage 2: accounts (ADR-0012 §1, ADR-0013 §1, §9; К8, К10). Account rows are children of the Wallet
// aggregate, so the entries are written under entity type "Wallet" with explicit fields from the event
// (the change-tracker diff covers the Wallet row only). ----

public sealed class AccountAddedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<AccountAdded>>
{
    public Task Handle(DomainEventNotification<AccountAdded> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var prefix = $"Account[{e.AccountId.Value}]";
        var changes = new List<AuditFieldChange>
        {
            new($"{prefix}.CurrencyId", null, e.CurrencyId.Value.ToString()),
            new($"{prefix}.InitialBalance", null, WalletAuditFormat.Money(e.InitialBalance)),
            new($"{prefix}.AccountingStartDate", null, e.AccountingStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new($"{prefix}.IsAutomatic", null, e.IsAutomatic ? "true" : "false"),
        };

        return recorder.RecordAsync("Wallet", e.WalletId.Value, "AccountAdded", changes, cancellationToken);
    }
}

public sealed class AccountRemovedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<AccountRemoved>>
{
    public Task Handle(DomainEventNotification<AccountRemoved> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = new List<AuditFieldChange>
        {
            new($"Account[{e.AccountId.Value}].CurrencyId", e.CurrencyId.Value.ToString(), null),
        };

        return recorder.RecordAsync("Wallet", e.WalletId.Value, "AccountRemoved", changes, cancellationToken);
    }
}

public sealed class AccountArchivedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<AccountArchived>>
{
    public Task Handle(DomainEventNotification<AccountArchived> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = new List<AuditFieldChange> { new($"Account[{e.AccountId.Value}].IsArchived", "false", "true") };

        return recorder.RecordAsync("Wallet", e.WalletId.Value, "AccountArchived", changes, cancellationToken);
    }
}

/// <summary>К10 = Б: an archived account returned from the archive by a new operation or transfer in its currency.</summary>
public sealed class AccountUnarchivedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<AccountUnarchived>>
{
    public Task Handle(DomainEventNotification<AccountUnarchived> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = new List<AuditFieldChange> { new($"Account[{e.AccountId.Value}].IsArchived", "true", "false") };

        return recorder.RecordAsync("Wallet", e.WalletId.Value, "AccountUnarchived", changes, cancellationToken);
    }
}

/// <summary>The diff of the Wallet row carries DisplayCurrencyId old/new (ADR-0006).</summary>
public sealed class WalletDisplayCurrencyChangedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<WalletDisplayCurrencyChanged>>
{
    public Task Handle(DomainEventNotification<WalletDisplayCurrencyChanged> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, "Wallet", notification.DomainEvent.WalletId.Value, "DisplayCurrencyChanged", cancellationToken);
}

internal static class WalletAuditFormat
{
    public static string Money(Money money) =>
        $"{money.Amount.ToString(CultureInfo.InvariantCulture)} {money.CurrencyId.Value}";
}

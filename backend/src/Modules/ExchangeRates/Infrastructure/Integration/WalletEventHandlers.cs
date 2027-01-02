using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.ExchangeRates.Infrastructure;

/// <summary>
/// Reacts to WalletCreated (ADR-0004 §9): the new wallet's accounting start date can precede the
/// earliest one known so far, which moves the left edge of the rate history. Signals only — the
/// background pass computes what is missing; delivery happens after the publisher's transaction commits.
/// </summary>
public sealed class WalletCreatedHandler(IExchangeRateRefreshSignal refreshSignal)
    : INotificationHandler<DomainEventNotification<WalletCreated>>
{
    public Task Handle(DomainEventNotification<WalletCreated> notification, CancellationToken cancellationToken)
    {
        refreshSignal.RequestRefresh();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Reacts to AccountAdded (stage 2, ADR-0013 §3): a new account currency joins the wallet currency set and its
/// accounting start date can move the left edge of the history. Signals only.
/// </summary>
public sealed class AccountAddedHandler(IExchangeRateRefreshSignal refreshSignal)
    : INotificationHandler<DomainEventNotification<AccountAdded>>
{
    public Task Handle(DomainEventNotification<AccountAdded> notification, CancellationToken cancellationToken)
    {
        refreshSignal.RequestRefresh();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Reacts to WalletDisplayCurrencyChanged (stage 2): for the primary wallet this is the primary currency
/// (question 10, A), so rates and history to it must be loaded; for another wallet the pass finds little to do.
/// The primary currency memoised in this scope is forgotten (ExchangeRateRequestCache, issue #174 R1).
/// </summary>
public sealed class WalletDisplayCurrencyChangedHandler(IExchangeRateRefreshSignal refreshSignal, ExchangeRateRequestCache cache)
    : INotificationHandler<DomainEventNotification<WalletDisplayCurrencyChanged>>
{
    public Task Handle(DomainEventNotification<WalletDisplayCurrencyChanged> notification, CancellationToken cancellationToken)
    {
        cache.Invalidate();
        refreshSignal.RequestRefresh();
        return Task.CompletedTask;
    }
}

using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Application;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// Subscribers to Wallets events (ADR-0001 §2 way e): a plan's default wallet must exist, so a deleted wallet is
/// unlinked from its plans (audited as PlannedTransaction/Updated). Archiving keeps the link. Stage 2 (ADR-0012
/// «Последствия»): the wallet may be of any currency — execution records the operation in the plan currency on the
/// wallet's account of that currency — so a currency change of the wallet no longer unlinks it. Registered in
/// AddPlanningModule.
/// </summary>
public sealed class PlanningWalletDeletedHandler(IPlannedTransactionRepository repository, IPlanningUnitOfWork unitOfWork)
    : INotificationHandler<DomainEventNotification<WalletDeleted>>
{
    public async Task Handle(DomainEventNotification<WalletDeleted> notification, CancellationToken cancellationToken)
    {
        var plans = await repository.ListByWalletAsync(notification.DomainEvent.WalletId, cancellationToken);
        if (plans.Count == 0)
        {
            return;
        }

        foreach (var plan in plans)
        {
            plan.UnlinkWallet();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

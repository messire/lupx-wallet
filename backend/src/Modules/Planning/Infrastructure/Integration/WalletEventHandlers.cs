using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;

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

/// <summary>
/// Subscriber to Debts events (ADR-0020 §2, R1b): a deleted loan (possible only without payments) is unlinked from its plans
/// — the plans become independent flows (audited as PlannedTransaction/LoanLinkChanged).
/// </summary>
public sealed class PlanningLoanDeletedHandler(PlanningDbContext dbContext)
    : INotificationHandler<DomainEventNotification<LupexWallet.Debts.Domain.LoanDeleted>>
{
    public async Task Handle(DomainEventNotification<LupexWallet.Debts.Domain.LoanDeleted> notification, CancellationToken cancellationToken)
    {
        LupexWallet.SharedKernel.LoanId? loanId = notification.DomainEvent.LoanId;
        var plans = await dbContext.PlannedTransactions.Where(p => p.LoanId == loanId).ToListAsync(cancellationToken);
        if (plans.Count == 0)
        {
            return;
        }

        foreach (var plan in plans)
        {
            plan.RemoveLoanLink();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Subscriber to Funds events (ADR-0020 §2, R1b): a deleted fund is unlinked from the plans paying it. A closed fund keeps the
/// link (the closed fund is not in the forecast).
/// </summary>
public sealed class PlanningFundDeletedHandler(PlanningDbContext dbContext)
    : INotificationHandler<DomainEventNotification<LupexWallet.Funds.Domain.FundDeleted>>
{
    public async Task Handle(DomainEventNotification<LupexWallet.Funds.Domain.FundDeleted> notification, CancellationToken cancellationToken)
    {
        LupexWallet.SharedKernel.FundId? fundId = notification.DomainEvent.FundId;
        var plans = await dbContext.PlannedTransactions.Where(p => p.FundId == fundId).ToListAsync(cancellationToken);
        if (plans.Count == 0)
        {
            return;
        }

        foreach (var plan in plans)
        {
            plan.RemoveFundLink();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

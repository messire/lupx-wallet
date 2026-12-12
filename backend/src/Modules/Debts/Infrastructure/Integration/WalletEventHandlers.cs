using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>
/// Subscriber to Wallets events (ADR-0001 §2 way e; ADR-0020 §2, R1b): the default payment wallet of a loan must exist, so a
/// deleted wallet is unlinked from the loans (audited as Loan/Updated). Archiving keeps the link — the forecast then releases
/// no reserve on that wallet.
/// </summary>
public sealed class DebtsWalletDeletedHandler(DebtsDbContext dbContext) : INotificationHandler<DomainEventNotification<WalletDeleted>>
{
    public async Task Handle(DomainEventNotification<WalletDeleted> notification, CancellationToken cancellationToken)
    {
        var walletId = notification.DomainEvent.WalletId;
        var loans = await dbContext.Loans.AsSplitQuery().Where(l => l.DefaultWalletId == walletId).ToListAsync(cancellationToken);
        if (loans.Count == 0)
        {
            return;
        }

        foreach (var loan in loans)
        {
            loan.UnlinkDefaultWallet();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

using System.Threading.Channels;
using System.Transactions;
using LupexWallet.Budgeting.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Domain;
using LupexWallet.Funds.Domain;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// A signal for the capture of planned intents (ADR-0024 §5): the source that changed (<see cref="Kind"/> + <see cref="SourceId"/>;
/// a null id — every reference of that kind, e.g. a budget choice of a month) or the plan itself (<see cref="PlanId"/>), and whether
/// it is an explicit change of the planning of a fund (<see cref="Explicit"/>).
/// </summary>
public sealed record FinancialPlanIntentSignal(FinancialPlanItemKind? Kind, Guid? SourceId, Guid? PlanId, bool Explicit);

/// <summary>
/// The in-memory queue of capture signals (ADR-0001 §7, ADR-0024 §5) — Singleton shared by the event subscribers and the
/// background capture. The subscribers run inside the publisher's transaction (ADR-0001 §5): a signal is written only when that
/// transaction commits (the capture reads through another connection and must not see uncommitted data, nor act on a rolled
/// back one); the command itself never calls the projection, so its success never depends on the capture.
/// </summary>
public sealed class FinancialPlanIntentSignalQueue
{
    private readonly Channel<FinancialPlanIntentSignal> _channel = Channel.CreateUnbounded<FinancialPlanIntentSignal>();

    public ChannelReader<FinancialPlanIntentSignal> Reader => _channel.Reader;

    public void Request(FinancialPlanIntentSignal signal)
    {
        var transaction = Transaction.Current;
        if (transaction is null)
        {
            _channel.Writer.TryWrite(signal);
            return;
        }

        transaction.TransactionCompleted += (_, args) =>
        {
            if (args.Transaction?.TransactionInformation.Status == TransactionStatus.Committed)
            {
                _channel.Writer.TryWrite(signal);
            }
        };
    }
}

/// <summary>
/// Subscribers of Planning.Infrastructure (ADR-0001 way b) to the events of the sources of a plan (the full list of ADR-0024 §5):
/// they queue a post-commit signal; an explicit change of the planning of a fund is also kept as a pending row in the publisher's
/// transaction (<see cref="FinancialPlanPendingExplicitFund"/>, Codex review of PR #119). The facts (operations, reserves, releases, fund spendings, loan payments) are not
/// triggers. Registered by <see cref="FinancialPlanIntentSignalRegistration.AddFinancialPlanIntentSignals"/>.
/// </summary>
public sealed class FinancialPlanIntentEventHandlers(FinancialPlanIntentSignalQueue queue, PlanningDbContext dbContext, TimeProvider timeProvider) :
    // Planning
    INotificationHandler<DomainEventNotification<PlannedTransactionCreated>>,
    INotificationHandler<DomainEventNotification<PlannedTransactionUpdated>>,
    INotificationHandler<DomainEventNotification<PlannedTransactionFinished>>,
    INotificationHandler<DomainEventNotification<PlannedTransactionDeleted>>,
    INotificationHandler<DomainEventNotification<PlannedOccurrenceSkipped>>,
    INotificationHandler<DomainEventNotification<PlannedOccurrenceUnskipped>>,
    INotificationHandler<DomainEventNotification<PlannedOccurrenceMoved>>,
    INotificationHandler<DomainEventNotification<PlannedOccurrenceAmountChanged>>,
    INotificationHandler<DomainEventNotification<PlannedAmountChangedFrom>>,
    INotificationHandler<DomainEventNotification<PlannedTransactionLoanLinkChanged>>,
    INotificationHandler<DomainEventNotification<PlannedTransactionFundLinkChanged>>,
    INotificationHandler<DomainEventNotification<FinancialPlanCreated>>,
    INotificationHandler<DomainEventNotification<FinancialPlanUpdated>>,
    INotificationHandler<DomainEventNotification<FinancialPlanTemplateChanged>>,
    INotificationHandler<DomainEventNotification<FinancialPlanMonthChanged>>,
    // Debts
    INotificationHandler<DomainEventNotification<LoanCreated>>,
    INotificationHandler<DomainEventNotification<LoanUpdated>>,
    INotificationHandler<DomainEventNotification<LoanScheduleChanged>>,
    INotificationHandler<DomainEventNotification<LoanCancelled>>,
    INotificationHandler<DomainEventNotification<LoanDeleted>>,
    // Funds
    INotificationHandler<DomainEventNotification<FundUpdated>>,
    INotificationHandler<DomainEventNotification<FundClosed>>,
    INotificationHandler<DomainEventNotification<FundDeleted>>,
    INotificationHandler<DomainEventNotification<FundReservePlanCreated>>,
    INotificationHandler<DomainEventNotification<FundReservePlanUpdated>>,
    INotificationHandler<DomainEventNotification<FundReservePlanDeleted>>,
    INotificationHandler<DomainEventNotification<FundContributionChanged>>,
    // Budgeting
    INotificationHandler<DomainEventNotification<BudgetCreated>>,
    INotificationHandler<DomainEventNotification<BudgetDeleted>>,
    INotificationHandler<DomainEventNotification<BudgetCategoryLimitSet>>,
    INotificationHandler<DomainEventNotification<BudgetCategoryLimitRemoved>>,
    INotificationHandler<DomainEventNotification<BudgetMonthSelectionChanged>>,
    INotificationHandler<DomainEventNotification<ExpenseCategoryUpdated>>,
    INotificationHandler<DomainEventNotification<ExpenseCategoryDeactivated>>,
    INotificationHandler<DomainEventNotification<ExpenseCategoryDeleted>>
{
    private Task Source(FinancialPlanItemKind kind, Guid? sourceId, bool isExplicit = false)
    {
        queue.Request(new FinancialPlanIntentSignal(kind, sourceId, null, isExplicit));
        return Task.CompletedTask;
    }

    private Task Plan(FinancialPlanId planId)
    {
        queue.Request(new FinancialPlanIntentSignal(null, null, planId.Value, false));
        return Task.CompletedTask;
    }

    private Task Planned(PlannedTransactionId id) => Source(FinancialPlanItemKind.PlannedTransaction, id.Value);

    private Task Loan(LoanId id) => Source(FinancialPlanItemKind.Loan, id.Value);

    /// <summary>
    /// An explicit change of the planning of a fund is also kept durably (ADR-0024 §5, Codex review of PR #119): a row of
    /// <c>financial_plan_pending_explicit_funds</c> in the transaction of the fund command, so neither a failed capture nor a
    /// restart of the process loses it (the passes apply it until it is applied).
    /// </summary>
    private async Task Fund(FundId id, bool isExplicit, CancellationToken cancellationToken)
    {
        if (isExplicit)
        {
            dbContext.FinancialPlanPendingExplicitFunds.Add(FinancialPlanPendingExplicitFund.Create(id.Value, null, timeProvider.GetUtcNow()));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await Source(FinancialPlanItemKind.Fund, id.Value, isExplicit);
    }

    private Task Budget(ExpenseCategoryId? category) => Source(FinancialPlanItemKind.BudgetCategory, category?.Value);

    public Task Handle(DomainEventNotification<PlannedTransactionCreated> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedTransactionUpdated> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedTransactionFinished> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedTransactionDeleted> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedOccurrenceSkipped> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedOccurrenceUnskipped> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedOccurrenceMoved> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedOccurrenceAmountChanged> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedAmountChangedFrom> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedTransactionLoanLinkChanged> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<PlannedTransactionFundLinkChanged> n, CancellationToken ct) => Planned(n.DomainEvent.PlannedTransactionId);
    public Task Handle(DomainEventNotification<FinancialPlanCreated> n, CancellationToken ct) => Plan(n.DomainEvent.FinancialPlanId);
    public Task Handle(DomainEventNotification<FinancialPlanUpdated> n, CancellationToken ct) => Plan(n.DomainEvent.FinancialPlanId);
    public Task Handle(DomainEventNotification<FinancialPlanTemplateChanged> n, CancellationToken ct) => Plan(n.DomainEvent.FinancialPlanId);
    public Task Handle(DomainEventNotification<FinancialPlanMonthChanged> n, CancellationToken ct) => Plan(n.DomainEvent.FinancialPlanId);
    public Task Handle(DomainEventNotification<LoanCreated> n, CancellationToken ct) => Loan(n.DomainEvent.LoanId);
    public Task Handle(DomainEventNotification<LoanUpdated> n, CancellationToken ct) => Loan(n.DomainEvent.LoanId);
    public Task Handle(DomainEventNotification<LoanScheduleChanged> n, CancellationToken ct) => Loan(n.DomainEvent.LoanId);
    public Task Handle(DomainEventNotification<LoanCancelled> n, CancellationToken ct) => Loan(n.DomainEvent.LoanId);
    public Task Handle(DomainEventNotification<LoanDeleted> n, CancellationToken ct) => Loan(n.DomainEvent.LoanId);
    public Task Handle(DomainEventNotification<FundUpdated> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, n.DomainEvent.PlanningChanged, ct);
    // Review S3/S4 (R3): closing or deleting a fund ends its schedule — an explicit change of its planning from the date of the
    // capture (the keys of the passed dates and the executed keys stay).
    public Task Handle(DomainEventNotification<FundClosed> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, true, ct);
    public Task Handle(DomainEventNotification<FundDeleted> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, true, ct);
    public Task Handle(DomainEventNotification<FundReservePlanCreated> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, true, ct);
    public Task Handle(DomainEventNotification<FundReservePlanUpdated> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, true, ct);
    public Task Handle(DomainEventNotification<FundReservePlanDeleted> n, CancellationToken ct) => Fund(n.DomainEvent.FundId, true, ct);

    public Task Handle(DomainEventNotification<FundContributionChanged> n, CancellationToken ct) => Fund(
        n.DomainEvent.FundId,
        n.DomainEvent.Change is FundContributionChange.RemainderCancelled or FundContributionChange.RemainderRestored, ct);

    public Task Handle(DomainEventNotification<BudgetCreated> n, CancellationToken ct) => Budget(null);
    public Task Handle(DomainEventNotification<BudgetDeleted> n, CancellationToken ct) => Budget(null);
    public Task Handle(DomainEventNotification<BudgetCategoryLimitSet> n, CancellationToken ct) => Budget(n.DomainEvent.ExpenseCategoryId);
    public Task Handle(DomainEventNotification<BudgetCategoryLimitRemoved> n, CancellationToken ct) => Budget(n.DomainEvent.ExpenseCategoryId);
    public Task Handle(DomainEventNotification<BudgetMonthSelectionChanged> n, CancellationToken ct) => Budget(null);
    public Task Handle(DomainEventNotification<ExpenseCategoryUpdated> n, CancellationToken ct) => Budget(n.DomainEvent.ExpenseCategoryId);
    public Task Handle(DomainEventNotification<ExpenseCategoryDeactivated> n, CancellationToken ct) => Budget(n.DomainEvent.ExpenseCategoryId);
    public Task Handle(DomainEventNotification<ExpenseCategoryDeleted> n, CancellationToken ct) => Budget(n.DomainEvent.ExpenseCategoryId);
}

/// <summary>Registers the queue, the subscribers (MediatR scans only *.Application assemblies) and the background capture.</summary>
public static class FinancialPlanIntentSignalRegistration
{
    public static IServiceCollection AddFinancialPlanIntentSignals(this IServiceCollection services)
    {
        services.AddSingleton<FinancialPlanIntentSignalQueue>();
        services.AddScoped<FinancialPlanIntentEventHandlers>();
        foreach (var contract in typeof(FinancialPlanIntentEventHandlers).GetInterfaces()
                     .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INotificationHandler<>)))
        {
            services.AddScoped(contract, provider => provider.GetRequiredService<FinancialPlanIntentEventHandlers>());
        }

        services.AddSingleton<FinancialPlanIntentCaptureService>();
        services.AddHostedService(provider => provider.GetRequiredService<FinancialPlanIntentCaptureService>());
        return services;
    }
}

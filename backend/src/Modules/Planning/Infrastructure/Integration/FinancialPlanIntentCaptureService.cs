using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// The only writer of the captured planned intents (ADR-0024 §5, #114 for #115): a background service of Planning (ADR-0001 §6).
/// Passes at startup and daily at 12:00 UTC (as <c>BalanceSnapshotSchedulerHostedService</c>) over every non-deleted plan with an
/// open month, archived ones included; between them — the post-commit signals of the sources (<see cref="FinancialPlanIntentSignalQueue"/>),
/// collapsed, for the plans referencing the changed source. Every pass also applies the pending explicit fund changes
/// (<see cref="FinancialPlanPendingExplicitFund"/>), so neither a failed capture nor a restart loses one. Each plan is captured in its own DI scope and transaction
/// (<see cref="CaptureFinancialPlanIntentsCommand"/>, System actor); a failure of one plan is logged and does not stop the pass, a
/// failure of the whole pass never stops the host. No command of a plan or of a source waits for it.
/// </summary>
public sealed class FinancialPlanIntentCaptureService(
    IServiceScopeFactory scopeFactory,
    FinancialPlanIntentSignalQueue queue,
    ILogger<FinancialPlanIntentCaptureService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunPassAsync(FinancialPlanIntentTrigger.Startup, stoppingToken);
        var nextPass = DateTimeOffset.UtcNow + NextRunDelay(DateTimeOffset.UtcNow);
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = nextPass - DateTimeOffset.UtcNow;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(delay > TimeSpan.Zero ? delay : TimeSpan.Zero);
            try
            {
                if (await queue.Reader.WaitToReadAsync(timeout.Token))
                {
                    await ProcessSignalsAsync(stoppingToken);
                    continue;
                }
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // The daily pass is due.
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await RunPassAsync(FinancialPlanIntentTrigger.Daily, stoppingToken);
            nextPass = DateTimeOffset.UtcNow + NextRunDelay(DateTimeOffset.UtcNow);
        }
    }

    internal static TimeSpan NextRunDelay(DateTimeOffset nowUtc)
    {
        var todayNoon = new DateTimeOffset(nowUtc.Year, nowUtc.Month, nowUtc.Day, 12, 0, 0, TimeSpan.Zero);
        return (nowUtc < todayNoon ? todayNoon : todayNoon.AddDays(1)) - nowUtc;
    }

    /// <summary>
    /// A pass over every non-deleted plan with an open month (archived ones included). Public so that integration tests run it
    /// without the schedule (the hosted services are removed in the test host).
    /// </summary>
    public async Task RunPassAsync(FinancialPlanIntentTrigger trigger, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<Guid> plans;
            IReadOnlyList<FinancialPlanPendingExplicitFund> pending;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var today = (await scope.ServiceProvider.GetRequiredService<IBusinessDateProvider>().GetAsync(cancellationToken)).Today;
                plans = (await scope.ServiceProvider.GetRequiredService<IFinancialPlanRepository>().ListWithOpenMonthAsync(today, cancellationToken))
                    .Select(p => p.Id.Value).ToList();
                pending = await PendingAsync(scope.ServiceProvider, cancellationToken);
            }

            await CaptureAllAsync(plans, trigger, [], pending, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения финансовых планов не выполнена");
        }
    }

    /// <summary>
    /// Reads every queued signal, collapses them and captures each plan referencing a changed source (or changed itself) once,
    /// with the explicit fund changes of the batch and the pending ones (<see cref="FinancialPlanPendingExplicitFund"/>). Public
    /// for the integration tests.
    /// </summary>
    public async Task ProcessSignalsAsync(CancellationToken cancellationToken)
    {
        var signals = new List<FinancialPlanIntentSignal>();
        while (queue.Reader.TryRead(out var signal))
        {
            signals.Add(signal);
        }

        if (signals.Count == 0)
        {
            return;
        }

        try
        {
            IReadOnlyList<Guid> plans;
            IReadOnlyList<FinancialPlanPendingExplicitFund> pending;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var today = (await scope.ServiceProvider.GetRequiredService<IBusinessDateProvider>().GetAsync(cancellationToken)).Today;
                var candidates = await scope.ServiceProvider.GetRequiredService<IFinancialPlanRepository>().ListWithOpenMonthAsync(today, cancellationToken);
                pending = await PendingAsync(scope.ServiceProvider, cancellationToken);
                // A pending explicit change concerns the plans referencing its fund (or its own plan) as a signal of this batch does.
                plans = Affected(candidates, signals.Concat(pending.Select(p => p.FinancialPlanId is { } planId
                    ? new FinancialPlanIntentSignal(null, null, planId, true)
                    : new FinancialPlanIntentSignal(FinancialPlanItemKind.Fund, p.FundId, null, true))).ToList());
            }

            var explicitFunds = signals.Where(s => s is { Explicit: true, Kind: FinancialPlanItemKind.Fund, SourceId: not null })
                .Select(s => s.SourceId!.Value).ToHashSet();
            await CaptureAllAsync(plans, FinancialPlanIntentTrigger.Signal, explicitFunds, pending, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения по сигналам источников не выполнена");
        }
    }

    private static async Task<IReadOnlyList<FinancialPlanPendingExplicitFund>> PendingAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<PlanningDbContext>().FinancialPlanPendingExplicitFunds.AsNoTracking().ToListAsync(cancellationToken);

    /// <summary>
    /// Captures the plans, each with the explicit funds of the batch and the pending explicit funds that concern it, then settles
    /// the pending rows (ADR-0024 §5, Codex review of PR #119): the rows read are applied — deleted; a plan whose capture failed keeps
    /// its explicit funds as rows of its own, so the next pass or signal applies them to it (and only to it — a repeated explicit
    /// replacement of a plan already captured would take a nominal grown from the facts since, rule C4).
    /// </summary>
    private async Task CaptureAllAsync(
        IReadOnlyList<Guid> plans, FinancialPlanIntentTrigger trigger, IReadOnlyCollection<Guid> explicitFunds,
        IReadOnlyList<FinancialPlanPendingExplicitFund> pending, CancellationToken cancellationToken)
    {
        var retained = new List<(Guid PlanId, Guid FundId)>();
        foreach (var planId in plans)
        {
            var funds = explicitFunds
                .Concat(pending.Where(p => p.FinancialPlanId is null || p.FinancialPlanId == planId).Select(p => p.FundId))
                .ToHashSet();
            if (!await CaptureSafelyAsync(planId, trigger, funds, cancellationToken))
            {
                retained.AddRange(funds.Select(fundId => (planId, fundId)));
            }
        }

        if (pending.Count == 0 && retained.Count == 0)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<PlanningDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
            var ids = pending.Select(p => p.Id).ToList();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await dbContext.FinancialPlanPendingExplicitFunds.Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync(cancellationToken);
            dbContext.FinancialPlanPendingExplicitFunds.AddRange(retained.Distinct()
                .Select(r => FinancialPlanPendingExplicitFund.Create(r.FundId, r.PlanId, now)));
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The rows stay: the next pass applies them again — at worst a repeated explicit replacement, never a lost one.
            logger.LogError(ex, "Ожидающие явные изменения фондов не отмечены как применённые");
        }
    }

    /// <summary>The plans a batch of signals concerns: the plan itself, or a plan referencing the source in any of its months.</summary>
    public static IReadOnlyList<Guid> Affected(IReadOnlyList<FinancialPlan> plans, IReadOnlyList<FinancialPlanIntentSignal> signals)
    {
        var result = new List<Guid>();
        foreach (var plan in plans)
        {
            var references = plan.ResolveAll().SelectMany(m => m.Entries).Select(e => e.Key).ToHashSet();
            if (signals.Any(s => s.PlanId == plan.Id.Value
                                 || (s.Kind is { } kind && references.Any(r => r.Kind == kind && (s.SourceId is null || r.SourceId == s.SourceId)))))
            {
                result.Add(plan.Id.Value);
            }
        }

        return result;
    }

    private async Task<bool> CaptureSafelyAsync(Guid planId, FinancialPlanIntentTrigger trigger, IReadOnlyCollection<Guid> explicitFunds, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<IAuditActorAccessor>().SetSystemActor(nameof(FinancialPlanIntentCaptureService));
            await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new CaptureFinancialPlanIntentsCommand(planId, trigger, explicitFunds), cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения плана {PlanId} не выполнена", planId);
            return false;
        }
    }
}

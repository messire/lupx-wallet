using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// The only writer of the captured planned intents (ADR-0024 §5, #114 for #115): a background service of Planning (ADR-0001 §6).
/// Passes at startup and daily at 12:00 UTC (as <c>BalanceSnapshotSchedulerHostedService</c>) over every non-deleted plan with an
/// open month, archived ones included; between them — the post-commit signals of the sources (<see cref="FinancialPlanIntentSignalQueue"/>),
/// collapsed, for the plans referencing the changed source. Each plan is captured in its own DI scope and transaction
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
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var today = (await scope.ServiceProvider.GetRequiredService<IBusinessDateProvider>().GetAsync(cancellationToken)).Today;
                plans = (await scope.ServiceProvider.GetRequiredService<IFinancialPlanRepository>().ListWithOpenMonthAsync(today, cancellationToken))
                    .Select(p => p.Id.Value).ToList();
            }

            foreach (var planId in plans)
            {
                await CaptureSafelyAsync(planId, trigger, [], cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения финансовых планов не выполнена");
        }
    }

    /// <summary>
    /// Reads every queued signal, collapses them and captures each plan referencing a changed source (or changed itself) once,
    /// with the explicit fund changes of the batch. Public for the integration tests.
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
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var today = (await scope.ServiceProvider.GetRequiredService<IBusinessDateProvider>().GetAsync(cancellationToken)).Today;
                var candidates = await scope.ServiceProvider.GetRequiredService<IFinancialPlanRepository>().ListWithOpenMonthAsync(today, cancellationToken);
                plans = Affected(candidates, signals);
            }

            var explicitFunds = signals.Where(s => s is { Explicit: true, Kind: FinancialPlanItemKind.Fund, SourceId: not null })
                .Select(s => s.SourceId!.Value).ToHashSet();
            foreach (var planId in plans)
            {
                await CaptureSafelyAsync(planId, FinancialPlanIntentTrigger.Signal, explicitFunds, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения по сигналам источников не выполнена");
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

    private async Task CaptureSafelyAsync(Guid planId, FinancialPlanIntentTrigger trigger, IReadOnlyCollection<Guid> explicitFunds, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<IAuditActorAccessor>().SetSystemActor(nameof(FinancialPlanIntentCaptureService));
            await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new CaptureFinancialPlanIntentsCommand(planId, trigger, explicitFunds), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Фиксация планового намерения плана {PlanId} не выполнена", planId);
        }
    }
}

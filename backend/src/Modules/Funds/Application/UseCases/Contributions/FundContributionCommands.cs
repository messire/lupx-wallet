using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>Key of a schedule occurrence in a request (ADR-0020 §4): schedule id (reserve plan or fund), revision, original date.</summary>
public sealed record FundContributionKeyInput(Guid ScheduleId, int Revision, DateOnly OriginalDate)
{
    public FundContributionKey ToKey() => new(ScheduleId, Revision, OriginalDate);
}

/// <summary>
/// POST /funds/{fundId}/contributions/execute (R3): sets the executed total of an occurrence. The allocation on the
/// occurrence's account changes by the difference (more — a reserve within the account's free funds; less or 0 — a
/// release, the undo). The same total again changes nothing (a retried request does not double the reserve).
/// </summary>
public sealed record ExecuteFundContributionCommand(Guid FundId, FundContributionKeyInput Key, decimal ExecutedAmount)
    : IRequest<FundContributionExecutionDto>, ICommand<FundContributionExecutionDto>;

/// <summary>
/// POST /funds/{fundId}/contributions/reconcile (R3, ADR-0020 §2): the occurrence of a legacy plan on the release date —
/// how much of it the initial reserve of the account (at the cutoff, not yet attributed by other reconciliations — #97)
/// already covers (0 — not executed). No allocation change.
/// </summary>
public sealed record ReconcileFundContributionCommand(Guid FundId, FundContributionKeyInput Key, decimal ExecutedAmount)
    : IRequest<FundContributionExecutionDto>, ICommand<FundContributionExecutionDto>;

/// <summary>POST /funds/{fundId}/contributions/cancel-remainder (R3): the rest of a partly executed occurrence is not expected.</summary>
public sealed record CancelFundContributionRemainderCommand(Guid FundId, FundContributionKeyInput Key)
    : IRequest<FundContributionExecutionDto>, ICommand<FundContributionExecutionDto>;

/// <summary>POST /funds/{fundId}/contributions/restore-remainder (R3): a cancelled remainder is expected again.</summary>
public sealed record RestoreFundContributionRemainderCommand(Guid FundId, FundContributionKeyInput Key)
    : IRequest<FundContributionExecutionDto>, ICommand<FundContributionExecutionDto>;

/// <summary>What an occurrence without a record would be executed as: its kind, account, planned amount (null — Surplus).</summary>
internal sealed record FundContributionTarget(
    FundContributionScheduleKind Kind, AccountId AccountId, CurrencyId CurrencyId, decimal? PlannedAmount, bool NeedsReconciliation);

/// <summary>
/// Finds the occurrence a request names (ADR-0020 §4): an existing record, or an occurrence of the current revision — of a
/// manual plan dated within [effectiveFrom, today] (a late execution of a missed one is allowed, a future one is not); of
/// the automatic strategy dated today only (its amount is computed for today). Never invents an occurrence.
/// </summary>
public sealed class FundContributionResolver(FundScheduleBuilder scheduleBuilder)
{
    internal async Task<FundContributionTarget> ResolveAsync(
        Fund fund, FundContributionKey key, DateOnly today, CancellationToken cancellationToken)
    {
        if (!fund.IsActive)
        {
            throw new FundClosedException();
        }

        if (key.OriginalDate > today)
        {
            throw new FundContributionNotExecutableException("Взнос ещё не наступил — исполнить его можно в его дату.");
        }

        if (fund.ReservePlans.FirstOrDefault(p => p.Id.Value == key.ScheduleId) is { } plan)
        {
            if (fund.Strategy != FundStrategy.Manual)
            {
                throw new FundContributionNotExecutableException("Ручные планы не действуют при автоматической стратегии фонда.");
            }

            if (plan.Revision != key.Revision
                || key.OriginalDate < plan.EffectiveFrom
                || !plan.OccurrencesBetween(key.OriginalDate, key.OriginalDate).Any())
            {
                throw new FundContributionNotFoundException();
            }

            // The date may already be recorded under an earlier revision (the start or frequency changed after the
            // execution): the schedule suppresses it, so it is not executed again (review of PR #89).
            if (fund.ContributionExecutions.Any(e => e.Key.ScheduleId == key.ScheduleId && e.Key.OriginalDate == key.OriginalDate))
            {
                throw new FundContributionNotExecutableException("Взнос на эту дату уже записан по прежней редакции плана.");
            }

            var needsReconciliation = plan.ReconcileOnTrackingStart && key.OriginalDate == plan.TrackingStart;
            return new FundContributionTarget(
                FundContributionScheduleKind.ReservePlan, plan.AccountId, plan.CurrencyId, plan.Amount, needsReconciliation);
        }

        if (key.ScheduleId != fund.Id.Value || fund.Strategy == FundStrategy.Manual || key.Revision != fund.ScheduleRevision)
        {
            throw new FundContributionNotFoundException();
        }

        if (key.OriginalDate != today)
        {
            throw new FundContributionNotExecutableException("Взнос автоматической стратегии исполняется только в свою дату.");
        }

        var schedule = (await scheduleBuilder.BuildAsync([fund], today, today, cancellationToken))[fund.Id];
        var occurrence = schedule.Contributions.FirstOrDefault(c => c.Key == key)
            ?? throw new FundContributionNotFoundException();
        if (occurrence.AccountId is not { } accountId)
        {
            throw new FundContributionNotExecutableException("Счёт взноса недоступен: в кошельке нет активного счёта в этой валюте.");
        }

        if (!occurrence.IsSurplus && occurrence.OutstandingAmount is null)
        {
            throw new FundContributionNotExecutableException("Нет курса для расчёта суммы взноса.");
        }

        return new FundContributionTarget(
            FundContributionScheduleKind.Strategy, accountId, occurrence.CurrencyId, occurrence.PlannedAmount, false);
    }
}

public sealed class ExecuteFundContributionCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    IBusinessDateProvider businessDateProvider,
    FundContributionResolver resolver,
    FundAccountResolver accountResolver,
    ReservationPolicy reservationPolicy) : IRequestHandler<ExecuteFundContributionCommand, FundContributionExecutionDto>
{
    public async Task<FundContributionExecutionDto> Handle(ExecuteFundContributionCommand request, CancellationToken cancellationToken)
    {
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var key = request.Key.ToKey();
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken) ?? throw new FundNotFoundException();

        var record = fund.FindContributionExecution(key);
        if (record is null)
        {
            var target = await resolver.ResolveAsync(fund, key, today, cancellationToken);
            if (target.NeedsReconciliation)
            {
                throw new FundContributionNotExecutableException("Взнос на дату перехода требует сверки — подтвердите, что уже отложено.");
            }

            // Validates the amount before the record exists (an invalid request leaves no trace).
            if (request.ExecutedAmount < 0m)
            {
                throw new FundContributionAmountInvalidException();
            }

            if (target.PlannedAmount is { } planned && request.ExecutedAmount > planned)
            {
                throw new FundContributionExceedsPlannedException(planned);
            }

            if (request.ExecutedAmount == 0m)
            {
                throw new FundContributionAmountInvalidException();
            }

            record = fund.StartContributionExecution(key, target.Kind, target.AccountId, target.CurrencyId, target.PlannedAmount, false);
        }

        var delta = fund.ContributionDelta(record, request.ExecutedAmount);
        if (delta != 0m)
        {
            var resolved = await accountResolver.ResolveAsync(record.AccountId, cancellationToken);
            // The wallet lock serializes every reserve on the wallet's accounts; the fund's concurrency token turns a
            // concurrent execution of the same occurrence into 409 instead of a second reserve.
            await unitOfWork.AcquireWalletLockAsync(resolved.WalletId, cancellationToken);
            var account = await accountResolver.ReloadAsync(resolved.Id, cancellationToken);
            if (delta > 0m)
            {
                await reservationPolicy.ReserveAsync(fund, account, delta, cancellationToken, FundReserveReason.Contribution, record.Id);
            }
            else
            {
                fund.ReleaseContribution(record, -delta);
            }
        }

        fund.RecordContributionExecuted(record, request.ExecutedAmount);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return FundContributionExecutionDto.From(record);
    }
}

public sealed class ReconcileFundContributionCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    IBusinessDateProvider businessDateProvider,
    FundContributionResolver resolver) : IRequestHandler<ReconcileFundContributionCommand, FundContributionExecutionDto>
{
    public async Task<FundContributionExecutionDto> Handle(ReconcileFundContributionCommand request, CancellationToken cancellationToken)
    {
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var key = request.Key.ToKey();
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken) ?? throw new FundNotFoundException();

        var record = fund.FindContributionExecution(key);
        if (record is null)
        {
            var target = await resolver.ResolveAsync(fund, key, today, cancellationToken);
            if (!target.NeedsReconciliation)
            {
                throw new FundContributionNotReconcilableException();
            }

            record = fund.StartContributionExecution(key, target.Kind, target.AccountId, target.CurrencyId, target.PlannedAmount, true);
        }

        fund.ReconcileContribution(record, request.ExecutedAmount);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return FundContributionExecutionDto.From(record);
    }
}

public sealed class CancelFundContributionRemainderCommandHandler(IFundRepository repository, IFundsUnitOfWork unitOfWork)
    : IRequestHandler<CancelFundContributionRemainderCommand, FundContributionExecutionDto>
{
    public async Task<FundContributionExecutionDto> Handle(CancelFundContributionRemainderCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken) ?? throw new FundNotFoundException();
        var key = request.Key.ToKey();
        fund.CancelContributionRemainder(key);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return FundContributionExecutionDto.From(fund.FindContributionExecution(key)!);
    }
}

public sealed class RestoreFundContributionRemainderCommandHandler(IFundRepository repository, IFundsUnitOfWork unitOfWork)
    : IRequestHandler<RestoreFundContributionRemainderCommand, FundContributionExecutionDto>
{
    public async Task<FundContributionExecutionDto> Handle(RestoreFundContributionRemainderCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken) ?? throw new FundNotFoundException();
        var key = request.Key.ToKey();
        fund.RestoreContributionRemainder(key);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return FundContributionExecutionDto.From(fund.FindContributionExecution(key)!);
    }
}

/// <summary>GET /funds/contributions/executions?fundId= (R3): execution records, newest occurrence first; null — no such fund.</summary>
public sealed record ListFundContributionExecutionsQuery(Guid? FundId)
    : IRequest<IReadOnlyList<FundContributionExecutionDto>?>, IQuery<IReadOnlyList<FundContributionExecutionDto>?>;

public sealed class ListFundContributionExecutionsQueryHandler(IFundRepository repository)
    : IRequestHandler<ListFundContributionExecutionsQuery, IReadOnlyList<FundContributionExecutionDto>?>
{
    public async Task<IReadOnlyList<FundContributionExecutionDto>?> Handle(
        ListFundContributionExecutionsQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<Fund> funds;
        if (request.FundId is { } id)
        {
            var fund = await repository.GetByIdAsync(new FundId(id), cancellationToken);
            if (fund is null)
            {
                return null;
            }

            funds = [fund];
        }
        else
        {
            funds = await repository.ListActiveAsync(cancellationToken);
        }

        return funds
            .SelectMany(f => f.ContributionExecutions)
            .OrderByDescending(e => e.OriginalDate)
            .ThenByDescending(e => e.CreatedAt)
            .Select(FundContributionExecutionDto.From)
            .ToList();
    }
}

/// <summary>An execution record (schema FundContributionExecution). Amounts — in the account currency.</summary>
public sealed record FundContributionExecutionDto(
    Guid Id,
    Guid FundId,
    Guid ScheduleId,
    FundContributionScheduleKind ScheduleKind,
    int Revision,
    DateOnly OriginalDate,
    Guid AccountId,
    Guid CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    decimal OutstandingAmount,
    FundContributionStatus Status,
    bool IsReconciliation,
    decimal ReconciledAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static FundContributionExecutionDto From(FundContributionExecution e) => new(
        e.Id.Value,
        e.FundId.Value,
        e.ScheduleId,
        e.ScheduleKind,
        e.Revision,
        e.OriginalDate,
        e.AccountId.Value,
        e.CurrencyId.Value,
        e.PlannedAmount,
        e.ExecutedAmount,
        e.Outstanding,
        e.Status,
        e.IsReconciliation,
        e.ReconciledAmount,
        e.CreatedAt,
        e.UpdatedAt);
}

using LupexWallet.Planning.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Planning.Application;

/// <summary>A spending plan with its status as of <c>asOf</c> (ADR-0019 §8; contract SpendingPlanResponse).</summary>
public sealed record SpendingPlanDto(
    Guid Id,
    string Name,
    Guid CurrencyId,
    decimal Amount,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? FinishedOn,
    IReadOnlyList<Guid> WalletIds,
    IReadOnlyList<Guid> OperationTypeIds,
    SpendingPlanStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static SpendingPlanDto FromDomain(SpendingPlan plan, DateOnly asOf) => new(
        plan.Id.Value, plan.Name, plan.CurrencyId.Value, plan.Amount, plan.StartDate, plan.EndDate, plan.FinishedOn,
        plan.WalletIds.ToList(), plan.OperationTypeIds.ToList(), plan.StatusAsOf(asOf), plan.CreatedAt, plan.UpdatedAt);
}

/// <summary>
/// Validates the references of a spending plan through other modules' ports (ADR-0019 §3, §5, §9): the currency is active
/// (unless unchanged); a newly added wallet exists (a deleted wallet already in the plan may stay); an operation type exists
/// and is an expense, archived only when it was already in the plan.
/// </summary>
public sealed class SpendingPlanReferences(
    IOperationTypeLookup operationTypeLookup,
    ICurrencyLookup currencyLookup,
    IWalletScopeSource walletScopeSource)
{
    /// <summary>openapi: walletIds / operationTypeIds maxItems.</summary>
    public const int MaxIds = 100;

    public async Task EnsureAsync(
        CurrencyId currencyId,
        IReadOnlyCollection<Guid> walletIds,
        IReadOnlyCollection<Guid> operationTypeIds,
        SpendingPlan? current,
        CancellationToken cancellationToken)
    {
        if (walletIds.Count > MaxIds)
        {
            throw new SpendingPlanTooManyIdsException("walletIds", MaxIds);
        }

        if (operationTypeIds.Count > MaxIds)
        {
            throw new SpendingPlanTooManyIdsException("operationTypeIds", MaxIds);
        }

        if (currencyId != current?.CurrencyId
            && await currencyLookup.GetAsync(currencyId, cancellationToken) is null)
        {
            throw new PlannedCurrencyNotFoundException();
        }

        var currentWallets = current?.WalletIds.ToHashSet() ?? [];
        var newWallets = walletIds.Where(id => !currentWallets.Contains(id)).Distinct().ToList();
        if (newWallets.Count > 0)
        {
            var known = (await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken)).Select(w => w.WalletId.Value).ToHashSet();
            var missing = newWallets.Where(id => !known.Contains(id)).ToList();
            if (missing.Count > 0)
            {
                throw new SpendingPlanWalletNotFoundException(missing[0]);
            }
        }

        var currentTypes = current?.OperationTypeIds.ToHashSet() ?? [];
        foreach (var id in operationTypeIds.Where(id => !currentTypes.Contains(id)).Distinct())
        {
            var type = await operationTypeLookup.GetAsync(new OperationTypeId(id), cancellationToken)
                ?? throw new SpendingPlanOperationTypeNotFoundException(id);
            if (type.Behavior != OperationKind.Expense)
            {
                throw new SpendingPlanOperationTypeNotExpenseException(id);
            }

            if (!type.IsActive)
            {
                throw new SpendingPlanOperationTypeArchivedException(id);
            }
        }
    }
}

// ---- POST /spending-plans ----

/// <summary>POST /spending-plans (ADR-0019 §2, §8): both dates or none (then asOf .. end of its month).</summary>
public sealed record CreateSpendingPlanCommand(
    string? Name,
    Guid CurrencyId,
    decimal Amount,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<Guid> WalletIds,
    IReadOnlyList<Guid> OperationTypeIds) : IRequest<SpendingPlanDto>, ICommand<SpendingPlanDto>;

public sealed class CreateSpendingPlanCommandHandler(
    ISpendingPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    SpendingPlanReferences references,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<CreateSpendingPlanCommand, SpendingPlanDto>
{
    public async Task<SpendingPlanDto> Handle(CreateSpendingPlanCommand request, CancellationToken cancellationToken)
    {
        // ADR-0020 §1: asOf is the business date; asOf and the CreatedAt/UpdatedAt stamps share one clock read.
        var clock = await businessDateProvider.GetAsync(cancellationToken);
        var now = clock.UtcNow;
        var asOf = clock.Today;
        var (start, end) = SpendingPlan.ResolvePeriod(request.StartDate, request.EndDate, asOf);
        var currencyId = new CurrencyId(request.CurrencyId);

        // Parameter invariants first (cheap, 400 without reading other modules), then the references.
        var plan = SpendingPlan.Create(
            SpendingPlanId.New(), request.Name ?? string.Empty, currencyId, request.Amount, start, end,
            request.WalletIds, request.OperationTypeIds, now);
        await references.EnsureAsync(currencyId, plan.WalletIds, plan.OperationTypeIds, current: null, cancellationToken);

        repository.Add(plan);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SpendingPlanDto.FromDomain(plan, asOf);
    }
}

// ---- PATCH /spending-plans/{id} ----

/// <summary>
/// PATCH /spending-plans/{id} (ADR-0019 §8): a missing (null) field is unchanged. The name changes freely; a change of any
/// base field needs <see cref="ConfirmRecalculation"/> = true (otherwise 409); an early finished plan changes only its name.
/// </summary>
public sealed record UpdateSpendingPlanCommand(
    Guid Id,
    string? Name,
    Guid? CurrencyId,
    decimal? Amount,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<Guid>? WalletIds,
    IReadOnlyList<Guid>? OperationTypeIds,
    bool ConfirmRecalculation) : IRequest<SpendingPlanDto>, ICommand<SpendingPlanDto>;

public sealed class UpdateSpendingPlanCommandHandler(
    ISpendingPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    SpendingPlanReferences references,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<UpdateSpendingPlanCommand, SpendingPlanDto>
{
    public async Task<SpendingPlanDto> Handle(UpdateSpendingPlanCommand request, CancellationToken cancellationToken)
    {
        // ADR-0020 §1: asOf is the business date; asOf and the CreatedAt/UpdatedAt stamps share one clock read.
        var clock = await businessDateProvider.GetAsync(cancellationToken);
        var now = clock.UtcNow;
        var asOf = clock.Today;
        var plan = await repository.GetForUpdateAsync(new SpendingPlanId(request.Id), cancellationToken)
            ?? throw new SpendingPlanNotFoundException();

        var currencyId = request.CurrencyId is { } currency ? new CurrencyId(currency) : plan.CurrencyId;
        var amount = request.Amount ?? plan.Amount;
        var start = request.StartDate ?? plan.StartDate;
        var end = request.EndDate ?? plan.EndDate;
        var walletIds = request.WalletIds is { } wallets ? SpendingPlan.Dedupe(wallets) : plan.WalletIds;
        var typeIds = request.OperationTypeIds is { } types ? SpendingPlan.Dedupe(types) : plan.OperationTypeIds;

        if (plan.IsBaseChange(currencyId, amount, start, end, walletIds, typeIds))
        {
            if (plan.FinishedOn is not null)
            {
                throw new SpendingPlanFinishedException();
            }

            if (!request.ConfirmRecalculation)
            {
                throw new SpendingPlanRecalculationNotConfirmedException();
            }

            await references.EnsureAsync(currencyId, walletIds, typeIds, plan, cancellationToken);
            plan.ChangeBase(currencyId, amount, start, end, walletIds, typeIds, now);
        }

        if (request.Name is not null)
        {
            plan.Rename(request.Name, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SpendingPlanDto.FromDomain(plan, asOf);
    }
}

// ---- POST /spending-plans/{id}/finish ----

public sealed record FinishSpendingPlanCommand(Guid Id) : IRequest<SpendingPlanDto>, ICommand<SpendingPlanDto>;

public sealed class FinishSpendingPlanCommandHandler(
    ISpendingPlanRepository repository, IPlanningUnitOfWork unitOfWork, IBusinessDateProvider businessDateProvider)
    : IRequestHandler<FinishSpendingPlanCommand, SpendingPlanDto>
{
    public async Task<SpendingPlanDto> Handle(FinishSpendingPlanCommand request, CancellationToken cancellationToken)
    {
        // ADR-0020 §1: asOf is the business date; asOf and the CreatedAt/UpdatedAt stamps share one clock read.
        var clock = await businessDateProvider.GetAsync(cancellationToken);
        var now = clock.UtcNow;
        var asOf = clock.Today;
        var plan = await repository.GetForUpdateAsync(new SpendingPlanId(request.Id), cancellationToken)
            ?? throw new SpendingPlanNotFoundException();
        plan.Finish(asOf, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SpendingPlanDto.FromDomain(plan, asOf);
    }
}

// ---- DELETE /spending-plans/{id} ----

public sealed record DeleteSpendingPlanCommand(Guid Id) : IRequest<Unit>, ICommand<Unit>;

public sealed class DeleteSpendingPlanCommandHandler(
    ISpendingPlanRepository repository, IPlanningUnitOfWork unitOfWork, TimeProvider timeProvider)
    : IRequestHandler<DeleteSpendingPlanCommand, Unit>
{
    public async Task<Unit> Handle(DeleteSpendingPlanCommand request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new SpendingPlanId(request.Id), cancellationToken)
            ?? throw new SpendingPlanNotFoundException();
        plan.MarkAsDeleted(timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}

// ---- GET /spending-plans, GET /spending-plans/{id} ----

public sealed record GetSpendingPlanQuery(Guid Id) : IRequest<SpendingPlanDto?>, IQuery<SpendingPlanDto?>;

public sealed class GetSpendingPlanQueryHandler(ISpendingPlanRepository repository, IBusinessDateProvider businessDateProvider)
    : IRequestHandler<GetSpendingPlanQuery, SpendingPlanDto?>
{
    public async Task<SpendingPlanDto?> Handle(GetSpendingPlanQuery request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetAsync(new SpendingPlanId(request.Id), cancellationToken);
        return plan is null ? null : SpendingPlanDto.FromDomain(plan, (await businessDateProvider.GetAsync(cancellationToken)).Today);
    }
}

public sealed record ListSpendingPlansQuery : IRequest<IReadOnlyList<SpendingPlanDto>>, IQuery<IReadOnlyList<SpendingPlanDto>>;

public sealed class ListSpendingPlansQueryHandler(ISpendingPlanRepository repository, IBusinessDateProvider businessDateProvider)
    : IRequestHandler<ListSpendingPlansQuery, IReadOnlyList<SpendingPlanDto>>
{
    public async Task<IReadOnlyList<SpendingPlanDto>> Handle(ListSpendingPlansQuery request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        return (await repository.ListAsync(cancellationToken)).Select(p => SpendingPlanDto.FromDomain(p, asOf)).ToList();
    }
}

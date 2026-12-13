using System.Text.Json;
using System.Text.Json.Serialization;
using LupexWallet.Budgeting.Application;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Planning.Application;

// ---- DTOs (contract SavedFinancialPlan*, docs/api/openapi.yaml) ----

/// <summary>A resolved month of a plan for the client: closed — its last day is before asOf (never rewritten).</summary>
public sealed record SavedFinancialPlanMonthDto(DateOnly Month, bool Closed, bool HasOverride, IReadOnlyList<FinancialPlanEntry> Entries);

/// <summary>A revision header (number, approval time and the business date of the valuation).</summary>
public sealed record SavedFinancialPlanRevisionHeaderDto(int Number, DateTimeOffset ApprovedAt, DateOnly AsOf);

/// <summary>A saved financial plan (ADR-0020 §5) with its working template, overrides, resolved months and revisions.</summary>
public sealed record SavedFinancialPlanDto(
    Guid Id,
    string Name,
    DateOnly From,
    DateOnly To,
    Guid CurrencyId,
    FinancialPlanScope Scope,
    FinancialPlanStatus Status,
    int Version,
    int LatestRevision,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateOnly EditFrom,
    IReadOnlyList<FinancialPlanEntry> Template,
    IReadOnlyList<SavedFinancialPlanMonthDto> Overrides,
    IReadOnlyList<SavedFinancialPlanMonthDto> Months,
    IReadOnlyList<SavedFinancialPlanRevisionHeaderDto> Revisions)
{
    public static SavedFinancialPlanDto FromDomain(FinancialPlan plan, DateOnly asOf, IReadOnlyList<FinancialPlanRevision> revisions)
    {
        var overrides = plan.Overrides();
        var overrideMonths = overrides.Select(o => o.Month).ToHashSet();
        return new SavedFinancialPlanDto(
            plan.Id.Value, plan.Name, plan.PeriodFrom, plan.PeriodTo, plan.CurrencyId.Value, plan.Scope, plan.Status, plan.Version,
            plan.LatestRevision, plan.ActivatedAt, plan.ArchivedAt, plan.CreatedAt, plan.UpdatedAt, plan.EditFrom(asOf),
            plan.WorkingTemplate(asOf),
            overrides.Select(o => new SavedFinancialPlanMonthDto(o.Month, FinancialPlan.IsClosed(o.Month, asOf), true, o.Entries)).ToList(),
            plan.ResolveAll().Select(m => new SavedFinancialPlanMonthDto(
                m.Month, FinancialPlan.IsClosed(m.Month, asOf), overrideMonths.Contains(m.Month), m.Entries)).ToList(),
            revisions.OrderBy(r => r.Number).Select(r => new SavedFinancialPlanRevisionHeaderDto(r.Number, r.ApprovedAt, r.AsOf)).ToList());
    }
}

/// <summary>An approved revision: the frozen parameters and expansion (FinancialPlanRevision, ADR-0020 §5).</summary>
public sealed record SavedFinancialPlanRevisionDto(
    Guid FinancialPlanId,
    int Number,
    DateTimeOffset ApprovedAt,
    DateOnly AsOf,
    FinancialPlanDefinitionView Parameters,
    FinancialPlanExpansionView Expansion)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static SavedFinancialPlanRevisionDto FromDomain(FinancialPlanRevision revision) => new(
        revision.FinancialPlanId.Value,
        revision.Number,
        revision.ApprovedAt,
        revision.AsOf,
        JsonSerializer.Deserialize<FinancialPlanDefinitionView>(revision.ParametersJson, Json)!,
        JsonSerializer.Deserialize<FinancialPlanExpansionView>(revision.ExpansionJson, Json)!);
}

// ---- Shared: references, availability, definitions ----

/// <summary>
/// Checks the sources of plan entries through the owners' ports (ADR-0001) and resolves their availability: a new reference
/// must exist and be usable (planned transaction not deleted; loan not cancelled; fund active; expense category active;
/// everyday types — active expense types); a reference already in the plan may stay after its source became unavailable — it
/// is then shown explicitly as unavailable (ADR-0020 §5). Everyday assignments of a month must not overlap by type with each
/// other nor with the linked budget categories.
/// </summary>
public sealed class FinancialPlanReferences(
    IPlannedTransactionRepository plannedTransactions,
    ILoanLinkLookup loanLookup,
    IFundLinkLookup fundLookup,
    IBudgetAnalyticsSource budgetSource,
    IOperationTypeLookup operationTypeLookup,
    ICurrencyLookup currencyLookup)
{
    public async Task EnsureCurrencyAsync(CurrencyId currencyId, CurrencyId? current, CancellationToken cancellationToken)
    {
        if (currencyId != current && await currencyLookup.GetAsync(currencyId, cancellationToken) is null)
        {
            throw new PlannedCurrencyNotFoundException();
        }
    }

    /// <summary>Validates the new references of <paramref name="entries"/> (those not yet anywhere in <paramref name="plan"/>).</summary>
    public async Task EnsureEntriesAsync(FinancialPlan plan, IReadOnlyList<FinancialPlanEntry> entries, CancellationToken cancellationToken)
    {
        var known = plan.ResolveAll().SelectMany(m => m.Entries).Select(e => e.Key).ToHashSet();
        var knownTypes = plan.ResolveAll().SelectMany(m => m.Entries).SelectMany(e => e.Types).ToHashSet();
        IReadOnlyList<ExpenseCategoryMembership>? categories = null;
        foreach (var entry in entries.Where(e => !e.Excluded))
        {
            if (entry.Kind == FinancialPlanItemKind.Everyday)
            {
                foreach (var typeId in entry.Types.Where(t => !knownTypes.Contains(t)).Distinct())
                {
                    var type = await operationTypeLookup.GetAsync(new OperationTypeId(typeId), cancellationToken)
                        ?? throw new FinancialPlanEntryInvalidException("Тип операции назначения не найден.");
                    if (type.Behavior != OperationKind.Expense)
                    {
                        throw new FinancialPlanEntryInvalidException($"Тип «{type.Name}» — не расход: назначение задаётся только типами расходов.");
                    }

                    if (!type.IsActive)
                    {
                        throw new FinancialPlanEntryInvalidException($"Тип «{type.Name}» в архиве — выберите активный тип.");
                    }
                }

                continue;
            }

            if (known.Contains(entry.Key))
            {
                continue;
            }

            switch (entry.Kind)
            {
                case FinancialPlanItemKind.PlannedTransaction:
                    _ = await plannedTransactions.GetByIdAsync(new PlannedTransactionId(entry.SourceId), cancellationToken)
                        ?? throw new FinancialPlanEntryInvalidException("Плановая операция не найдена.");
                    break;
                case FinancialPlanItemKind.Loan:
                    var loan = await loanLookup.GetAsync(new LoanId(entry.SourceId), cancellationToken)
                        ?? throw new FinancialPlanEntryInvalidException("Кредит не найден.");
                    if (loan.IsCancelled)
                    {
                        throw new FinancialPlanEntryInvalidException($"Кредит «{loan.Name}» отменён.");
                    }

                    break;
                case FinancialPlanItemKind.Fund:
                    var fund = await fundLookup.GetAsync(new FundId(entry.SourceId), cancellationToken)
                        ?? throw new FinancialPlanEntryInvalidException("Фонд не найден.");
                    if (!fund.IsActive)
                    {
                        throw new FinancialPlanEntryInvalidException($"Фонд «{fund.Name}» закрыт.");
                    }

                    break;
                case FinancialPlanItemKind.BudgetCategory:
                    categories ??= await budgetSource.ListCategoryMembershipAsync(cancellationToken);
                    var category = categories.FirstOrDefault(c => c.ExpenseCategoryId.Value == entry.SourceId)
                        ?? throw new FinancialPlanEntryInvalidException("Категория бюджета не найдена.");
                    if (!category.IsActive)
                    {
                        throw new FinancialPlanEntryInvalidException($"Категория «{category.Name}» в архиве.");
                    }

                    break;
            }
        }
    }

    /// <summary>409-free check after the change: no overlapping assignments in any month that is not closed.</summary>
    public async Task EnsureNoOverlapAsync(FinancialPlan plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var months = plan.ResolveAll().Where(m => !FinancialPlan.IsClosed(m.Month, asOf)).ToList();
        if (!months.Any(m => m.Entries.Any(e => e.Kind == FinancialPlanItemKind.Everyday)))
        {
            return;
        }

        var categories = months.Any(m => m.Entries.Any(e => e.Kind == FinancialPlanItemKind.BudgetCategory))
            ? (await budgetSource.ListCategoryMembershipAsync(cancellationToken))
                .ToDictionary(c => c.ExpenseCategoryId.Value, c => (IReadOnlyCollection<Guid>)c.OperationTypeIds.Select(t => t.Value).ToList())
            : new Dictionary<Guid, IReadOnlyCollection<Guid>>();
        foreach (var month in months)
        {
            if (FinancialPlan.FindOverlap(month, categories) is { } conflict)
            {
                throw new FinancialPlanAssignmentsOverlapException(conflict);
            }
        }
    }

    /// <summary>The definition of a plan for Reporting; with <paramref name="withSources"/> — names and availability of the sources.</summary>
    public async Task<FinancialPlanDefinitionView> DefinitionAsync(FinancialPlan plan, bool withSources, CancellationToken cancellationToken)
    {
        var months = plan.ResolveAll();
        var sources = new Dictionary<(FinancialPlanItemKind, Guid), (string Name, string? Unavailable)>();
        // Release blocker #98: the direction of a planned transaction, read from the source (a deleted one has none).
        var directions = new Dictionary<Guid, string>();
        if (withSources)
        {
            IReadOnlyList<ExpenseCategoryMembership>? categories = null;
            foreach (var entry in months.SelectMany(m => m.Entries).Where(e => e.Kind != FinancialPlanItemKind.Everyday).DistinctBy(e => e.Key))
            {
                sources[entry.Key] = entry.Kind switch
                {
                    FinancialPlanItemKind.PlannedTransaction => await PlannedAsync(entry.SourceId, directions, cancellationToken),
                    FinancialPlanItemKind.Loan => await loanLookup.GetAsync(new LoanId(entry.SourceId), cancellationToken) is { } loan
                        ? (loan.Name, loan.IsCancelled ? "Кредит отменён" : null)
                        : ("Кредит", "Кредит удалён"),
                    FinancialPlanItemKind.Fund => await fundLookup.GetAsync(new FundId(entry.SourceId), cancellationToken) is { } fund
                        ? (fund.Name, fund.IsActive ? null : "Фонд закрыт")
                        : ("Фонд", "Фонд удалён"),
                    _ => (categories ??= await budgetSource.ListCategoryMembershipAsync(cancellationToken))
                        .FirstOrDefault(c => c.ExpenseCategoryId.Value == entry.SourceId) is { } category
                        ? (category.Name, category.IsActive ? null : "Категория в архиве")
                        : ("Категория бюджета", "Категория удалена"),
                };
            }
        }

        return new FinancialPlanDefinitionView(
            plan.Id.Value, plan.Name, plan.PeriodFrom, plan.PeriodTo, plan.CurrencyId,
            plan.Scope == FinancialPlanScope.IncludedInTotal ? FinancialPlanScopeKind.IncludedInTotal : FinancialPlanScopeKind.SpendableIncluded,
            plan.Status.ToString(), plan.Version,
            months.Select(m => new FinancialPlanMonthView(m.Month, m.Entries.Select(e =>
            {
                var hasSource = sources.TryGetValue(e.Key, out var source);
                return new FinancialPlanEntryView(
                    (FinancialPlanEntryKind)(int)e.Kind, e.SourceId, hasSource ? source.Name : e.Name, e.Amount, e.Types)
                {
                    UnavailableReason = hasSource ? source.Unavailable : null,
                    Direction = e.Kind == FinancialPlanItemKind.PlannedTransaction ? directions.GetValueOrDefault(e.SourceId) : null,
                };
            }).ToList())).ToList());
    }

    private async Task<(string, string?)> PlannedAsync(Guid id, Dictionary<Guid, string> directions, CancellationToken cancellationToken)
    {
        var plan = await plannedTransactions.GetByIdAsync(new PlannedTransactionId(id), cancellationToken);
        if (plan is null)
        {
            return ("Плановая операция", "Плановая операция удалена");
        }

        directions[id] = plan.Direction == PlannedDirection.Income ? "Income" : "Expense";

        var name = plan.Description;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = (await operationTypeLookup.GetAsync(plan.OperationTypeId, cancellationToken))?.Name ?? "Плановая операция";
        }

        return (name, null);
    }
}

// ---- Commands ----

/// <summary>POST /financial-plans: a draft of 1–12 full calendar months.</summary>
public sealed record CreateFinancialPlanCommand(string? Name, DateOnly From, DateOnly To, Guid CurrencyId, FinancialPlanScope Scope)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class CreateFinancialPlanCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, FinancialPlanReferences references, IBusinessDateProvider businessDate)
    : IRequestHandler<CreateFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(CreateFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var currencyId = new CurrencyId(request.CurrencyId);
        var plan = FinancialPlan.Create(
            FinancialPlanId.New(), request.Name, request.From, request.To, currencyId, request.Scope, clock.Today, clock.UtcNow);
        await references.EnsureCurrencyAsync(currencyId, null, cancellationToken);
        repository.Add(plan);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, []);
    }
}

/// <summary>PATCH /financial-plans/{id}: a missing field is unchanged; period/currency/scope only in a draft.</summary>
public sealed record UpdateFinancialPlanCommand(
    Guid Id, int Version, string? Name, DateOnly? From, DateOnly? To, Guid? CurrencyId, FinancialPlanScope? Scope)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class UpdateFinancialPlanCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, FinancialPlanReferences references, IBusinessDateProvider businessDate)
    : IRequestHandler<UpdateFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(UpdateFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var currencyId = request.CurrencyId is { } c ? new CurrencyId(c) : plan.CurrencyId;
        await references.EnsureCurrencyAsync(currencyId, plan.CurrencyId, cancellationToken);
        plan.ChangeParameters(
            request.Name, request.From ?? plan.PeriodFrom, request.To ?? plan.PeriodTo, currencyId, request.Scope ?? plan.Scope,
            clock.Today, clock.UtcNow);
        await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

/// <summary>PUT /financial-plans/{id}/template: the template from the current month on (closed months unchanged).</summary>
public sealed record SetFinancialPlanTemplateCommand(Guid Id, int Version, IReadOnlyList<FinancialPlanEntry> Entries)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class SetFinancialPlanTemplateCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, FinancialPlanReferences references, IBusinessDateProvider businessDate)
    : IRequestHandler<SetFinancialPlanTemplateCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(SetFinancialPlanTemplateCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var entries = request.Entries.Select(FinancialPlan.Normalize).ToList();
        await references.EnsureEntriesAsync(plan, entries, cancellationToken);
        plan.SetTemplate(entries, clock.Today, clock.UtcNow);
        await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

/// <summary>PUT /financial-plans/{id}/months/{month}: the overrides of one month that is not closed.</summary>
public sealed record SetFinancialPlanMonthCommand(Guid Id, int Version, DateOnly Month, IReadOnlyList<FinancialPlanEntry> Entries)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class SetFinancialPlanMonthCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, FinancialPlanReferences references, IBusinessDateProvider businessDate)
    : IRequestHandler<SetFinancialPlanMonthCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(SetFinancialPlanMonthCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var entries = request.Entries.Select(FinancialPlan.Normalize).ToList();
        await references.EnsureEntriesAsync(plan, entries, cancellationToken);
        plan.SetMonth(request.Month, entries, clock.Today, clock.UtcNow);
        await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

/// <summary>
/// POST /financial-plans/{id}/activate: one active plan at a time. Another active plan is archived atomically only with
/// <see cref="ReplaceActive"/> = true (otherwise 409 naming it). Activations are serialized by a transaction lock.
/// </summary>
public sealed record ActivateFinancialPlanCommand(Guid Id, int Version, bool ReplaceActive)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class ActivateFinancialPlanCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, IBusinessDateProvider businessDate)
    : IRequestHandler<ActivateFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(ActivateFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        await repository.AcquireActivationLockAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var active = await repository.GetActiveForUpdateAsync(cancellationToken);
        if (active is not null && active.Id != plan.Id)
        {
            if (!request.ReplaceActive)
            {
                throw new FinancialPlanActiveExistsException(active.Id.Value, active.Name);
            }

            active.Archive(clock.UtcNow);
        }

        plan.Activate(clock.Today, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

/// <summary>POST /financial-plans/{id}/archive.</summary>
public sealed record ArchiveFinancialPlanCommand(Guid Id, int Version) : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class ArchiveFinancialPlanCommandHandler(
    IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, IBusinessDateProvider businessDate)
    : IRequestHandler<ArchiveFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(ArchiveFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        plan.Archive(clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanDto.FromDomain(plan, clock.Today, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

/// <summary>
/// POST /financial-plans/{id}/approve: a new immutable revision with the assigned parameters and the planned amounts expanded
/// by month (date, rates and coverage of the valuation). The first revision is the baseline; the previous ones are kept.
/// </summary>
public sealed record ApproveFinancialPlanCommand(Guid Id, int Version)
    : IRequest<SavedFinancialPlanRevisionDto>, ICommand<SavedFinancialPlanRevisionDto>;

public sealed class ApproveFinancialPlanCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    IFinancialPlanExpansion expansion,
    IBusinessDateProvider businessDate) : IRequestHandler<ApproveFinancialPlanCommand, SavedFinancialPlanRevisionDto>
{
    public async Task<SavedFinancialPlanRevisionDto> Handle(ApproveFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var number = plan.Approve(clock.UtcNow);
        var definition = await references.DefinitionAsync(plan, withSources: true, cancellationToken);
        var expanded = await expansion.ExpandAsync(definition, cancellationToken);
        var revision = FinancialPlanRevision.Create(
            plan.Id, number, clock.Today, clock.UtcNow,
            JsonSerializer.Serialize(definition, SavedFinancialPlanRevisionDto.Json),
            JsonSerializer.Serialize(expanded, SavedFinancialPlanRevisionDto.Json));
        repository.AddRevision(revision);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SavedFinancialPlanRevisionDto.FromDomain(revision);
    }
}

/// <summary>DELETE /financial-plans/{id}?version=: a draft or an archived plan (revisions are kept).</summary>
public sealed record DeleteFinancialPlanCommand(Guid Id, int Version) : IRequest<Unit>, ICommand<Unit>;

public sealed class DeleteFinancialPlanCommandHandler(IFinancialPlanRepository repository, IPlanningUnitOfWork unitOfWork, TimeProvider timeProvider)
    : IRequestHandler<DeleteFinancialPlanCommand, Unit>
{
    public async Task<Unit> Handle(DeleteFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        plan.MarkAsDeleted(timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}

internal static class FinancialPlanLoad
{
    public static async Task<FinancialPlan> ForUpdateAsync(
        IFinancialPlanRepository repository, Guid id, int version, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new FinancialPlanId(id), cancellationToken)
            ?? throw new FinancialPlanNotFoundException();
        plan.EnsureVersion(version);
        return plan;
    }
}

// ---- Queries ----

public sealed record GetSavedFinancialPlanQuery(Guid Id) : IRequest<SavedFinancialPlanDto?>, IQuery<SavedFinancialPlanDto?>;

public sealed class GetSavedFinancialPlanQueryHandler(IFinancialPlanRepository repository, IBusinessDateProvider businessDate)
    : IRequestHandler<GetSavedFinancialPlanQuery, SavedFinancialPlanDto?>
{
    public async Task<SavedFinancialPlanDto?> Handle(GetSavedFinancialPlanQuery request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetAsync(new FinancialPlanId(request.Id), cancellationToken);
        if (plan is null)
        {
            return null;
        }

        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        return SavedFinancialPlanDto.FromDomain(plan, asOf, await repository.ListRevisionsAsync(plan.Id, cancellationToken));
    }
}

public sealed record ListSavedFinancialPlansQuery : IRequest<IReadOnlyList<SavedFinancialPlanDto>>, IQuery<IReadOnlyList<SavedFinancialPlanDto>>;

public sealed class ListSavedFinancialPlansQueryHandler(IFinancialPlanRepository repository, IBusinessDateProvider businessDate)
    : IRequestHandler<ListSavedFinancialPlansQuery, IReadOnlyList<SavedFinancialPlanDto>>
{
    public async Task<IReadOnlyList<SavedFinancialPlanDto>> Handle(ListSavedFinancialPlansQuery request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        return (await repository.ListAsync(cancellationToken)).Select(p => SavedFinancialPlanDto.FromDomain(p, asOf, [])).ToList();
    }
}

public sealed record GetFinancialPlanRevisionQuery(Guid Id, int Number)
    : IRequest<SavedFinancialPlanRevisionDto?>, IQuery<SavedFinancialPlanRevisionDto?>;

public sealed class GetFinancialPlanRevisionQueryHandler(IFinancialPlanRepository repository)
    : IRequestHandler<GetFinancialPlanRevisionQuery, SavedFinancialPlanRevisionDto?>
{
    public async Task<SavedFinancialPlanRevisionDto?> Handle(GetFinancialPlanRevisionQuery request, CancellationToken cancellationToken)
    {
        var revision = await repository.GetRevisionAsync(new FinancialPlanId(request.Id), request.Number, cancellationToken);
        return revision is null ? null : SavedFinancialPlanRevisionDto.FromDomain(revision);
    }
}

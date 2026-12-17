using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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

/// <summary>
/// A header of a history record (ADR-0024 §1, #114): the number (shared by approved revisions made before #114 and the automatic
/// records), the kind, the action of an automatic record, the time, the business date and the plan version after the change.
/// </summary>
public sealed record SavedFinancialPlanHistoryHeaderDto(
    int Number, FinancialPlanRevisionKind Kind, FinancialPlanChangeAction? Action, DateTimeOffset RecordedAt, DateOnly AsOf, int? PlanVersion);

/// <summary>Another open plan of the same scope occupying months of this plan (legacy data only; ADR-0024 §2, §6).</summary>
public sealed record SavedFinancialPlanOverlapDto(Guid PlanId, string Name, DateOnly From, DateOnly To, IReadOnlyList<DateOnly> Months);

/// <summary>
/// A saved financial plan (ADR-0024 §1–2) with its working template, overrides, resolved months, history headers and — for an
/// open plan — the legacy overlaps with other open plans of its scope.
/// </summary>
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
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateOnly EditFrom,
    bool IsEmpty,
    bool ParametersEditable,
    IReadOnlyList<FinancialPlanEntry> Template,
    IReadOnlyList<SavedFinancialPlanMonthDto> Overrides,
    IReadOnlyList<SavedFinancialPlanMonthDto> Months,
    IReadOnlyList<SavedFinancialPlanHistoryHeaderDto> History,
    IReadOnlyList<SavedFinancialPlanOverlapDto> Overlaps)
{
    public static SavedFinancialPlanDto FromDomain(
        FinancialPlan plan,
        DateOnly asOf,
        IReadOnlyList<FinancialPlanRevision> history,
        bool hadContent,
        IReadOnlyList<FinancialPlanPeriodConflict> overlaps)
    {
        var overrides = plan.Overrides();
        var overrideMonths = overrides.Select(o => o.Month).ToHashSet();
        return new SavedFinancialPlanDto(
            plan.Id.Value, plan.Name, plan.PeriodFrom, plan.PeriodTo, plan.CurrencyId.Value, plan.Scope, plan.Status, plan.Version,
            plan.LatestRevision, plan.ArchivedAt, plan.CreatedAt, plan.UpdatedAt, plan.EditFrom(asOf),
            plan.IsEmpty, plan.ParametersEditable(asOf, hadContent),
            plan.WorkingTemplate(asOf),
            overrides.Select(o => new SavedFinancialPlanMonthDto(o.Month, FinancialPlan.IsClosed(o.Month, asOf), true, o.Entries)).ToList(),
            plan.ResolveAll().Select(m => new SavedFinancialPlanMonthDto(
                m.Month, FinancialPlan.IsClosed(m.Month, asOf), overrideMonths.Contains(m.Month), m.Entries)).ToList(),
            history.OrderBy(r => r.Number)
                .Select(r => new SavedFinancialPlanHistoryHeaderDto(r.Number, r.Kind, r.Action, r.RecordedAt, r.AsOf, r.PlanVersion))
                .ToList(),
            overlaps.Select(o => new SavedFinancialPlanOverlapDto(o.PlanId, o.Name, o.From, o.To, o.Months)).ToList());
    }

    /// <summary>Whether a history list says the plan ever had entries (an approved revision, a template or month change).</summary>
    public static bool HadContent(IEnumerable<FinancialPlanRevision> history) => history.Any(r =>
        r.Kind == FinancialPlanRevisionKind.Approved
        || r.Action is FinancialPlanChangeAction.TemplateChanged or FinancialPlanChangeAction.MonthChanged);
}

/// <summary>
/// A history record (ADR-0024 §1, #114): an approved revision made before #114 (frozen parameters and expansion, read as stored)
/// or an automatic Change record (action, plan version, the definition after the change with the context of its sources and
/// what changed in the plan itself). Old deep links ?revision=N open the same record.
/// </summary>
public sealed record SavedFinancialPlanRevisionDto(
    Guid FinancialPlanId,
    int Number,
    FinancialPlanRevisionKind Kind,
    FinancialPlanChangeAction? Action,
    int? PlanVersion,
    DateTimeOffset RecordedAt,
    DateTimeOffset? ApprovedAt,
    DateOnly AsOf,
    FinancialPlanDefinitionView Parameters,
    JsonElement? Changes,
    FinancialPlanExpansionView? Expansion)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static SavedFinancialPlanRevisionDto FromDomain(FinancialPlanRevision revision) => new(
        revision.FinancialPlanId.Value,
        revision.Number,
        revision.Kind,
        revision.Action,
        revision.PlanVersion,
        revision.RecordedAt,
        revision.ApprovedAt,
        revision.AsOf,
        JsonSerializer.Deserialize<FinancialPlanDefinitionView>(revision.ParametersJson, Json)!,
        revision.ChangesJson is null ? null : JsonDocument.Parse(revision.ChangesJson).RootElement.Clone(),
        revision.ExpansionJson is null ? null : JsonSerializer.Deserialize<FinancialPlanExpansionView>(revision.ExpansionJson, Json));
}

// ---- Shared: references, availability, definitions ----

/// <summary>
/// Checks the sources of plan entries through the owners' ports (ADR-0001) and resolves their availability: a new reference
/// must exist and be usable (planned transaction not deleted; loan not cancelled; fund active; expense category active;
/// everyday types — active expense types); a reference already in the plan may stay after its source became unavailable — it
/// is then shown explicitly as unavailable (ADR-0020 §5). Everyday assignments of a month must not overlap by type with each
/// other nor with the linked budget categories.
/// </summary>
/// <summary>
/// #126/#127: one queue of the same debts and one saving per goal over all open plans — the plans of the other scope covering the same
/// months must not have a debt repayment item (or a saving for the same goal) in a month where the plan has one (409). Symmetric
/// (critic M4): a legacy «Fund» link of a goal is checked against the savings of the other plans too, whichever was saved first. An item
/// of 0 skips its month (ADR-0027 §5) and is no conflict — for debts and goals alike. The plans of the same scope never overlap
/// (ADR-0024 §2). Called under the period lock.
/// </summary>
public static class FinancialPlanFundBudgets
{
    public const string DebtRepaymentName = "Погашение долгов";

    /// <summary>Whether saving <paramref name="entries"/> needs the cross-plan check (and so the period lock): a budget item or a fund link.</summary>
    public static bool HasAny(IEnumerable<FinancialPlanEntry> entries) =>
        entries.Any(e => (e.IsFundBudget || e.Kind == FinancialPlanItemKind.Fund) && !e.Excluded);

    /// <summary>A debt repayment / goal saving that plans something this month (0 — skipped, critic M4).</summary>
    private static bool Plans(FinancialPlanEntry e) => e.IsFundBudget && !e.Excluded && e.Amount > 0m;

    public static async Task EnsureNoConflictAsync(
        IFinancialPlanRepository repository, FinancialPlan plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var months = plan.ResolveAll()
            .Where(m => !FinancialPlan.IsClosed(m.Month, asOf) && m.Entries.Any(e => e.IsFundBudget || e.Kind == FinancialPlanItemKind.Fund))
            .ToList();
        if (months.Count == 0)
        {
            return;
        }

        var others = (await repository.ListOpenAsync(plan.PeriodFrom, plan.PeriodTo, cancellationToken)).Where(p => p.Id != plan.Id).ToList();
        foreach (var month in months)
        {
            var debt = month.Entries.Any(e => e.Kind == FinancialPlanItemKind.DebtRepayment && Plans(e));
            var savings = month.Entries.Where(e => e.Kind == FinancialPlanItemKind.GoalSaving && Plans(e)).Select(e => e.SourceId).ToHashSet();
            var links = month.Entries.Where(e => e.Kind == FinancialPlanItemKind.Fund && !e.Excluded).Select(e => e.SourceId).ToHashSet();
            foreach (var other in others.Where(o => o.CoversMonth(month.Month)))
            {
                var theirs = other.Resolve(month.Month).Entries;
                if (debt && theirs.Any(e => e.Kind == FinancialPlanItemKind.DebtRepayment && Plans(e)))
                {
                    throw new FinancialPlanFundBudgetConflictException(
                        $"В {month.Month:yyyy-MM} погашение долгов уже запланировано в плане «{other.Name}» — очередь одних и тех же долгов задаётся в одном плане.");
                }

                // Our saving against their saving or legacy link; our legacy link against their saving (either order, critic M4).
                if (theirs.Any(e => !e.Excluded && ((e.Kind == FinancialPlanItemKind.GoalSaving && Plans(e) && (savings.Contains(e.SourceId) || links.Contains(e.SourceId)))
                                                    || (e.Kind == FinancialPlanItemKind.Fund && savings.Contains(e.SourceId)))))
                {
                    throw new FinancialPlanFundBudgetConflictException(
                        $"В {month.Month:yyyy-MM} эта цель уже есть в плане «{other.Name}» — накопление на неё задаётся в одном плане.");
                }
            }
        }
    }
}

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

            if (entry.IsFundBudget && entry.CurrencyId is { } budgetCurrency
                && !plan.ResolveAll().SelectMany(m => m.Entries).Any(k => k.CurrencyId == budgetCurrency)
                && budgetCurrency != plan.CurrencyId.Value
                && await currencyLookup.GetAsync(new CurrencyId(budgetCurrency), cancellationToken) is null)
            {
                throw new FinancialPlanEntryInvalidException("Валюта статьи не найдена среди активных.");
            }

            if (known.Contains(entry.Key) || entry.Kind == FinancialPlanItemKind.DebtRepayment)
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
                case FinancialPlanItemKind.GoalSaving:
                    // #127: only an existing active Goal fund; the plan never creates or changes it.
                    var goal = await fundLookup.GetAsync(new FundId(entry.SourceId), cancellationToken)
                        ?? throw new FinancialPlanEntryInvalidException("Цель не найдена.");
                    if (!goal.IsActive)
                    {
                        throw new FinancialPlanEntryInvalidException($"Фонд «{goal.Name}» закрыт.");
                    }

                    if (goal.Kind != "Goal")
                    {
                        throw new FinancialPlanEntryInvalidException($"Фонд «{goal.Name}» — не накопление: выберите цель с типом «Накопление».");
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

    /// <summary>
    /// The definition of a plan for Reporting; with <paramref name="withSources"/> — names and availability of the sources. Every
    /// month carries the override flag of its entries and the references excluded in it (#115/#116). <paramref name="historyDirections"/>
    /// — the direction of a deleted planned transaction read from the history of the plan (ADR-0024 §3, #115); used only when the
    /// source itself cannot tell it.
    /// </summary>
    public async Task<FinancialPlanDefinitionView> DefinitionAsync(
        FinancialPlan plan, bool withSources, CancellationToken cancellationToken,
        IReadOnlyDictionary<Guid, string>? historyDirections = null)
    {
        var months = plan.ResolveAll();
        var overrides = plan.Overrides().ToDictionary(m => m.Month, m => m.Entries);
        var excluded = months.ToDictionary(
            m => m.Month,
            m => (IReadOnlyList<FinancialPlanEntry>)(overrides.GetValueOrDefault(m.Month) ?? []).Where(e => e.Excluded).ToList());
        var (sources, directions) = withSources
            ? await ResolveSourcesAsync(months.SelectMany(m => m.Entries).Concat(excluded.Values.SelectMany(e => e)), cancellationToken)
            : ([], []);

        FinancialPlanEntryView View(FinancialPlanEntry e, bool hasOverride)
        {
            var hasSource = sources.TryGetValue(e.Key, out var source);
            return new FinancialPlanEntryView(
                (FinancialPlanEntryKind)(int)e.Kind, e.SourceId, hasSource ? source.Name : e.Name, e.Amount, e.Types)
            {
                CurrencyId = e.CurrencyId,
                UnavailableReason = hasSource ? source.Unavailable : null,
                Direction = e.Kind == FinancialPlanItemKind.PlannedTransaction
                    ? directions.GetValueOrDefault(e.SourceId) ?? historyDirections?.GetValueOrDefault(e.SourceId)
                    : null,
                HasOverride = hasOverride,
            };
        }

        return new FinancialPlanDefinitionView(
            plan.Id.Value, plan.Name, plan.PeriodFrom, plan.PeriodTo, plan.CurrencyId,
            plan.Scope == FinancialPlanScope.IncludedInTotal ? FinancialPlanScopeKind.IncludedInTotal : FinancialPlanScopeKind.SpendableIncluded,
            plan.Status.ToString(), plan.Version,
            months.Select(m =>
            {
                var monthOverrides = overrides.GetValueOrDefault(m.Month) ?? [];
                return new FinancialPlanMonthView(
                    m.Month,
                    m.Entries.Select(e => View(e, monthOverrides.Any(o => o.Key == e.Key))).ToList())
                {
                    Excluded = excluded[m.Month].Select(e => View(e, true)).ToList(),
                };
            }).ToList());
    }

    /// <summary>The current names of the sources of <paramref name="entries"/> (an everyday assignment — its own name).</summary>
    public async Task<IReadOnlyDictionary<(FinancialPlanItemKind, Guid), string?>> NamesAsync(
        IEnumerable<FinancialPlanEntry> entries, CancellationToken cancellationToken)
    {
        var list = entries.ToList();
        var (sources, _) = await ResolveSourcesAsync(list, cancellationToken);
        return list.DistinctBy(e => e.Key).ToDictionary(
            e => e.Key, e => sources.TryGetValue(e.Key, out var source) ? source.Name : e.Name);
    }

    private async Task<(Dictionary<(FinancialPlanItemKind, Guid), (string Name, string? Unavailable)> Sources, Dictionary<Guid, string> Directions)>
        ResolveSourcesAsync(IEnumerable<FinancialPlanEntry> entries, CancellationToken cancellationToken)
    {
        var sources = new Dictionary<(FinancialPlanItemKind, Guid), (string Name, string? Unavailable)>();
        // Release blocker #98: the direction of a planned transaction, read from the source (a deleted one has none).
        var directions = new Dictionary<Guid, string>();
        IReadOnlyList<ExpenseCategoryMembership>? categories = null;
        foreach (var entry in entries.Where(e => e.Kind != FinancialPlanItemKind.Everyday).DistinctBy(e => e.Key))
        {
            sources[entry.Key] = entry.Kind switch
            {
                FinancialPlanItemKind.DebtRepayment => (FinancialPlanFundBudgets.DebtRepaymentName, null),
                FinancialPlanItemKind.GoalSaving => await fundLookup.GetAsync(new FundId(entry.SourceId), cancellationToken) is { } goal
                    ? (goal.Name, !goal.IsActive ? "Фонд закрыт" : goal.Kind != "Goal" ? "Фонд больше не накопление" : null)
                    : ("Цель", "Фонд удалён"),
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

        return (sources, directions);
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

// ---- History and views ----

/// <summary>
/// The automatic history of a plan (ADR-0024 §1–2, #114): one immutable Change record per successful change, written into the
/// same unit of work as the change (one transaction of the command). The record stores the definition after the change with the
/// context of its sources and what changed in the plan itself — the amounts of other aggregates are not copied.
/// </summary>
public sealed class FinancialPlanHistory(IFinancialPlanRepository repository, FinancialPlanReferences references)
{
    private static readonly JsonSerializerOptions Json = SavedFinancialPlanRevisionDto.Json;

    public async Task RecordAsync(
        FinancialPlan plan, FinancialPlanChangeAction action, BusinessDateContext clock, JsonObject? changes, CancellationToken cancellationToken)
    {
        var definition = await references.DefinitionAsync(plan, withSources: true, cancellationToken);
        // The Created record takes number 1 set by FinancialPlan.Create; every later change takes the next number.
        var number = action == FinancialPlanChangeAction.Created ? plan.LatestRevision : plan.NextHistoryNumber();
        repository.AddRevision(FinancialPlanRevision.Change(
            plan.Id, number, action, plan.Version, clock.UtcNow, clock.Today,
            JsonSerializer.Serialize(definition, Json),
            changes?.ToJsonString(Json)));
    }

    /// <summary>{field: {from, to}} of the changed parameters.</summary>
    public static JsonObject ParameterChanges(IEnumerable<(string Field, object? From, object? To)> fields)
    {
        var result = new JsonObject();
        foreach (var (field, from, to) in fields.Where(f => !Equals(f.From, f.To)))
        {
            result[field] = new JsonObject { ["from"] = JsonValue(from), ["to"] = JsonValue(to) };
        }

        return result;
    }

    /// <summary>The entries that differ between <paramref name="before"/> and <paramref name="after"/>: {kind, sourceId, name, before, after}.</summary>
    public async Task<JsonArray> EntryChangesAsync(
        IReadOnlyList<FinancialPlanEntry> before, IReadOnlyList<FinancialPlanEntry> after, CancellationToken cancellationToken)
    {
        var beforeByKey = before.ToDictionary(e => e.Key);
        var afterByKey = after.ToDictionary(e => e.Key);
        var changed = before.Select(e => e.Key).Concat(after.Select(e => e.Key)).Distinct()
            .Where(key => !(beforeByKey.TryGetValue(key, out var b) && afterByKey.TryGetValue(key, out var a) && b.SameAs(a)))
            .ToList();
        var names = await references.NamesAsync(
            changed.Select(key => afterByKey.GetValueOrDefault(key) ?? beforeByKey[key]), cancellationToken);
        var result = new JsonArray();
        foreach (var key in changed)
        {
            result.Add(new JsonObject
            {
                ["kind"] = key.Item1.ToString(),
                ["sourceId"] = key.Item2.ToString(),
                ["name"] = names.GetValueOrDefault(key),
                ["before"] = beforeByKey.TryGetValue(key, out var b) ? Entry(b) : null,
                ["after"] = afterByKey.TryGetValue(key, out var a) ? Entry(a) : null,
            });
        }

        return result;
    }

    private static JsonObject Entry(FinancialPlanEntry e) => new()
    {
        ["name"] = e.Name,
        ["amount"] = e.Amount?.ToString(CultureInfo.InvariantCulture),
        ["operationTypeIds"] = new JsonArray(e.Types.Select(t => (JsonNode?)t.ToString()).ToArray()),
        ["excluded"] = e.Excluded,
    };

    private static JsonNode? JsonValue(object? value) => value switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        CurrencyId c => c.Value.ToString(),
        _ => value.ToString(),
    };
}

/// <summary>Builds <see cref="SavedFinancialPlanDto"/> with the history and the legacy overlaps of the plan.</summary>
public sealed class FinancialPlanViews(IFinancialPlanRepository repository)
{
    public async Task<SavedFinancialPlanDto> ToDtoAsync(FinancialPlan plan, DateOnly asOf, CancellationToken cancellationToken)
    {
        var history = await repository.ListRevisionsAsync(plan.Id, cancellationToken);
        var overlaps = plan.OccupiesPeriod
            ? await repository.ListPeriodConflictsAsync(plan.Id, plan.Scope, plan.PeriodFrom, plan.PeriodTo, cancellationToken)
            : [];
        return SavedFinancialPlanDto.FromDomain(plan, asOf, history, SavedFinancialPlanDto.HadContent(history), overlaps);
    }
}

// ---- Commands ----

/// <summary>POST /financial-plans: an open plan of 1–12 full calendar months, at once available for plan/fact.</summary>
public sealed record CreateFinancialPlanCommand(string? Name, DateOnly From, DateOnly To, Guid CurrencyId, FinancialPlanScope Scope)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class CreateFinancialPlanCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    FinancialPlanHistory history,
    FinancialPlanViews views,
    IBusinessDateProvider businessDate) : IRequestHandler<CreateFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(CreateFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var currencyId = new CurrencyId(request.CurrencyId);
        var plan = FinancialPlan.Create(
            FinancialPlanId.New(), request.Name, request.From, request.To, currencyId, request.Scope, clock.Today, clock.UtcNow);
        await references.EnsureCurrencyAsync(currencyId, null, cancellationToken);
        await FinancialPlanLoad.EnsurePeriodFreeAsync(repository, plan, cancellationToken);
        repository.Add(plan);
        await history.RecordAsync(plan, FinancialPlanChangeAction.Created, clock, null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await views.ToDtoAsync(plan, clock.Today, cancellationToken);
    }
}

/// <summary>
/// PATCH /financial-plans/{id}: a missing field is unchanged; the period, currency and scope only while the plan is empty and has
/// no closed month (ADR-0024 §2, #114).
/// </summary>
public sealed record UpdateFinancialPlanCommand(
    Guid Id, int Version, string? Name, DateOnly? From, DateOnly? To, Guid? CurrencyId, FinancialPlanScope? Scope)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class UpdateFinancialPlanCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    FinancialPlanHistory history,
    FinancialPlanViews views,
    IBusinessDateProvider businessDate) : IRequestHandler<UpdateFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(UpdateFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        if (request.From is not null || request.To is not null || request.Scope is not null)
        {
            // Lock order (ADR-0024 §2): the key of plan periods first, then the plan row.
            await repository.AcquirePeriodLockAsync(cancellationToken);
        }

        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var currencyId = request.CurrencyId is { } c ? new CurrencyId(c) : plan.CurrencyId;
        await references.EnsureCurrencyAsync(currencyId, plan.CurrencyId, cancellationToken);
        var before = (plan.Name, plan.PeriodFrom, plan.PeriodTo, plan.CurrencyId, plan.Scope);
        var hadContent = await repository.HadContentAsync(plan.Id, cancellationToken);
        var changed = plan.ChangeParameters(
            request.Name, request.From ?? plan.PeriodFrom, request.To ?? plan.PeriodTo, currencyId, request.Scope ?? plan.Scope,
            clock.Today, clock.UtcNow, hadContent);
        if (changed)
        {
            if (before.PeriodFrom != plan.PeriodFrom || before.PeriodTo != plan.PeriodTo || before.Scope != plan.Scope)
            {
                await FinancialPlanLoad.EnsurePeriodFreeAsync(repository, plan, cancellationToken);
            }

            await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
            if (before.PeriodFrom != plan.PeriodFrom || before.PeriodTo != plan.PeriodTo || before.Scope != plan.Scope)
            {
                // Critic M4: a wider period or another scope may meet the budget items of another plan (the period lock is held).
                await FinancialPlanFundBudgets.EnsureNoConflictAsync(repository, plan, clock.Today, cancellationToken);
            }

            await history.RecordAsync(plan, FinancialPlanChangeAction.ParametersChanged, clock, FinancialPlanHistory.ParameterChanges(
            [
                ("name", before.Name, plan.Name),
                ("from", before.PeriodFrom, plan.PeriodFrom),
                ("to", before.PeriodTo, plan.PeriodTo),
                ("currencyId", before.CurrencyId, plan.CurrencyId),
                ("scope", before.Scope, plan.Scope),
            ]), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await views.ToDtoAsync(plan, clock.Today, cancellationToken);
    }
}

/// <summary>PUT /financial-plans/{id}/template: the template from the current month on (closed months unchanged).</summary>
public sealed record SetFinancialPlanTemplateCommand(Guid Id, int Version, IReadOnlyList<FinancialPlanEntry> Entries)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class SetFinancialPlanTemplateCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    FinancialPlanHistory history,
    FinancialPlanViews views,
    IBusinessDateProvider businessDate) : IRequestHandler<SetFinancialPlanTemplateCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(SetFinancialPlanTemplateCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var entries = request.Entries.Select(FinancialPlan.Normalize).ToList();
        if (FinancialPlanFundBudgets.HasAny(entries))
        {
            // #126: one queue over the open plans — serialized by the key of plan periods (lock order: the key first, ADR-0024 §2).
            await repository.AcquirePeriodLockAsync(cancellationToken);
        }

        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        await references.EnsureEntriesAsync(plan, entries, cancellationToken);
        var editFrom = plan.EditFrom(clock.Today);
        var before = plan.WorkingTemplate(clock.Today);
        if (plan.SetTemplate(entries, clock.Today, clock.UtcNow))
        {
            await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
            await FinancialPlanFundBudgets.EnsureNoConflictAsync(repository, plan, clock.Today, cancellationToken);
            await history.RecordAsync(plan, FinancialPlanChangeAction.TemplateChanged, clock, new JsonObject
            {
                ["effectiveFrom"] = editFrom.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                ["entries"] = await history.EntryChangesAsync(before, plan.WorkingTemplate(clock.Today), cancellationToken),
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await views.ToDtoAsync(plan, clock.Today, cancellationToken);
    }
}

/// <summary>PUT /financial-plans/{id}/months/{month}: the overrides of one month that is not closed.</summary>
public sealed record SetFinancialPlanMonthCommand(Guid Id, int Version, DateOnly Month, IReadOnlyList<FinancialPlanEntry> Entries)
    : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class SetFinancialPlanMonthCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanReferences references,
    FinancialPlanHistory history,
    FinancialPlanViews views,
    IBusinessDateProvider businessDate) : IRequestHandler<SetFinancialPlanMonthCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(SetFinancialPlanMonthCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var entries = request.Entries.Select(FinancialPlan.Normalize).ToList();
        if (FinancialPlanFundBudgets.HasAny(entries))
        {
            await repository.AcquirePeriodLockAsync(cancellationToken);
        }

        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        await references.EnsureEntriesAsync(plan, entries, cancellationToken);
        var before = OverridesOf(plan, request.Month);
        if (plan.SetMonth(request.Month, entries, clock.Today, clock.UtcNow))
        {
            await references.EnsureNoOverlapAsync(plan, clock.Today, cancellationToken);
            await FinancialPlanFundBudgets.EnsureNoConflictAsync(repository, plan, clock.Today, cancellationToken);
            await history.RecordAsync(plan, FinancialPlanChangeAction.MonthChanged, clock, new JsonObject
            {
                ["month"] = request.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                ["entries"] = await history.EntryChangesAsync(before, OverridesOf(plan, request.Month), cancellationToken),
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await views.ToDtoAsync(plan, clock.Today, cancellationToken);
    }

    private static IReadOnlyList<FinancialPlanEntry> OverridesOf(FinancialPlan plan, DateOnly month) =>
        plan.Overrides().FirstOrDefault(o => o.Month == month)?.Entries ?? [];
}

/// <summary>POST /financial-plans/{id}/archive: frees the period; the plan no longer affects the forecast and the daily limit.</summary>
public sealed record ArchiveFinancialPlanCommand(Guid Id, int Version) : IRequest<SavedFinancialPlanDto>, ICommand<SavedFinancialPlanDto>;

public sealed class ArchiveFinancialPlanCommandHandler(
    IFinancialPlanRepository repository,
    IPlanningUnitOfWork unitOfWork,
    FinancialPlanHistory history,
    FinancialPlanViews views,
    IBusinessDateProvider businessDate) : IRequestHandler<ArchiveFinancialPlanCommand, SavedFinancialPlanDto>
{
    public async Task<SavedFinancialPlanDto> Handle(ArchiveFinancialPlanCommand request, CancellationToken cancellationToken)
    {
        var clock = await businessDate.GetAsync(cancellationToken);
        var plan = await FinancialPlanLoad.ForUpdateAsync(repository, request.Id, request.Version, cancellationToken);
        var status = plan.Status;
        plan.Archive(clock.UtcNow);
        await history.RecordAsync(plan, FinancialPlanChangeAction.Archived, clock, FinancialPlanHistory.ParameterChanges(
            [("status", status, plan.Status)]), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await views.ToDtoAsync(plan, clock.Today, cancellationToken);
    }
}

/// <summary>DELETE /financial-plans/{id}?version=: only an archived plan (its history is kept).</summary>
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

    /// <summary>
    /// ADR-0024 §2: under the lock of plan periods (taken here; re-entrant), no other open plan of the scope may occupy a month
    /// of the period — 409 naming the plans and months. The trigger of the database guards the same rule past the application.
    /// </summary>
    public static async Task EnsurePeriodFreeAsync(IFinancialPlanRepository repository, FinancialPlan plan, CancellationToken cancellationToken)
    {
        await repository.AcquirePeriodLockAsync(cancellationToken);
        var conflicts = await repository.ListPeriodConflictsAsync(plan.Id, plan.Scope, plan.PeriodFrom, plan.PeriodTo, cancellationToken);
        if (conflicts.Count > 0)
        {
            throw new FinancialPlanPeriodOverlapException(conflicts);
        }
    }
}

// ---- Queries ----

public sealed record GetSavedFinancialPlanQuery(Guid Id) : IRequest<SavedFinancialPlanDto?>, IQuery<SavedFinancialPlanDto?>;

public sealed class GetSavedFinancialPlanQueryHandler(IFinancialPlanRepository repository, FinancialPlanViews views, IBusinessDateProvider businessDate)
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
        return await views.ToDtoAsync(plan, asOf, cancellationToken);
    }
}

/// <summary>The list: no history headers (empty), with isEmpty, parametersEditable and the legacy overlaps of every open plan.</summary>
public sealed record ListSavedFinancialPlansQuery : IRequest<IReadOnlyList<SavedFinancialPlanDto>>, IQuery<IReadOnlyList<SavedFinancialPlanDto>>;

public sealed class ListSavedFinancialPlansQueryHandler(IFinancialPlanRepository repository, IBusinessDateProvider businessDate)
    : IRequestHandler<ListSavedFinancialPlansQuery, IReadOnlyList<SavedFinancialPlanDto>>
{
    public async Task<IReadOnlyList<SavedFinancialPlanDto>> Handle(ListSavedFinancialPlansQuery request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        var plans = await repository.ListAsync(cancellationToken);
        var withContent = await repository.ListIdsWithContentAsync(cancellationToken);
        var open = plans.Where(p => p.OccupiesPeriod).ToList();
        return plans.Select(p => SavedFinancialPlanDto.FromDomain(
                p, asOf, [], withContent.Contains(p.Id),
                p.OccupiesPeriod
                    ? open.Where(o => o.Id != p.Id && o.Scope == p.Scope && o.PeriodFrom <= p.PeriodTo && o.PeriodTo >= p.PeriodFrom)
                        .Select(o => FinancialPlanPeriods.Conflict(o, p.PeriodFrom, p.PeriodTo)).ToList()
                    : []))
            .ToList();
    }
}

/// <summary>GET /financial-plans/{id}/revisions/{number}: a history record of either kind (old deep links open the same record).</summary>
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

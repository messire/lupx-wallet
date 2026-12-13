using System.Text.Json;
using System.Text.Json.Serialization;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>Lifecycle of a <see cref="FinancialPlan"/> (ADR-0020 §5).</summary>
public enum FinancialPlanStatus
{
    Draft,
    Active,
    Archived,
}

/// <summary>Scope of a financial plan — the operational scopes of Reporting (ADR-0020 §3; no Wallets subset).</summary>
public enum FinancialPlanScope
{
    SpendableIncluded,
    IncludedInTotal,
}

/// <summary>
/// What an entry of the plan refers to (ADR-0020 §5): an existing planned transaction, loan, fund or the limit of an expense
/// category of Budgeting (the limit itself stays in Budgeting, never copied), or an everyday assignment with its own amount and
/// an explicit set of expense operation types.
/// </summary>
public enum FinancialPlanItemKind
{
    PlannedTransaction,
    Loan,
    Fund,
    BudgetCategory,
    Everyday,
}

/// <summary>
/// One entry of the month template or of a month override. Identity — (<see cref="Kind"/>, <see cref="SourceId"/>): the id of the
/// referenced planned transaction / loan / fund / expense category, or the key of an everyday assignment. Only an everyday
/// assignment has a name, an amount (plan currency) and operation types. <see cref="Excluded"/> — only in an override: the
/// source does not take part in that month.
/// </summary>
public sealed record FinancialPlanEntry(
    FinancialPlanItemKind Kind,
    Guid SourceId,
    string? Name = null,
    decimal? Amount = null,
    IReadOnlyList<Guid>? OperationTypeIds = null,
    bool Excluded = false)
{
    public (FinancialPlanItemKind Kind, Guid SourceId) Key => (Kind, SourceId);

    public IReadOnlyList<Guid> Types => OperationTypeIds ?? [];

    /// <summary>Same parameters (types compared as sets).</summary>
    public bool SameAs(FinancialPlanEntry other) =>
        Kind == other.Kind && SourceId == other.SourceId && Name == other.Name && Amount == other.Amount
        && Excluded == other.Excluded && Types.ToHashSet().SetEquals(other.Types);
}

/// <summary>A resolved month of the plan: the entries in force (template version, then the override of the month).</summary>
public sealed record FinancialPlanMonth(DateOnly Month, IReadOnlyList<FinancialPlanEntry> Entries);

/// <summary>
/// FinancialPlan aggregate (ADR-0020 §5, R4): a saved plan of 1–12 full calendar months in one currency and scope. Stores
/// intentions and parameters only — never computed balances; it changes no actual entity (no payment, no reserve). The month
/// template is versioned by month: an edit takes effect from the current month on (or from the first month of a future plan),
/// closed months (their last day before asOf) keep the version they had. A month override replaces the template entry of the
/// same source in that month only; a regular source is one entry, not one per month. Optimistic concurrency —
/// <see cref="Version"/>, incremented by every change.
/// </summary>
public sealed class FinancialPlan : AggregateRoot<FinancialPlanId>
{
    public const int NameMaxLength = 200;
    public const int MaxMonths = 12;

    /// <summary>12 calendar months with a leap year (ADR-0017 §2).</summary>
    public const int MaxPeriodDays = 366;

    /// <summary>The latest allowed end: asOf + 731 days (ADR-0017 §2, the horizon of the read model).</summary>
    public const int MaxHorizonDays = 731;

    /// <summary>Entries of the template or of one month.</summary>
    public const int MaxEntries = 100;

    /// <summary>Operation types of one everyday assignment.</summary>
    public const int MaxTypes = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Name { get; private set; } = string.Empty;

    /// <summary>First day of the first month.</summary>
    public DateOnly PeriodFrom { get; private set; }

    /// <summary>Last day of the last month.</summary>
    public DateOnly PeriodTo { get; private set; }

    public CurrencyId CurrencyId { get; private set; }
    public FinancialPlanScope Scope { get; private set; }
    public FinancialPlanStatus Status { get; private set; }

    /// <summary>Optimistic concurrency token: every change increments it; a command names the version it was based on.</summary>
    public int Version { get; private set; }

    /// <summary>Number of the latest approved revision (baseline); 0 — never approved.</summary>
    public int LatestRevision { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>Template versions (jsonb): entries with the first month they are in force from.</summary>
    public string TemplateJson { get; private set; } = "[]";

    /// <summary>Month overrides (jsonb): entries with their month.</summary>
    public string OverridesJson { get; private set; } = "[]";

    public bool IsDeleted => DeletedAt is not null;

    private FinancialPlan()
    {
        // EF Core only.
    }

    public static FinancialPlan Create(
        FinancialPlanId id, string? name, DateOnly from, DateOnly to, CurrencyId currencyId, FinancialPlanScope scope,
        DateOnly asOf, DateTimeOffset now)
    {
        ValidatePeriod(from, to, asOf);
        var plan = new FinancialPlan
        {
            Id = id,
            Name = NormalizeName(name),
            PeriodFrom = from,
            PeriodTo = to,
            CurrencyId = currencyId,
            Scope = scope,
            Status = FinancialPlanStatus.Draft,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        plan.Raise(new FinancialPlanCreated(id));
        return plan;
    }

    /// <summary>
    /// ADR-0020 §5: inclusive from/to of 1–12 full calendar months, at most 366 days, the end not later than asOf + 731 days
    /// (ADR-0017 §2). Any other range is a matter of the read model (GET /reporting/financial-plan), not of a saved plan.
    /// </summary>
    public static void ValidatePeriod(DateOnly from, DateOnly to, DateOnly asOf)
    {
        if (from > to)
        {
            throw new FinancialPlanPeriodInvalidException("Начало периода плана не может быть позже его конца.");
        }

        if (from.Day != 1)
        {
            throw new FinancialPlanPeriodInvalidException("План начинается с первого дня месяца.");
        }

        if (to != MonthEnd(to))
        {
            throw new FinancialPlanPeriodInvalidException("План заканчивается последним днём месяца.");
        }

        var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        if (months > MaxMonths || to.DayNumber - from.DayNumber + 1 > MaxPeriodDays)
        {
            throw new FinancialPlanPeriodInvalidException($"План — от 1 до {MaxMonths} полных календарных месяцев (не больше {MaxPeriodDays} дней).");
        }

        if (to > asOf.AddDays(MaxHorizonDays))
        {
            throw new FinancialPlanPeriodInvalidException(
                $"Конец плана не может быть позже {asOf.AddDays(MaxHorizonDays):yyyy-MM-dd} (сегодня + {MaxHorizonDays} дней).");
        }
    }

    public static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);

    public static DateOnly MonthEnd(DateOnly date) => MonthStart(date).AddMonths(1).AddDays(-1);

    /// <summary>The first days of the months of the period.</summary>
    public IReadOnlyList<DateOnly> Months()
    {
        var list = new List<DateOnly>();
        for (var m = PeriodFrom; m <= PeriodTo; m = m.AddMonths(1))
        {
            list.Add(m);
        }

        return list;
    }

    /// <summary>A month is closed when its last day is before asOf: its assignments are not rewritten.</summary>
    public static bool IsClosed(DateOnly month, DateOnly asOf) => MonthEnd(month) < asOf;

    /// <summary>The first month an edit of the template takes effect from: max(first month, month of asOf).</summary>
    public DateOnly EditFrom(DateOnly asOf)
    {
        var current = MonthStart(asOf);
        return current > PeriodFrom ? current : PeriodFrom;
    }

    public bool CoversMonth(DateOnly date) => date >= PeriodFrom && date <= PeriodTo;

    /// <summary>409 when the command was based on another version (someone changed the plan in between).</summary>
    public void EnsureVersion(int expected)
    {
        EnsureNotDeleted();
        if (expected != Version)
        {
            throw new FinancialPlanVersionConflictException(Version);
        }
    }

    /// <summary>
    /// PATCH: the name changes in any state except deleted; the period, currency and scope — only in a draft (an active or
    /// archived plan keeps them, 409).
    /// </summary>
    public void ChangeParameters(
        string? name, DateOnly from, DateOnly to, CurrencyId currencyId, FinancialPlanScope scope, DateOnly asOf, DateTimeOffset now)
    {
        EnsureNotDeleted();
        var newName = name is null ? Name : NormalizeName(name);
        var baseChanged = from != PeriodFrom || to != PeriodTo || currencyId != CurrencyId || scope != Scope;
        if (baseChanged)
        {
            if (Status != FinancialPlanStatus.Draft)
            {
                throw new FinancialPlanNotDraftException();
            }

            ValidatePeriod(from, to, asOf);
        }

        if (!baseChanged && newName == Name)
        {
            return;
        }

        if (from != PeriodFrom || to != PeriodTo)
        {
            // A draft only: the working template stays in force from the first editable month of the new period; overrides
            // outside the new period are dropped. It is read within the old period (review of PR #106: a period moved
            // earlier than the old start read the template before any version took effect and erased it).
            var readAt = MaxMonth(MaxMonth(from, MonthStart(asOf)), PeriodFrom);
            var working = WorkingTemplateAt(readAt > PeriodTo ? MonthStart(PeriodTo) : readAt);
            PeriodFrom = from;
            PeriodTo = to;
            var editFrom = EditFrom(asOf);
            WriteTemplate(working.Select(e => new TemplateVersion(e, editFrom)).ToList());
            WriteOverrides(ReadOverrides().Where(o => CoversMonth(o.Month)).ToList());
        }

        Name = newName;
        CurrencyId = currencyId;
        Scope = scope;
        Touch(now);
        Raise(new FinancialPlanUpdated(Id));
    }

    /// <summary>
    /// Replaces the month template from <see cref="EditFrom"/> on (ADR-0020 §5: an edit changes the current and future months,
    /// closed months are not rewritten). Unchanged entries keep their versions; a removed entry is excluded from that month on.
    /// </summary>
    public void SetTemplate(IReadOnlyList<FinancialPlanEntry> entries, DateOnly asOf, DateTimeOffset now)
    {
        EnsureEditable();
        entries = entries.Select(Normalize).ToList();
        ValidateEntries(entries, allowExcluded: false);
        var editFrom = EditFrom(asOf);
        if (editFrom > PeriodTo)
        {
            throw new FinancialPlanMonthClosedException();
        }

        var versions = ReadTemplate();
        var kept = versions.Where(v => v.EffectiveFrom < editFrom).ToList();
        var result = new List<TemplateVersion>(kept);
        var desired = entries.ToDictionary(e => e.Key);
        var keys = entries.Select(e => e.Key).Concat(versions.Select(v => v.Entry.Key)).Distinct().ToList();
        foreach (var key in keys)
        {
            var prior = kept.Where(v => v.Entry.Key == key).MaxBy(v => v.EffectiveFrom);
            var priorInForce = prior is not null && !prior.Entry.Excluded;
            var current = versions.Where(v => v.Entry.Key == key && v.EffectiveFrom <= editFrom).MaxBy(v => v.EffectiveFrom);
            if (desired.TryGetValue(key, out var entry))
            {
                if (current is not null && !current.Entry.Excluded && current.Entry.SameAs(entry))
                {
                    if (current.EffectiveFrom == editFrom)
                    {
                        result.Add(current);
                    }

                    continue;
                }

                result.Add(new TemplateVersion(entry, editFrom));
            }
            else if (priorInForce)
            {
                result.Add(new TemplateVersion(prior!.Entry with { Excluded = true }, editFrom));
            }
        }

        if (Serialize(result) == TemplateJson)
        {
            return;
        }

        WriteTemplate(result);
        Touch(now);
        Raise(new FinancialPlanTemplateChanged(Id, editFrom));
    }

    /// <summary>
    /// Replaces the overrides of one month (empty — the month follows the template). A closed month is never rewritten (409).
    /// </summary>
    public void SetMonth(DateOnly month, IReadOnlyList<FinancialPlanEntry> entries, DateOnly asOf, DateTimeOffset now)
    {
        EnsureEditable();
        if (month.Day != 1 || !CoversMonth(month))
        {
            throw new FinancialPlanPeriodInvalidException($"Месяц {month:yyyy-MM} не входит в период плана.");
        }

        if (IsClosed(month, asOf))
        {
            throw new FinancialPlanMonthClosedException();
        }

        entries = entries.Select(Normalize).ToList();
        ValidateEntries(entries, allowExcluded: true);
        var others = ReadOverrides().Where(o => o.Month != month).ToList();
        var result = others.Concat(entries.Select(e => new MonthOverride(e, month))).OrderBy(o => o.Month).ToList();
        if (Serialize(result) == OverridesJson)
        {
            return;
        }

        WriteOverrides(result);
        Touch(now);
        Raise(new FinancialPlanMonthChanged(Id, month));
    }

    /// <summary>The entries in force in <paramref name="month"/>: the template version of the month, then its override.</summary>
    public FinancialPlanMonth Resolve(DateOnly month)
    {
        var versions = ReadTemplate();
        var result = new List<FinancialPlanEntry>();
        foreach (var key in versions.Select(v => v.Entry.Key).Distinct())
        {
            var version = versions.Where(v => v.Entry.Key == key && v.EffectiveFrom <= month).MaxBy(v => v.EffectiveFrom);
            if (version is not null && !version.Entry.Excluded)
            {
                result.Add(version.Entry);
            }
        }

        foreach (var o in ReadOverrides().Where(o => o.Month == month))
        {
            var index = result.FindIndex(e => e.Key == o.Entry.Key);
            if (o.Entry.Excluded)
            {
                if (index >= 0)
                {
                    result.RemoveAt(index);
                }

                continue;
            }

            if (index >= 0)
            {
                result[index] = o.Entry;
            }
            else
            {
                result.Add(o.Entry);
            }
        }

        return new FinancialPlanMonth(month, result);
    }

    /// <summary>Every month of the period resolved.</summary>
    public IReadOnlyList<FinancialPlanMonth> ResolveAll() => Months().Select(Resolve).ToList();

    /// <summary>The template in force from <see cref="EditFrom"/> (what an edit starts from); the last month for a closed plan.</summary>
    public IReadOnlyList<FinancialPlanEntry> WorkingTemplate(DateOnly asOf)
    {
        var at = EditFrom(asOf);
        return WorkingTemplateAt(at > PeriodTo ? MonthStart(PeriodTo) : at);
    }

    /// <summary>Overrides of every month, by month.</summary>
    public IReadOnlyList<FinancialPlanMonth> Overrides() =>
        ReadOverrides().GroupBy(o => o.Month).OrderBy(g => g.Key)
            .Select(g => new FinancialPlanMonth(g.Key, g.Select(o => o.Entry).ToList())).ToList();

    /// <summary>Number of stored template entries (versions) — a regular source is one entry, not one per month.</summary>
    public int TemplateEntryCount => ReadTemplate().Count;

    /// <summary>
    /// Draft → Active (ADR-0020 §5). One active plan at a time: the application layer archives the previous one only with an
    /// explicit confirmation, in the same transaction. A plan whose period has ended cannot become active.
    /// </summary>
    public void Activate(DateOnly asOf, DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (Status != FinancialPlanStatus.Draft)
        {
            throw new FinancialPlanStatusConflictException(Status == FinancialPlanStatus.Active
                ? "План уже активен."
                : "Архивный план нельзя активировать — создайте новый.");
        }

        if (PeriodTo < asOf)
        {
            throw new FinancialPlanStatusConflictException("Период плана уже закончился — активировать его нельзя.");
        }

        Status = FinancialPlanStatus.Active;
        ActivatedAt = now;
        Touch(now);
        Raise(new FinancialPlanActivated(Id));
    }

    /// <summary>Draft or Active → Archived. An archived plan does not affect any calculation.</summary>
    public void Archive(DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (Status == FinancialPlanStatus.Archived)
        {
            throw new FinancialPlanStatusConflictException("План уже в архиве.");
        }

        Status = FinancialPlanStatus.Archived;
        ArchivedAt = now;
        Touch(now);
        Raise(new FinancialPlanArchived(Id));
    }

    /// <summary>Approval: the next revision number; the immutable revision itself is stored by the application layer.</summary>
    public int Approve(DateTimeOffset now)
    {
        EnsureEditable();
        LatestRevision++;
        Touch(now);
        Raise(new FinancialPlanApproved(Id, LatestRevision));
        return LatestRevision;
    }

    /// <summary>Soft deletion: a draft or an archived plan; an active plan is archived first (409).</summary>
    public void MarkAsDeleted(DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (Status == FinancialPlanStatus.Active)
        {
            throw new FinancialPlanStatusConflictException("Активный план нельзя удалить — сначала переведите его в архив.");
        }

        DeletedAt = now;
        Touch(now);
        Raise(new FinancialPlanDeleted(Id));
    }

    /// <summary>
    /// Everyday assignments of one month must not overlap by operation type with each other nor with the categories of the
    /// budget limits linked in the same month (ADR-0020 §5: one limit through an explicit link or a disjoint scope). Returns
    /// the text of the first conflict or null.
    /// </summary>
    public static string? FindOverlap(FinancialPlanMonth month, IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>> categoryTypes)
    {
        var owners = new Dictionary<Guid, string>();
        foreach (var entry in month.Entries)
        {
            IEnumerable<Guid> types;
            string label;
            if (entry.Kind == FinancialPlanItemKind.Everyday)
            {
                types = entry.Types;
                label = $"«{entry.Name}»";
            }
            else if (entry.Kind == FinancialPlanItemKind.BudgetCategory && categoryTypes.TryGetValue(entry.SourceId, out var linked))
            {
                types = linked;
                label = "лимит бюджета категории";
            }
            else
            {
                continue;
            }

            foreach (var type in types.Distinct())
            {
                if (owners.TryGetValue(type, out var other))
                {
                    return $"В {month.Month:yyyy-MM} назначения {other} и {label} пересекаются по типу операции — один лимит задаётся один раз.";
                }

                owners[type] = label;
            }
        }

        return null;
    }

    private IReadOnlyList<FinancialPlanEntry> WorkingTemplateAt(DateOnly month)
    {
        var versions = ReadTemplate();
        return versions.Select(v => v.Entry.Key).Distinct()
            .Select(key => versions.Where(v => v.Entry.Key == key && v.EffectiveFrom <= month).MaxBy(v => v.EffectiveFrom))
            .Where(v => v is not null && !v.Entry.Excluded)
            .Select(v => v!.Entry)
            .ToList();
    }

    private static void ValidateEntries(IReadOnlyList<FinancialPlanEntry> entries, bool allowExcluded)
    {
        if (entries.Count > MaxEntries)
        {
            throw new FinancialPlanEntryInvalidException($"Не больше {MaxEntries} назначений.");
        }

        var keys = new HashSet<(FinancialPlanItemKind, Guid)>();
        foreach (var e in entries)
        {
            if (e.SourceId == Guid.Empty)
            {
                throw new FinancialPlanEntryInvalidException("Укажите источник назначения.");
            }

            if (!keys.Add(e.Key))
            {
                throw new FinancialPlanEntryInvalidException("Один источник указан дважды — назначение задаётся один раз.");
            }

            if (e.Excluded)
            {
                if (!allowExcluded)
                {
                    throw new FinancialPlanEntryInvalidException("Исключить источник можно только в отдельном месяце.");
                }

                continue;
            }

            if (e.Kind == FinancialPlanItemKind.Everyday)
            {
                var name = e.Name?.Trim() ?? string.Empty;
                if (name.Length == 0)
                {
                    throw new FinancialPlanEntryInvalidException("Укажите название назначения.");
                }

                if (name.Length > NameMaxLength)
                {
                    throw new FinancialPlanEntryInvalidException($"Название назначения — не длиннее {NameMaxLength} символов.");
                }

                if (e.Amount is not > 0m)
                {
                    throw new FinancialPlanEntryInvalidException("Сумма назначения должна быть положительной.");
                }

                if (e.Types.Count == 0)
                {
                    throw new FinancialPlanEntryInvalidException("Укажите типы расходов назначения.");
                }

                if (e.Types.Count > MaxTypes)
                {
                    throw new FinancialPlanEntryInvalidException($"Не больше {MaxTypes} типов в назначении.");
                }
            }
            else if (e.Name is not null || e.Amount is not null || e.Types.Count > 0)
            {
                throw new FinancialPlanEntryInvalidException(
                    "Сумма, название и типы задаются только у повседневного назначения — у ссылки они берутся из источника.");
            }
        }
    }

    /// <summary>Normalizes an everyday entry (trimmed name, distinct types); a link stays as is.</summary>
    public static FinancialPlanEntry Normalize(FinancialPlanEntry entry) => entry.Kind == FinancialPlanItemKind.Everyday && !entry.Excluded
        ? entry with { Name = entry.Name?.Trim(), OperationTypeIds = entry.Types.Where(t => t != Guid.Empty).Distinct().ToList() }
        : entry with { OperationTypeIds = entry.Types.Count == 0 ? null : entry.OperationTypeIds };

    private void EnsureEditable()
    {
        EnsureNotDeleted();
        if (Status == FinancialPlanStatus.Archived)
        {
            throw new FinancialPlanStatusConflictException("Архивный план не изменяется.");
        }
    }

    private void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new FinancialPlanNotFoundException();
        }
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
    }

    private static DateOnly MaxMonth(DateOnly a, DateOnly b) => a > b ? a : b;

    private static string NormalizeName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new FinancialPlanEntryInvalidException("Укажите название плана.");
        }

        return trimmed.Length > NameMaxLength
            ? throw new FinancialPlanEntryInvalidException($"Название плана — не длиннее {NameMaxLength} символов.")
            : trimmed;
    }

    // ---- jsonb storage ----

    private sealed record TemplateVersion(FinancialPlanEntry Entry, DateOnly EffectiveFrom);

    private sealed record MonthOverride(FinancialPlanEntry Entry, DateOnly Month);

    private sealed record StoredEntry(
        FinancialPlanItemKind Kind, Guid SourceId, string? Name, decimal? Amount, List<Guid>? OperationTypeIds, bool Excluded,
        DateOnly? EffectiveFrom, DateOnly? Month)
    {
        public FinancialPlanEntry ToEntry() => new(Kind, SourceId, Name, Amount, OperationTypeIds, Excluded);

        public static StoredEntry From(FinancialPlanEntry e, DateOnly? effectiveFrom, DateOnly? month) =>
            new(e.Kind, e.SourceId, e.Name, e.Amount, e.OperationTypeIds?.ToList(), e.Excluded, effectiveFrom, month);
    }

    private List<TemplateVersion> ReadTemplate() =>
        (JsonSerializer.Deserialize<List<StoredEntry>>(TemplateJson, Json) ?? [])
        .Select(s => new TemplateVersion(s.ToEntry(), s.EffectiveFrom ?? PeriodFrom)).ToList();

    private List<MonthOverride> ReadOverrides() =>
        (JsonSerializer.Deserialize<List<StoredEntry>>(OverridesJson, Json) ?? [])
        .Select(s => new MonthOverride(s.ToEntry(), s.Month ?? PeriodFrom)).ToList();

    private static string Serialize(List<TemplateVersion> versions) =>
        JsonSerializer.Serialize(versions.Select(v => StoredEntry.From(v.Entry, v.EffectiveFrom, null)).ToList(), Json);

    private static string Serialize(List<MonthOverride> overrides) =>
        JsonSerializer.Serialize(overrides.Select(o => StoredEntry.From(o.Entry, null, o.Month)).ToList(), Json);

    private void WriteTemplate(List<TemplateVersion> versions) => TemplateJson = Serialize(versions);

    private void WriteOverrides(List<MonthOverride> overrides) => OverridesJson = Serialize(overrides);
}

/// <summary>
/// An approved revision of a financial plan (ADR-0020 §5): immutable. <see cref="ParametersJson"/> keeps the assigned
/// parameters (resolved entries of every month), <see cref="ExpansionJson"/> — the expanded planned amounts by month with the
/// date, rates and coverage they were valued at. A later change of a source updates the rolling forecast, never a revision.
/// </summary>
public sealed class FinancialPlanRevision
{
    public Guid Id { get; private set; }
    public FinancialPlanId FinancialPlanId { get; private set; }
    public int Number { get; private set; }
    public DateOnly AsOf { get; private set; }
    public DateTimeOffset ApprovedAt { get; private set; }
    public string ParametersJson { get; private set; } = "{}";
    public string ExpansionJson { get; private set; } = "{}";

    private FinancialPlanRevision()
    {
        // EF Core only.
    }

    public static FinancialPlanRevision Create(
        FinancialPlanId planId, int number, DateOnly asOf, DateTimeOffset approvedAt, string parametersJson, string expansionJson) =>
        new()
        {
            Id = Guid.NewGuid(),
            FinancialPlanId = planId,
            Number = number,
            AsOf = asOf,
            ApprovedAt = approvedAt,
            ParametersJson = parametersJson,
            ExpansionJson = expansionJson,
        };
}

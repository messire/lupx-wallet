using System.Text.Json;
using System.Text.Json.Serialization;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>
/// Lifecycle of a <see cref="FinancialPlan"/> (ADR-0024 §1, #114): an open (created, non-archived) plan works at once — there is
/// no draft, activation or approval; an archived plan frees its period and takes part in no global calculation.
/// </summary>
public enum FinancialPlanStatus
{
    Open,
    Archived,
}

/// <summary>Scope of a financial plan — the operational scopes of Reporting (ADR-0020 §3; no Wallets subset).</summary>
public enum FinancialPlanScope
{
    SpendableIncluded,
    IncludedInTotal,
}

/// <summary>
/// What an entry of the plan refers to (ADR-0020 §5): an existing planned transaction, loan or fund, a limit of the plan for an
/// expense category of Budgeting (#143, ADR-0030: the amount is the plan's own — the category only tells which expenses are
/// compared with it; a limit of a monthly budget is neither read nor written), or an everyday assignment with its own amount and
/// an explicit set of expense operation types.
/// </summary>
public enum FinancialPlanItemKind
{
    PlannedTransaction,
    Loan,
    Fund,
    BudgetCategory,
    Everyday,

    /// <summary>
    /// #126: the common monthly debt repayment budget «Погашение долгов» — its own stable id (<see cref="FinancialPlanEntry.SourceId"/>),
    /// currency and amount per month (0 — skipped in that month); distributed by Reporting over every active Debt fund by priority.
    /// One per month of a plan. No creditor, date, priority or strategy of its own.
    /// </summary>
    DebtRepayment,

    /// <summary>
    /// #127: «Накопление на цель» — the monthly amount (and its currency) the plan assigns to one Goal fund (<see cref="FinancialPlanEntry.SourceId"/>
    /// = the fund id); in its month it replaces the fund's own contribution schedule. Never changes the fund.
    /// </summary>
    GoalSaving,
}

/// <summary>
/// One entry of the month template or of a month override. Identity — (<see cref="Kind"/>, <see cref="SourceId"/>): the id of the
/// referenced planned transaction / loan / fund / expense category, or the key of an everyday assignment. Only an everyday
/// assignment has a name and operation types; an everyday assignment and a category limit (#143) have an amount in the plan
/// currency — of a category limit it may be absent (null: a link made before #143 whose template was never set; never the same as
/// an explicit 0). <see cref="CurrencyId"/> of a category limit — only an amount carried over by the migration of #143 that had no
/// rate to the plan currency (kept in the currency of its budget, converted on reading). <see cref="Excluded"/> — only in an
/// override: the source does not take part in that month.
/// </summary>
public sealed record FinancialPlanEntry(
    FinancialPlanItemKind Kind,
    Guid SourceId,
    string? Name = null,
    decimal? Amount = null,
    IReadOnlyList<Guid>? OperationTypeIds = null,
    bool Excluded = false,
    Guid? CurrencyId = null)
{
    public (FinancialPlanItemKind Kind, Guid SourceId) Key => (Kind, SourceId);

    public IReadOnlyList<Guid> Types => OperationTypeIds ?? [];

    /// <summary>#126/#127: a budget item of the plan with its own amount and currency (debt repayment, goal saving).</summary>
    public bool IsFundBudget => Kind is FinancialPlanItemKind.DebtRepayment or FinancialPlanItemKind.GoalSaving;

    /// <summary>#143: a limit of the plan for an expense category — its amount is the plan's (null — not set).</summary>
    public bool IsCategoryLimit => Kind == FinancialPlanItemKind.BudgetCategory;

    /// <summary>Same parameters (types compared as sets).</summary>
    public bool SameAs(FinancialPlanEntry other) =>
        Kind == other.Kind && SourceId == other.SourceId && Name == other.Name && Amount == other.Amount
        && Excluded == other.Excluded && CurrencyId == other.CurrencyId && Types.ToHashSet().SetEquals(other.Types);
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

    /// <summary>
    /// Number of the latest history record of the plan (ADR-0024 §1, #114: the counter of the automatic history; approved
    /// revisions made before #114 share the numbering). 0 — a plan stored before #114 that was never approved.
    /// </summary>
    public int LatestRevision { get; private set; }

    /// <summary>Historical data only (plans activated before #114): no calculation reads it, no command writes it.</summary>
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

    /// <summary>A non-archived, non-deleted plan occupies every month of its period in its scope (ADR-0024 §2).</summary>
    public bool OccupiesPeriod => Status == FinancialPlanStatus.Open && !IsDeleted;

    /// <summary>No template entry and no month override (ADR-0024 §2, #116: the editor opens by default).</summary>
    public bool IsEmpty => ReadTemplate().Count == 0 && ReadOverrides().Count == 0;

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
            Status = FinancialPlanStatus.Open,
            Version = 1,
            LatestRevision = 1,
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
    /// ADR-0024 §2 (#114): the period, currency and scope may still be corrected — an open plan that is empty (no template entry,
    /// no override), never had entries (<paramref name="hadContent"/>: a TemplateChanged/MonthChanged history record or an
    /// approved revision) and whose first month is not closed. No draft status: the same plan, before it is filled.
    /// </summary>
    public bool ParametersEditable(DateOnly asOf, bool hadContent) =>
        Status == FinancialPlanStatus.Open && !IsDeleted && IsEmpty && !hadContent && !IsClosed(PeriodFrom, asOf);

    /// <summary>
    /// PATCH: the name changes in any state except deleted; the period, currency and scope only while
    /// <see cref="ParametersEditable"/> (409 otherwise: overrides and template versions are never dropped, the currency of
    /// entered amounts never changes its meaning). Returns false for a no-op.
    /// </summary>
    public bool ChangeParameters(
        string? name, DateOnly from, DateOnly to, CurrencyId currencyId, FinancialPlanScope scope, DateOnly asOf, DateTimeOffset now,
        bool hadContent)
    {
        EnsureNotDeleted();
        var newName = name is null ? Name : NormalizeName(name);
        var baseChanged = from != PeriodFrom || to != PeriodTo || currencyId != CurrencyId || scope != Scope;
        if (baseChanged)
        {
            if (!ParametersEditable(asOf, hadContent))
            {
                throw new FinancialPlanParametersLockedException(Status == FinancialPlanStatus.Archived
                    ? "Архивный план не изменяется — период, валюту и область изменить нельзя."
                    : IsClosed(PeriodFrom, asOf) && IsEmpty && !hadContent
                        ? "Первый месяц плана уже закрыт — период, валюту и область изменить нельзя."
                        : "План уже заполнен — период, валюту и область изменить нельзя.");
            }

            ValidatePeriod(from, to, asOf);
        }

        if (!baseChanged && newName == Name)
        {
            return false;
        }

        // An editable plan is empty: there is no template or override to rebuild for the new period.
        PeriodFrom = from;
        PeriodTo = to;
        Name = newName;
        CurrencyId = currencyId;
        Scope = scope;
        Touch(now);
        Raise(new FinancialPlanUpdated(Id));
        return true;
    }

    /// <summary>
    /// Replaces the month template from <see cref="EditFrom"/> on (ADR-0020 §5: an edit changes the current and future months,
    /// closed months are not rewritten). Unchanged entries keep their versions; a removed entry is excluded from that month on.
    /// </summary>
    public bool SetTemplate(IReadOnlyList<FinancialPlanEntry> entries, DateOnly asOf, DateTimeOffset now)
    {
        EnsureEditable();
        entries = entries.Select(Normalize).ToList();
        ValidateEntries(entries, allowExcluded: false);
        if (entries.Any(e => e.IsCategoryLimit && e.CurrencyId is not null))
        {
            throw new FinancialPlanEntryInvalidException("Сумма лимита категории в шаблоне задаётся в валюте плана.");
        }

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
            return false;
        }

        EnsureFundBudgetsUnique(result, ReadOverrides());
        WriteTemplate(result);
        Touch(now);
        Raise(new FinancialPlanTemplateChanged(Id, editFrom));
        return true;
    }

    /// <summary>
    /// Replaces the overrides of one month (empty — the month follows the template). A closed month is never rewritten (409).
    /// </summary>
    public bool SetMonth(DateOnly month, IReadOnlyList<FinancialPlanEntry> entries, DateOnly asOf, DateTimeOffset now)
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
        // #143: a new amount of a category limit is in the plan currency; only an amount carried over by the migration keeps the
        // currency of its budget, and only while it is sent back unchanged.
        var stored = ReadOverrides().Where(o => o.Month == month).Select(o => o.Entry).ToList();
        if (entries.Any(e => e.IsCategoryLimit && e.CurrencyId is not null && !stored.Any(o => o.SameAs(e))))
        {
            throw new FinancialPlanEntryInvalidException("Сумма лимита категории задаётся в валюте плана.");
        }

        var others = ReadOverrides().Where(o => o.Month != month).ToList();
        var result = others.Concat(entries.Select(e => new MonthOverride(e, month))).OrderBy(o => o.Month).ToList();
        if (Serialize(result) == OverridesJson)
        {
            return false;
        }

        EnsureFundBudgetsUnique(ReadTemplate(), result);
        WriteOverrides(result);
        Touch(now);
        Raise(new FinancialPlanMonthChanged(Id, month));
        return true;
    }

    /// <summary>The entries in force in <paramref name="month"/>: the template version of the month, then its override.</summary>
    public FinancialPlanMonth Resolve(DateOnly month) => new(month, ResolveFrom(ReadTemplate(), ReadOverrides(), month));

    private static List<FinancialPlanEntry> ResolveFrom(List<TemplateVersion> versions, List<MonthOverride> overrides, DateOnly month)
    {
        var result = new List<FinancialPlanEntry>();
        foreach (var key in versions.Select(v => v.Entry.Key).Distinct())
        {
            var version = versions.Where(v => v.Entry.Key == key && v.EffectiveFrom <= month).MaxBy(v => v.EffectiveFrom);
            if (version is not null && !version.Entry.Excluded)
            {
                result.Add(version.Entry);
            }
        }

        foreach (var o in overrides.Where(o => o.Month == month))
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
                // #143: the amount of a category limit — the override of the month, then the template. An override without an
                // amount (a link added to one month before #143) says nothing about the amount: the template's stays.
                result[index] = o.Entry.IsCategoryLimit && o.Entry.Amount is null ? result[index] : o.Entry;
            }
            else
            {
                result.Add(o.Entry);
            }
        }

        return result;
    }

    /// <summary>
    /// #143: whether the amount of <paramref name="key"/> in <paramref name="month"/> is the month's own (an override that sets it or
    /// adds the entry to the month) rather than inherited from the template.
    /// </summary>
    public bool IsOverridden(DateOnly month, (FinancialPlanItemKind Kind, Guid SourceId) key)
    {
        var own = ReadOverrides().FirstOrDefault(o => o.Month == month && o.Entry.Key == key)?.Entry;
        if (own is null)
        {
            return false;
        }

        return !own.IsCategoryLimit || own.Excluded || own.Amount is not null
               || !WorkingTemplateAt(month).Any(e => e.Key == key);
    }

    /// <summary>Every month of the period resolved.</summary>
    public IReadOnlyList<FinancialPlanMonth> ResolveAll() => Months().Select(Resolve).ToList();

    /// <summary>The template in force from <see cref="EditFrom"/> (what an edit starts from); the last month for a closed plan.</summary>
    public IReadOnlyList<FinancialPlanEntry> WorkingTemplate(DateOnly asOf)
    {
        var at = EditFrom(asOf);
        return WorkingTemplateAt(at > PeriodTo ? MonthStart(PeriodTo) : at);
    }

    /// <summary>
    /// The template in force now, whatever the business date: a version is only ever written from <see cref="EditFrom"/> of its day,
    /// never into the future, so the version of the last month is the latest one.
    /// </summary>
    public IReadOnlyList<FinancialPlanEntry> LatestTemplate() => WorkingTemplateAt(MonthStart(PeriodTo));

    /// <summary>Overrides of every month, by month.</summary>
    public IReadOnlyList<FinancialPlanMonth> Overrides() =>
        ReadOverrides().GroupBy(o => o.Month).OrderBy(g => g.Key)
            .Select(g => new FinancialPlanMonth(g.Key, g.Select(o => o.Entry).ToList())).ToList();

    /// <summary>Number of stored template entries (versions) — a regular source is one entry, not one per month.</summary>
    public int TemplateEntryCount => ReadTemplate().Count;

    /// <summary>
    /// Open → Archived (ADR-0024 §2): frees the period; the plan no longer affects the global projection or the daily limit.
    /// History, matrix and the archived view stay available; no fact or financial entity changes. A repeat is 409.
    /// </summary>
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

    /// <summary>
    /// The number of the next history record of a successful change (ADR-0024 §1–2): called once per changed command, in the
    /// same transaction as the change itself; a no-op never reaches it.
    /// </summary>
    public int NextHistoryNumber() => ++LatestRevision;

    /// <summary>Soft deletion (ADR-0024 §2, #114): only an archived plan; an open plan is archived first (409).</summary>
    public void MarkAsDeleted(DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (Status != FinancialPlanStatus.Archived)
        {
            throw new FinancialPlanStatusConflictException("Сначала переведите план в архив — удалить можно только архивный план.");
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
                label = "лимит категории";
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
            else if (e.IsFundBudget)
            {
                if (e.Amount is not { } amount || amount < 0m)
                {
                    throw new FinancialPlanEntryInvalidException(e.Kind == FinancialPlanItemKind.DebtRepayment
                        ? "Укажите сумму погашения долгов за месяц (0 — пропуск месяца)."
                        : "Укажите сумму накопления за месяц (0 — пропуск месяца).");
                }

                if (e.CurrencyId is not { } currency || currency == Guid.Empty)
                {
                    throw new FinancialPlanEntryInvalidException("Укажите валюту статьи.");
                }

                if (e.Name is not null || e.Types.Count > 0)
                {
                    throw new FinancialPlanEntryInvalidException("У статьи накопления или погашения долгов задаются только сумма и валюта.");
                }
            }
            else if (e.IsCategoryLimit)
            {
                // #143: the amount is the plan's own, in the plan currency; absent — not set yet (never read as 0).
                if (e.Amount is < 0m)
                {
                    throw new FinancialPlanEntryInvalidException("Сумма лимита категории не может быть отрицательной.");
                }

                if (e.Name is not null || e.Types.Count > 0)
                {
                    throw new FinancialPlanEntryInvalidException("У лимита категории задаётся только сумма — состав расходов определяет категория.");
                }

                if (e.CurrencyId is not null && e.Amount is null)
                {
                    throw new FinancialPlanEntryInvalidException("Валюта лимита категории задаётся только вместе с суммой.");
                }
            }
            else if (e.Name is not null || e.Amount is not null || e.Types.Count > 0 || e.CurrencyId is not null)
            {
                throw new FinancialPlanEntryInvalidException(
                    "Сумма, название и типы задаются только у повседневного назначения и лимита категории — у ссылки они берутся из источника.");
            }
        }
    }

    /// <summary>
    /// #126/#127: in every month of the plan at most one debt repayment item (one queue of the same debts — a second one would sum
    /// silently) and a goal is assigned once — never by a goal saving item and a legacy fund reference together.
    /// </summary>
    private void EnsureFundBudgetsUnique(List<TemplateVersion> template, List<MonthOverride> overrides)
    {
        foreach (var month in Months())
        {
            var entries = ResolveFrom(template, overrides, month);
            if (entries.Count(e => e.Kind == FinancialPlanItemKind.DebtRepayment) > 1)
            {
                throw new FinancialPlanEntryInvalidException(
                    $"В {month:yyyy-MM} уже есть статья «Погашение долгов» — в месяце она одна.");
            }

            var goals = entries.Where(e => e.Kind == FinancialPlanItemKind.GoalSaving).Select(e => e.SourceId).ToHashSet();
            if (entries.Any(e => e.Kind == FinancialPlanItemKind.Fund && goals.Contains(e.SourceId)))
            {
                throw new FinancialPlanEntryInvalidException(
                    $"В {month:yyyy-MM} цель уже есть в плане ссылкой на фонд — накопление на неё задаётся один раз.");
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
        DateOnly? EffectiveFrom, DateOnly? Month, Guid? CurrencyId = null)
    {
        public FinancialPlanEntry ToEntry() => new(Kind, SourceId, Name, Amount, OperationTypeIds, Excluded, CurrencyId);

        public static StoredEntry From(FinancialPlanEntry e, DateOnly? effectiveFrom, DateOnly? month) =>
            new(e.Kind, e.SourceId, e.Name, e.Amount, e.OperationTypeIds?.ToList(), e.Excluded, effectiveFrom, month, e.CurrencyId);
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

/// <summary>Months a period occupies and the overlap of two periods (ADR-0024 §2: boundaries inclusive, by calendar month).</summary>
public static class FinancialPlanPeriods
{
    /// <summary>The first days of the months both periods contain; empty — they do not overlap.</summary>
    public static IReadOnlyList<DateOnly> OverlapMonths(DateOnly aFrom, DateOnly aTo, DateOnly bFrom, DateOnly bTo)
    {
        var from = FinancialPlan.MonthStart(aFrom > bFrom ? aFrom : bFrom);
        var to = aTo < bTo ? aTo : bTo;
        var months = new List<DateOnly>();
        for (var m = from; m <= to; m = m.AddMonths(1))
        {
            months.Add(m);
        }

        return months;
    }

    /// <summary>The conflict of <paramref name="other"/> with the period [<paramref name="from"/>, <paramref name="to"/>].</summary>
    public static FinancialPlanPeriodConflict Conflict(FinancialPlan other, DateOnly from, DateOnly to) =>
        new(other.Id.Value, other.Name, other.PeriodFrom, other.PeriodTo, OverlapMonths(other.PeriodFrom, other.PeriodTo, from, to));
}

/// <summary>Kind of a history record of a financial plan (ADR-0024 §1, #114).</summary>
public enum FinancialPlanRevisionKind
{
    /// <summary>A revision approved before #114: read as stored, never recalculated and never the base of a comparison.</summary>
    Approved,

    /// <summary>An automatic record of a successful change of the plan itself (#114).</summary>
    Change,
}

/// <summary>What a <see cref="FinancialPlanRevisionKind.Change"/> record recorded (ADR-0024 §1).</summary>
public enum FinancialPlanChangeAction
{
    Created,
    ParametersChanged,
    TemplateChanged,
    MonthChanged,
    Archived,
}

/// <summary>
/// A history record of a financial plan (ADR-0024 §1, #114): immutable, numbered per plan, in planning.financial_plan_revisions.
/// <see cref="FinancialPlanRevisionKind.Approved"/> — an approval made before #114 with its frozen parameters and expansion;
/// <see cref="FinancialPlanRevisionKind.Change"/> — the automatic record of a successful change: the action, the plan version after
/// it, the time and business date, the definition after the change with the context of its sources (<see cref="ParametersJson"/>)
/// and what changed in the plan itself (<see cref="ChangesJson"/>). Facts, forecasts and balances are never stored here; the
/// history of other aggregates is not copied (their own audit traces them).
/// </summary>
public sealed class FinancialPlanRevision
{
    public Guid Id { get; private set; }
    public FinancialPlanId FinancialPlanId { get; private set; }
    public int Number { get; private set; }
    public FinancialPlanRevisionKind Kind { get; private set; }
    public FinancialPlanChangeAction? Action { get; private set; }

    /// <summary>The version of the plan after the change (Change); null for an approved revision.</summary>
    public int? PlanVersion { get; private set; }

    /// <summary>When the record was written (UTC); for an approved revision — its approval time.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    public DateOnly AsOf { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public string ParametersJson { get; private set; } = "{}";
    public string? ExpansionJson { get; private set; }
    public string? ChangesJson { get; private set; }

    private FinancialPlanRevision()
    {
        // EF Core only.
    }

    /// <summary>The automatic record of a successful change (#114).</summary>
    public static FinancialPlanRevision Change(
        FinancialPlanId planId, int number, FinancialPlanChangeAction action, int planVersion, DateTimeOffset recordedAt, DateOnly asOf,
        string parametersJson, string? changesJson) =>
        new()
        {
            Id = Guid.NewGuid(),
            FinancialPlanId = planId,
            Number = number,
            Kind = FinancialPlanRevisionKind.Change,
            Action = action,
            PlanVersion = planVersion,
            RecordedAt = recordedAt,
            AsOf = asOf,
            ParametersJson = parametersJson,
            ChangesJson = changesJson,
        };

    /// <summary>An approved revision as stored before #114 (tests and data migrations only; no command creates one any more).</summary>
    public static FinancialPlanRevision Approved(
        FinancialPlanId planId, int number, DateOnly asOf, DateTimeOffset approvedAt, string parametersJson, string expansionJson) =>
        new()
        {
            Id = Guid.NewGuid(),
            FinancialPlanId = planId,
            Number = number,
            Kind = FinancialPlanRevisionKind.Approved,
            RecordedAt = approvedAt,
            AsOf = asOf,
            ApprovedAt = approvedAt,
            ParametersJson = parametersJson,
            ExpansionJson = expansionJson,
        };
}

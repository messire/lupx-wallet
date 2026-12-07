using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>
/// SpendingPlan aggregate (ADR-0019 §1): an amount B for a period of calendar days, with an optional scope of wallets and
/// expense operation types. Stores only the parameters and the lifecycle — daily totals are computed by Reporting on read.
/// The plan changes nothing: no reserve, no operation, no balance. The status is computed from <c>asOf</c> (§8).
/// Wallet and operation-type ids are kept as raw ids in their own order, without duplicates; an empty list means
/// «all wallets» / «all expenses» (§3).
/// </summary>
public sealed class SpendingPlan : AggregateRoot<SpendingPlanId>
{
    public const int NameMaxLength = 200;

    /// <summary>Longest period, as the financial plan (ADR-0019 §2, ADR-0017 §2).</summary>
    public const int MaxPeriodDays = 366;

    public string Name { get; private set; } = string.Empty;
    public CurrencyId CurrencyId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }

    /// <summary>Early finish date (asOf of the finish command); null — not finished early.</summary>
    public DateOnly? FinishedOn { get; private set; }

    /// <summary>Wallet scope; empty — all wallets. A deleted wallet keeps its id here (ADR-0019 §9).</summary>
    public Guid[] WalletIds { get; private set; } = [];

    /// <summary>Expense operation-type scope (each with its descendants by the current tree); empty — all expenses.</summary>
    public Guid[] OperationTypeIds { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>N — days of the period, both bounds included.</summary>
    public int DaysTotal => EndDate.DayNumber - StartDate.DayNumber + 1;

    private SpendingPlan()
    {
        // Только для EF Core.
    }

    public static SpendingPlan Create(
        SpendingPlanId id,
        string name,
        CurrencyId currencyId,
        decimal amount,
        DateOnly startDate,
        DateOnly endDate,
        IEnumerable<Guid> walletIds,
        IEnumerable<Guid> operationTypeIds,
        DateTimeOffset now)
    {
        var plan = new SpendingPlan { Id = id, CreatedAt = now, UpdatedAt = now };
        plan.Name = NormalizeName(name);
        plan.ApplyBase(currencyId, amount, startDate, endDate, walletIds, operationTypeIds);
        plan.Raise(new SpendingPlanCreated(id));
        return plan;
    }

    /// <summary>
    /// Period of a new plan (ADR-0019 §2): both dates — as given; none — from <paramref name="asOf"/> to the last day of its
    /// month; only one — 400. The bounds are checked by <see cref="Create"/>.
    /// </summary>
    public static (DateOnly Start, DateOnly End) ResolvePeriod(DateOnly? startDate, DateOnly? endDate, DateOnly asOf)
    {
        if (startDate.HasValue != endDate.HasValue)
        {
            throw new SpendingPlanDatesTogetherException();
        }

        if (startDate is { } start && endDate is { } end)
        {
            return (start, end);
        }

        return (asOf, new DateOnly(asOf.Year, asOf.Month, 1).AddMonths(1).AddDays(-1));
    }

    /// <summary>Computed status (ADR-0019 §8).</summary>
    public SpendingPlanStatus StatusAsOf(DateOnly asOf)
    {
        if (FinishedOn is not null || EndDate < asOf)
        {
            return SpendingPlanStatus.Completed;
        }

        return StartDate > asOf ? SpendingPlanStatus.Future : SpendingPlanStatus.Active;
    }

    /// <summary>The name changes freely (ADR-0019 §8), even for a finished plan.</summary>
    public void Rename(string name, DateTimeOffset now)
    {
        EnsureNotDeleted();
        var normalized = NormalizeName(name);
        if (normalized == Name)
        {
            return;
        }

        Name = normalized;
        Touch(now);
        Raise(new SpendingPlanUpdated(Id));
    }

    /// <summary>True when the base parameters differ from the current ones (lists compared as sets).</summary>
    public bool IsBaseChange(
        CurrencyId currencyId, decimal amount, DateOnly startDate, DateOnly endDate,
        IReadOnlyCollection<Guid> walletIds, IReadOnlyCollection<Guid> operationTypeIds) =>
        currencyId != CurrencyId
        || amount != Amount
        || startDate != StartDate
        || endDate != EndDate
        || !walletIds.ToHashSet().SetEquals(WalletIds)
        || !operationTypeIds.ToHashSet().SetEquals(OperationTypeIds);

    /// <summary>
    /// Changes the base parameters (ADR-0019 §8); the application layer asks for an explicit confirmation first. An early
    /// finished plan keeps its base — only the name changes (409).
    /// </summary>
    public void ChangeBase(
        CurrencyId currencyId, decimal amount, DateOnly startDate, DateOnly endDate,
        IEnumerable<Guid> walletIds, IEnumerable<Guid> operationTypeIds, DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (FinishedOn is not null)
        {
            throw new SpendingPlanFinishedException();
        }

        ApplyBase(currencyId, amount, startDate, endDate, walletIds, operationTypeIds);
        Touch(now);
        Raise(new SpendingPlanUpdated(Id));
    }

    /// <summary>Early finish (ADR-0019 §8): only an active plan; FinishedOn = asOf, B, EndDate and L are kept.</summary>
    public void Finish(DateOnly asOf, DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (StatusAsOf(asOf) != SpendingPlanStatus.Active)
        {
            throw new SpendingPlanNotActiveException();
        }

        FinishedOn = asOf;
        Touch(now);
        Raise(new SpendingPlanFinished(Id));
    }

    /// <summary>Soft deletion (ADR-0002).</summary>
    public void MarkAsDeleted(DateTimeOffset now)
    {
        EnsureNotDeleted();
        DeletedAt = now;
        UpdatedAt = now;
        Raise(new SpendingPlanDeleted(Id));
    }

    /// <summary>Ids in their first order, duplicates and empty ids removed.</summary>
    public static Guid[] Dedupe(IEnumerable<Guid> ids) => ids.Where(id => id != Guid.Empty).Distinct().ToArray();

    private void ApplyBase(
        CurrencyId currencyId, decimal amount, DateOnly startDate, DateOnly endDate,
        IEnumerable<Guid> walletIds, IEnumerable<Guid> operationTypeIds)
    {
        if (amount <= 0m)
        {
            throw new SpendingPlanAmountMustBePositiveException();
        }

        if (startDate > endDate)
        {
            throw new SpendingPlanStartAfterEndException();
        }

        if (endDate.DayNumber - startDate.DayNumber + 1 > MaxPeriodDays)
        {
            throw new SpendingPlanPeriodTooLongException(MaxPeriodDays);
        }

        CurrencyId = currencyId;
        Amount = amount;
        StartDate = startDate;
        EndDate = endDate;
        WalletIds = Dedupe(walletIds);
        OperationTypeIds = Dedupe(operationTypeIds);
    }

    private static string NormalizeName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new SpendingPlanNameRequiredException();
        }

        return trimmed.Length > NameMaxLength ? throw new SpendingPlanNameTooLongException(NameMaxLength) : trimmed;
    }

    private void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new SpendingPlanNotFoundException();
        }
    }

    private void Touch(DateTimeOffset now) => UpdatedAt = now;
}

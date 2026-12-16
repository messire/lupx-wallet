using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>State of a captured planned intent (ADR-0024 §5).</summary>
public enum FinancialPlanIntentState
{
    /// <summary>The nominal amount of the occurrence, in the currency of the source.</summary>
    Known,

    /// <summary>The source no longer has this occurrence in the month (it was moved, deleted or the limit was removed): 0.</summary>
    Removed,

    /// <summary>The source has no nominal amount (Surplus, Manual without a reserve plan): the planned deviation does not apply.</summary>
    NotApplicable,

    /// <summary>The marker of a successful capture of the reference in the month (key <c>*</c>): no occurrence — planned 0.</summary>
    Captured,

    /// <summary>
    /// A fund occurrence whose nominal could not be established (ADR-0024 §5, review notes of S3): the amount needs a missing rate,
    /// or the occurrence date passed before the first capture of the month without an execution record. Read as Partial, never 0.
    /// </summary>
    Unknown,
}

/// <summary>
/// A captured planned intent of a saved plan (ADR-0024 §5, #114 for #115): a service record of Planning, not part of the
/// <see cref="FinancialPlan"/> aggregate (does not change its version, is not in its history). One row per plan, month, reference
/// (kind + source) and occurrence key: <c>yyyy-MM-dd</c> of a planned transaction occurrence or a loan schedule item,
/// <c>scheduleId:revision:yyyy-MM-dd</c> of a fund contribution, <c>yyyy-MM</c> of a budget limit, <c>*</c> — the marker.
/// Rows of an open month are rewritten by the background capture; rows of a closed month are never written again.
/// </summary>
public sealed class FinancialPlanIntent
{
    public const string MarkerKey = "*";

    public FinancialPlanId FinancialPlanId { get; private set; }
    public DateOnly Month { get; private set; }
    public FinancialPlanItemKind Kind { get; private set; }
    public Guid SourceId { get; private set; }
    public string OccurrenceKey { get; private set; } = MarkerKey;
    public DateOnly? OccurrenceDate { get; private set; }
    public decimal? Amount { get; private set; }
    public Guid? CurrencyId { get; private set; }
    public FinancialPlanIntentState State { get; private set; }
    public DateTimeOffset CapturedAt { get; private set; }
    public DateOnly CapturedAsOf { get; private set; }

    private FinancialPlanIntent()
    {
        // EF Core only.
    }

    public static FinancialPlanIntent Create(
        FinancialPlanId planId, DateOnly month, FinancialPlanItemKind kind, Guid sourceId, string key, DateOnly? date,
        decimal? amount, Guid? currencyId, FinancialPlanIntentState state, DateTimeOffset now, DateOnly asOf) => new()
    {
        FinancialPlanId = planId,
        Month = month,
        Kind = kind,
        SourceId = sourceId,
        OccurrenceKey = key,
        OccurrenceDate = date,
        Amount = state == FinancialPlanIntentState.Known ? amount : null,
        CurrencyId = state == FinancialPlanIntentState.Known ? currencyId : null,
        State = state,
        CapturedAt = now,
        CapturedAsOf = asOf,
    };

    /// <summary>Rewrites the row of an open month (only the capture does it).</summary>
    public bool Set(DateOnly? date, decimal? amount, Guid? currencyId, FinancialPlanIntentState state, DateTimeOffset now, DateOnly asOf)
    {
        var newAmount = state == FinancialPlanIntentState.Known ? amount : null;
        var newCurrency = state == FinancialPlanIntentState.Known ? currencyId : null;
        if (OccurrenceDate == date && Amount == newAmount && CurrencyId == newCurrency && State == state)
        {
            return false;
        }

        OccurrenceDate = date;
        Amount = newAmount;
        CurrencyId = newCurrency;
        State = state;
        CapturedAt = now;
        CapturedAsOf = asOf;
        return true;
    }
}

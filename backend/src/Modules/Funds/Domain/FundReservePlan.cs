using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>Id of a reserve plan of a fund (ADR-0017 §14).</summary>
public readonly record struct FundReservePlanId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>Repetition of a reserve plan (ADR-0017 §14).</summary>
public enum FundReservePlanFrequency
{
    /// <summary>One occurrence on the start date.</summary>
    Once,

    /// <summary>Every month on the day of the start date; in a shorter month — on its last day.</summary>
    Monthly,
}

/// <summary>
/// #139: a legacy reserve plan of a fund (ADR-0017 §14, R3; removed by #139) — read-only history, never created, changed, read by
/// the forecast or shown again. Kept in its table so no data is lost; deleted with its fund.
/// </summary>
public sealed class FundReservePlan
{
    public FundReservePlanId Id { get; private set; }
    public FundId FundId { get; private set; }
    public AccountId AccountId { get; private set; }
    public CurrencyId CurrencyId { get; private set; }
    public decimal Amount { get; private set; }
    public FundReservePlanFrequency Frequency { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public int Revision { get; private set; } = 1;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly TrackingStart { get; private set; }
    public bool ReconcileOnTrackingStart { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundReservePlan()
    {
        // EF Core only.
    }
}

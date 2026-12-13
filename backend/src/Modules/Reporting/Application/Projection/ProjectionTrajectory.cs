namespace LupexWallet.Reporting.Application;

/// <summary>A dated change of the projected cash and reserved, already valued in the calculation currency.</summary>
public readonly record struct TrajectoryChange(DateOnly Date, decimal Cash, decimal Reserved = 0m);

/// <summary>
/// A point of the trajectory: the changes of the day and the balances at its end. <see cref="Free"/> = cash − reserved
/// (reserved money is never free; ADR-0010 §4 B7, ADR-0020 §3).
/// </summary>
public sealed record TrajectoryPoint(DateOnly Date, decimal CashChange, decimal ReservedChange, decimal Cash, decimal Reserved)
{
    public decimal Free => Cash - Reserved;
}

/// <summary>Minimum of the day-end balances of a range and the first dates with a negative balance.</summary>
public sealed record TrajectoryMinimum(
    decimal Cash, DateOnly CashDate, decimal Free, DateOnly FreeDate, DateOnly? FirstNegativeCash, DateOnly? FirstNegativeFree);

/// <summary>
/// The single cash/reserved/free trajectory of Reporting (ADR-0010 §7, ADR-0017 §5, ADR-0020 §2): from the position at the
/// end of asOf − 1 … asOf (cash and reserved now) and the dated changes (forecast movements, budget estimates, planned
/// reserves) it gives the balances at the end of any day. asOf is always a point; other points are the dates with changes;
/// a balance is a step function between them. Pure, decimal without rounding (ADR-0005).
/// </summary>
public sealed class ProjectionTrajectory
{
    private readonly DateOnly[] _dates;
    private readonly decimal[] _cash;
    private readonly decimal[] _reserved;
    private readonly decimal[] _cashChange;
    private readonly decimal[] _reservedChange;

    private ProjectionTrajectory(DateOnly asOf, decimal cashNow, decimal reservedNow, IEnumerable<TrajectoryChange> changes)
    {
        AsOf = asOf;
        CashNow = cashNow;
        ReservedNow = reservedNow;
        var byDate = changes.GroupBy(c => c.Date).OrderBy(g => g.Key).ToList();
        _dates = new DateOnly[byDate.Count];
        _cash = new decimal[byDate.Count];
        _reserved = new decimal[byDate.Count];
        _cashChange = new decimal[byDate.Count];
        _reservedChange = new decimal[byDate.Count];
        decimal cashRunning = 0m, reservedRunning = 0m;
        for (var i = 0; i < byDate.Count; i++)
        {
            var cash = byDate[i].Sum(c => c.Cash);
            var reserved = byDate[i].Sum(c => c.Reserved);
            cashRunning += cash;
            reservedRunning += reserved;
            _dates[i] = byDate[i].Key;
            _cashChange[i] = cash;
            _reservedChange[i] = reserved;
            _cash[i] = cashRunning;
            _reserved[i] = reservedRunning;
        }
    }

    public DateOnly AsOf { get; }
    public decimal CashNow { get; }
    public decimal ReservedNow { get; }
    public decimal FreeNow => CashNow - ReservedNow;

    /// <summary>Builds the trajectory; changes may be given in any order, several per date.</summary>
    public static ProjectionTrajectory Build(DateOnly asOf, decimal cashNow, decimal reservedNow, IEnumerable<TrajectoryChange> changes) =>
        new(asOf, cashNow, reservedNow, changes);

    /// <summary>Cash at the end of <paramref name="date"/>: cash now plus every change dated on or before it.</summary>
    public decimal CashAt(DateOnly date) => CashNow + UpTo(_cash, date);

    /// <summary>Reserved at the end of <paramref name="date"/>.</summary>
    public decimal ReservedAt(DateOnly date) => ReservedNow + UpTo(_reserved, date);

    /// <summary>Free at the end of <paramref name="date"/> = cash − reserved.</summary>
    public decimal FreeAt(DateOnly date) => CashAt(date) - ReservedAt(date);

    /// <summary>The points of [asOf, to]: asOf (always) and every date with changes.</summary>
    public IReadOnlyList<TrajectoryPoint> Points(DateOnly to) =>
        _dates.Where(d => d >= AsOf && d <= to).Append(AsOf).Where(d => d <= to).Distinct().Order().Select(Point).ToList();

    /// <summary>Every day of [from, to] (from ≥ asOf), for consumers that need a daily series (ADR-0020 §3, R2).</summary>
    public IReadOnlyList<TrajectoryPoint> Daily(DateOnly from, DateOnly to)
    {
        var result = new List<TrajectoryPoint>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            result.Add(Point(date));
        }

        return result;
    }

    /// <summary>
    /// Minimum over the day-end balances of [from, to]: the first day (the carried balance) and every date with changes.
    /// The first date wins a tie. Null when the range is empty.
    /// </summary>
    public TrajectoryMinimum? Minimum(DateOnly from, DateOnly to)
    {
        if (from > to)
        {
            return null;
        }

        decimal? minCash = null, minFree = null;
        DateOnly minCashDate = from, minFreeDate = from;
        DateOnly? firstNegativeCash = null, firstNegativeFree = null;
        foreach (var date in _dates.Where(d => d > from && d <= to).Prepend(from))
        {
            var cash = CashAt(date);
            var free = cash - ReservedAt(date);
            if (minCash is null || cash < minCash)
            {
                minCash = cash;
                minCashDate = date;
            }

            if (minFree is null || free < minFree)
            {
                minFree = free;
                minFreeDate = date;
            }

            if (cash < 0m)
            {
                firstNegativeCash ??= date;
            }

            if (free < 0m)
            {
                firstNegativeFree ??= date;
            }
        }

        return new TrajectoryMinimum(minCash!.Value, minCashDate, minFree!.Value, minFreeDate, firstNegativeCash, firstNegativeFree);
    }

    /// <summary>
    /// Inclusive ranges of [asOf, to] with negative cash: a range lasts until the day before the next point with a
    /// non-negative balance, or until <paramref name="to"/>.
    /// </summary>
    public IReadOnlyList<(DateOnly From, DateOnly To)> NegativeCashPeriods(DateOnly to)
    {
        var periods = new List<(DateOnly, DateOnly)>();
        DateOnly? start = null;
        foreach (var point in Points(to))
        {
            if (point.Cash < 0m)
            {
                start ??= point.Date;
            }
            else if (start is { } s)
            {
                periods.Add((s, point.Date.AddDays(-1)));
                start = null;
            }
        }

        if (start is { } open)
        {
            periods.Add((open, to));
        }

        return periods;
    }

    private TrajectoryPoint Point(DateOnly date)
    {
        var index = Array.BinarySearch(_dates, date);
        var cashChange = index >= 0 ? _cashChange[index] : 0m;
        var reservedChange = index >= 0 ? _reservedChange[index] : 0m;
        return new TrajectoryPoint(date, cashChange, reservedChange, CashAt(date), ReservedAt(date));
    }

    private decimal UpTo(decimal[] running, DateOnly date)
    {
        var index = Array.BinarySearch(_dates, date);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return index < 0 ? 0m : running[index];
    }
}

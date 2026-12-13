namespace LupexWallet.Reporting.Application;

/// <param name="Date">Forecast date: the effective/due date, or today for an overdue item.</param>
/// <param name="OriginalDate">Effective/due date before an overdue item was moved to today.</param>
/// <param name="Amount">Signed amount in <paramref name="CurrencyId"/>: positive income, negative expense.</param>
/// <param name="ConvertedAmount">Signed amount in the calculation currency.</param>
public sealed record ForecastMovementDto(
    string Kind,
    DateOnly Date,
    DateOnly OriginalDate,
    bool IsOverdue,
    decimal Amount,
    Guid CurrencyId,
    decimal ConvertedAmount,
    Guid? PlannedTransactionId,
    Guid? WalletId,
    Guid? LoanId,
    string? LoanName);

/// <summary>A date of the forecast with its movements and the expected balance at the end of the day.</summary>
public sealed record ForecastDayDto(
    DateOnly Date, decimal NetChange, decimal ExpectedBalance, bool IsNegative, IReadOnlyList<ForecastMovementDto> Movements);

/// <summary>Inclusive range of days with a negative expected balance.</summary>
public sealed record NegativePeriodDto(DateOnly From, DateOnly To);

public sealed record CashFlowProjection(
    IReadOnlyList<ForecastDayDto> Days,
    decimal EndBalance,
    decimal MinBalance,
    DateOnly MinBalanceDate,
    DateOnly? FirstNegativeDate,
    IReadOnlyList<NegativePeriodDto> NegativePeriods);

/// <summary>
/// Pure part of CashFlowForecast (ADR-0010 §7) over the shared <see cref="ProjectionTrajectory"/> (ADR-0020 §2): applies
/// already converted movements day by day to the start balance. Today is always a point (even without movements); other
/// days only when they have movements. The balance is a step function, so a negative period lasts until the next date with
/// a non-negative balance, or until <c>to</c>. The minimum is taken over the day-end balances.
/// </summary>
public static class CashFlowForecastCalculator
{
    public static CashFlowProjection Project(
        DateOnly today, DateOnly to, decimal startBalance, IReadOnlyList<ForecastMovementDto> movements)
    {
        var inRange = movements.Where(m => m.Date >= today && m.Date <= to).ToList();
        var trajectory = ProjectionTrajectory.Build(today, startBalance, 0m, inRange.Select(m => new TrajectoryChange(m.Date, m.ConvertedAmount)));
        var byDate = inRange.ToLookup(m => m.Date);

        var days = trajectory.Points(to)
            .Select(p => new ForecastDayDto(p.Date, p.CashChange, p.Cash, p.Cash < 0m, byDate[p.Date].ToList()))
            .ToList();
        var minimum = trajectory.Minimum(today, to);
        var end = days.Count > 0 ? days[^1].ExpectedBalance : startBalance;

        return new CashFlowProjection(
            days,
            end,
            minimum?.Cash ?? startBalance,
            minimum?.CashDate ?? today,
            minimum?.FirstNegativeCash,
            trajectory.NegativeCashPeriods(to).Select(p => new NegativePeriodDto(p.From, p.To)).ToList());
    }
}

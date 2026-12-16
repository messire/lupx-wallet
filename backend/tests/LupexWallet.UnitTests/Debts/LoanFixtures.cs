using System.Reflection;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// Loans for unit tests. A new loan is created only from the terms (ADR-0026 §2); a legacy record (stored amount to repay
/// different from Σ schedule, or an empty schedule — data that existed before ADR-0026) cannot be built through the domain any
/// more, so <see cref="Legacy"/> sets the stored state the way EF materializes it.
/// </summary>
internal static class LoanFixtures
{
    /// <param name="today">Business date of creation (ADR-0026 §10: items due before it are executed); default — none executed.</param>
    public static Loan New(CurrencyId currency, decimal monthly, DateOnly first, int count, string name = "Кредит", DateOnly? today = null) =>
        Loan.Create(LoanId.New(), CreditorId.New(), name, currency, new LoanScheduleTerms(monthly, first, count, null), today ?? DateOnly.MinValue);

    /// <summary>A loan with exactly these items (positions 0..n-1) and amountToRepay = Σ (not legacy).</summary>
    public static Loan WithSchedule(CurrencyId currency, params (DateOnly DueDate, decimal Amount)[] items) =>
        Legacy(currency, items.Sum(x => x.Amount), items);

    /// <summary>A stored loan with any amount to repay and schedule (legacy when they differ or the schedule is empty).</summary>
    public static Loan Legacy(CurrencyId currency, decimal amountToRepay, params (DateOnly DueDate, decimal Amount)[] items)
    {
        var loan = New(currency, 1m, new DateOnly(2026, 1, 1), 1);
        var schedule = (List<LoanScheduleEntry>)typeof(Loan).GetField("_schedule", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(loan)!;
        schedule.Clear();
        schedule.AddRange(items.Select((x, i) => new LoanScheduleEntry(x.DueDate, x.Amount) { Position = i }));
        typeof(Loan).GetField("_amountToRepay", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(loan, amountToRepay);
        loan.ClearDomainEvents();
        return loan;
    }
}

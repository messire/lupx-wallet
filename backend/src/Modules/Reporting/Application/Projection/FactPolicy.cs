using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// A fact of the ledger normalized for the projection: identified by its OperationId (<see cref="MovementIdentity.Fact"/>),
/// classified by Kind; <paramref name="WalletId"/>/<paramref name="AccountId"/> are those of the primary (first) posting, which
/// attributes an income/expense to the scope.
/// </summary>
public sealed record NormalizedFact(
    MovementIdentity Identity,
    MovementClass Class,
    PlanLedgerOperationInput Operation,
    WalletId? WalletId,
    AccountId? AccountId)
{
    public DateOnly Date => Operation.OperationDate;
}

/// <summary>Income and expense of a set of facts on the historical basis; facts without a rate are listed, never valued at 0.</summary>
public sealed record FactTotals(decimal Income, decimal Expense, IReadOnlyList<NormalizedFact> Excluded)
{
    public bool IsPartial => Excluded.Count > 0;
}

/// <summary>
/// The single fact rule of Reporting (ADR-0020 §2–§3): a fact is one OperationId, counted once regardless of its postings and
/// links; only Kind = Income/Expense is cash flow (Expense is spending, including actual loan payments and fund spendings);
/// transfers, corrections and reservations are neither income nor expense. An income/expense belongs to the scope by its
/// primary posting. Facts are valued by the historical rate of the operation date (ADR-0017 §4).
/// </summary>
public static class FactPolicy
{
    /// <summary>Distinct facts by OperationId (the first one wins), in the order of the ledger.</summary>
    public static IReadOnlyList<NormalizedFact> Normalize(IEnumerable<PlanLedgerOperationInput> ledger) =>
        ledger
            .DistinctBy(o => o.OperationId)
            .Select(o => new NormalizedFact(
                MovementIdentity.Fact(o.OperationId),
                MovementClassifier.Of(o.Kind),
                o,
                o.Postings.Count > 0 ? o.Postings[0].WalletId : null,
                o.Postings.Count > 0 ? o.Postings[0].AccountId : null))
            .ToList();

    /// <summary>An income/expense belongs to the scope when its primary posting is on an account of the scope.</summary>
    public static bool InScope(PlanLedgerOperationInput operation, PlanScopeInput scope) =>
        operation.Postings.Count > 0 && scope.ContainsAccount(operation.Postings[0].WalletId, operation.Postings[0].AccountId);

    /// <summary>Income/expense facts dated within [from, to] whose primary posting is in the scope.</summary>
    public static IEnumerable<NormalizedFact> CashFlow(IEnumerable<NormalizedFact> facts, DateOnly from, DateOnly to, PlanScopeInput scope) =>
        facts.Where(f => MovementClassifier.IsIncomeOrExpense(f.Class) && f.Date >= from && f.Date <= to && InScope(f.Operation, scope));

    /// <summary>Income and expense on the historical basis (the rate of the operation date or the closest earlier one).</summary>
    public static FactTotals Totals(IEnumerable<NormalizedFact> facts, PlanValuation valuation)
    {
        decimal income = 0m, expense = 0m;
        var excluded = new List<NormalizedFact>();
        foreach (var fact in facts.Where(f => MovementClassifier.IsIncomeOrExpense(f.Class)))
        {
            var amount = valuation.Value(fact.Operation.Amount, fact.Operation.CurrencyId, PlanRateBasis.Historical, fact.Date);
            if (amount.ConvertedAmount is not { } converted)
            {
                excluded.Add(fact);
                continue;
            }

            if (fact.Class == MovementClass.Income)
            {
                income += converted;
            }
            else
            {
                expense += converted;
            }
        }

        return new FactTotals(income, expense, excluded);
    }
}

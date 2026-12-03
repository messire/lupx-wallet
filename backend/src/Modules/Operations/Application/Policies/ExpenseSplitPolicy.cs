using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Another account of the wallet that may cover an expense (already filtered: not account C, may spill — see
/// <see cref="ArchivedAccountRules"/>, accounting started on or before the operation date).
/// </summary>
/// <param name="Free">Balance − reserves of active funds (К2 = Б), in the account currency; may be ≤ 0.</param>
/// <param name="Rate">Current rate: account-currency units per one operation-currency unit; null — no rate for the pair.</param>
public sealed record SpillCandidate(AccountId AccountId, CurrencyId CurrencyId, decimal Free, decimal? Rate, DateOnly? RateDate);

/// <summary>A share taken from another account: <paramref name="Taken"/> in the account currency (&gt; 0), <paramref name="Covered"/> in the operation currency (&gt; 0).</summary>
public sealed record SpillShare(
    AccountId AccountId, CurrencyId CurrencyId, decimal Taken, decimal Covered, decimal Rate, DateOnly? RateDate, decimal Free);

/// <param name="CoveredByOwnAccount">Taken from the positive balance of account C.</param>
/// <param name="Uncovered">Not covered by any account: account C goes this much into the negative (М6, question 7).</param>
/// <param name="AccountsWithoutRate">Accounts with free funds and no rate to the operation currency.</param>
public sealed record ExpenseSplit(
    decimal Amount,
    decimal CoveredByOwnAccount,
    IReadOnlyList<SpillShare> Parts,
    decimal Uncovered,
    IReadOnlyList<AccountId> AccountsWithoutRate)
{
    /// <summary>Account C alone does not cover the amount.</summary>
    public bool SpillNeeded => Amount > CoveredByOwnAccount;

    /// <summary>The spill is needed but an account with free funds has no rate: the client must send the parts (400 rate-required).</summary>
    public bool RateRequired => SpillNeeded && AccountsWithoutRate.Count > 0;

    /// <summary>Covered by the other accounts.</summary>
    public decimal CoveredByParts => Parts.Sum(p => p.Covered);

    /// <summary>The signed effect on account C: −(Amount − Σ covered by the parts).</summary>
    public decimal OwnAccountDelta => -(Amount - CoveredByParts);

    /// <summary>The earliest date of the rates applied; null when no conversion took place.</summary>
    public DateOnly? RatesAsOfDate => Parts.Where(p => p.RateDate is not null).Select(p => p.RateDate).Min();
}

/// <summary>
/// Pure calculation of the spill of an expense over the accounts of a wallet (ADR-0012 §2, М6, М10, М11; questions 6–7,
/// К2 = Б, К3 = А; ADR-0013 §5): account C first, within its positive balance; then the other accounts by descending
/// free funds converted to the operation currency at the current rate, each within its free funds; the rest takes
/// account C into the negative. Balances are the current ones (К3). An exhausted account is taken whole (its free
/// funds exactly); no rounding (ADR-0005).
/// </summary>
public static class ExpenseSplitPolicy
{
    public static ExpenseSplit Compute(decimal amount, decimal ownAccountBalance, IEnumerable<SpillCandidate> candidates)
    {
        var fromOwn = Math.Min(amount, Math.Max(ownAccountBalance, 0m));
        var remaining = amount - fromOwn;

        var withFree = candidates.Where(c => c.Free > 0m).ToList();
        var withoutRate = withFree.Where(c => c.Rate is not > 0m).Select(c => c.AccountId).ToList();

        var queue = withFree
            .Where(c => c.Rate is > 0m)
            .Select((candidate, index) => (Candidate: candidate, Index: index, FreeInOperationCurrency: candidate.Free / candidate.Rate!.Value))
            .OrderByDescending(x => x.FreeInOperationCurrency)
            .ThenBy(x => x.Index)
            .ToList();

        var parts = new List<SpillShare>();
        foreach (var (candidate, _, freeInOperationCurrency) in queue)
        {
            if (remaining <= 0m)
            {
                break;
            }

            var rate = candidate.Rate!.Value;
            decimal covered;
            decimal taken;
            if (freeInOperationCurrency <= remaining)
            {
                covered = freeInOperationCurrency;
                taken = candidate.Free;
            }
            else
            {
                covered = remaining;
                taken = Math.Min(remaining * rate, candidate.Free);
            }

            if (covered <= 0m || taken <= 0m)
            {
                continue;
            }

            parts.Add(new SpillShare(candidate.AccountId, candidate.CurrencyId, taken, covered, rate, candidate.RateDate, candidate.Free));
            remaining -= covered;
        }

        return new ExpenseSplit(amount, fromOwn, parts, Math.Max(remaining, 0m), withoutRate);
    }
}

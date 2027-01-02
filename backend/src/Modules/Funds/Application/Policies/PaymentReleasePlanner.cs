using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// A linked payment to distribute over the reserve positions (ADR-0032 §4): the wallet of the payment and its parts in the order
/// of the postings (the account of the operation first, then the parts of the automatic spill).
/// </summary>
public sealed record PaymentReleaseRequest(WalletId WalletId, IReadOnlyList<PaymentShare> Shares);

/// <summary>A part of the payment on one account: in the account currency, &gt; 0.</summary>
public sealed record PaymentShare(AccountId AccountId, CurrencyId CurrencyId, decimal Amount);

/// <summary>
/// A fund the payment releases: the one fund of a spending or the funds of a loan. The order is CreatedAt, then FundId (the
/// planner orders them itself). Positions — its current positions; to plan an edit of an operation, the caller passes them
/// after a virtual cancellation of the previous lines of this operation (the released amounts added back to the nominal).
/// </summary>
public sealed record ReleasableFund(FundId FundId, DateTimeOffset CreatedAt, IReadOnlyList<ReservePosition> Positions);

/// <summary>Where a release rate comes from (ADR-0032 §4; Current — the forecast only, ADR-0004: a future date has no rate).</summary>
public sealed record ReleaseRate(decimal Value, ReleaseRateKind Kind, DateOnly? AsOf)
{
    public static readonly ReleaseRate Same = new(1m, ReleaseRateKind.Same, null);
}

/// <summary>
/// The one set of rates of a plan, collected by the caller before planning (the planner never looks a rate up).
/// Rate(from, to) — units of "to" per one "from"; <see cref="ReleaseRate.Same"/> for the same currency; null — no rate (never 1:1).
/// Digits and OrderKey are the same as in <see cref="CoverageRates"/>.
/// </summary>
public sealed class ReleaseRates(
    IReadOnlyDictionary<(CurrencyId From, CurrencyId To), ReleaseRate> rates,
    IReadOnlyDictionary<CurrencyId, string> codes)
{
    public static readonly ReleaseRates None = new(new Dictionary<(CurrencyId, CurrencyId), ReleaseRate>(), new Dictionary<CurrencyId, string>());

    public ReleaseRate? Rate(CurrencyId from, CurrencyId to) =>
        from == to ? ReleaseRate.Same : rates.TryGetValue((from, to), out var rate) && rate.Value > 0m ? rate : null;

    /// <summary>Digits of an amount in the currency (CLDR, <see cref="CurrencyMinorUnits"/>); an unknown code — 2.</summary>
    public int Digits(CurrencyId currencyId) => CurrencyMinorUnits.Of(codes.GetValueOrDefault(currencyId));

    /// <summary>The ISO code for the stable order; a currency without a known code is ordered by its id after the known ones.</summary>
    public string OrderKey(CurrencyId currencyId) =>
        codes.TryGetValue(currencyId, out var code) ? code : "~" + currencyId.Value.ToString("N");
}

/// <summary>
/// One planned release: the position (AllocationId) of the fund, the account of the paying part, SourceAmount — in the account
/// currency, Amount — in the position currency, and the rate used.
/// </summary>
public sealed record PlannedRelease(
    FundId FundId, Guid AllocationId, AccountId SourceAccountId, decimal SourceAmount, decimal Amount, ReleaseRate Rate);

/// <summary>
/// Result of <see cref="PaymentReleasePlanner.Plan"/>. A non-empty MissingRates means no plan: Releases is empty and the caller
/// refuses the whole write (ADR-0032 §4: no partial write) or shows the pair and the amount.
/// </summary>
public sealed record PaymentReleasePlan(IReadOnlyList<PlannedRelease> Releases, IReadOnlyList<MissingCoverageRate> MissingRates)
{
    public bool IsComplete => MissingRates.Count == 0;
}

/// <summary>
/// The single pure rule of a linked payment release (ADR-0032 §4; contract #159/#160, C0): the fact (#159, PaymentReleaseService)
/// and the forecast (#160, ReserveReleaseSimulator) call the same function.
/// </summary>
public static class PaymentReleasePlanner
{
    // Decimal noise of an inverted rate (1 / 1.1 = 0.90909…091) must not cost a minor unit: products and quotients are first
    // rounded to this many places, then rounded down (release) or up (source) to the currency digits.
    private const int NoiseDigits = 12;

    /// <summary>
    /// Distributes the payment over the positions of the given funds in <see cref="PaymentReleaseRequest.WalletId"/> with
    /// Amount &gt; 0 (other wallets and funds are never touched):
    /// <list type="number">
    /// <item>addressed: for each part in the order of the postings, for each fund (oldest first) — its positions on the account
    /// of the part: the account currency first, then by OrderKey of the currency, then by Id;</item>
    /// <item>general (AccountId null), within what is left of the parts: parts in order, funds oldest first, positions — the
    /// part currency first, then by OrderKey, then by Id. The coverage of §3 is not used: a general position is not bound to the
    /// account that covers it.</item>
    /// </list>
    /// No position is released above its nominal, no part is spent twice. In the position currency: source × rate, rounded down
    /// to its digits; when that reaches the rest of the position, the whole rest is released and ceil(rest / rate) (account
    /// digits, at most the rest of the part) is taken from the part — the rounding minor units stay unreleased, a release never
    /// exceeds what was paid. A needed rate missing (a part with a rest, a non-zero position of another currency) → the pair and
    /// the rest of the part in MissingRates and no releases at all.
    /// </summary>
    public static PaymentReleasePlan Plan(PaymentReleaseRequest request, IReadOnlyList<ReleasableFund> funds, ReleaseRates rates)
    {
        var orderedFunds = funds
            .OrderBy(f => f.CreatedAt)
            .ThenBy(f => f.FundId.Value)
            .Select(f => (f.FundId, Positions: f.Positions
                .Where(p => p.FundId == f.FundId && p.WalletId == request.WalletId && p.Amount > 0m)
                .ToList()))
            .ToList();

        var shareRest = request.Shares.Select(s => Math.Max(s.Amount, 0m)).ToArray();
        var positionRest = orderedFunds.SelectMany(f => f.Positions).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Amount);
        var releases = new List<PlannedRelease>();
        var missing = new Dictionary<(int Share, CurrencyId From, CurrencyId To), decimal>();

        IEnumerable<ReservePosition> Ordered(IEnumerable<ReservePosition> positions, CurrencyId first) =>
            positions
                .OrderBy(p => p.CurrencyId == first ? 0 : 1)
                .ThenBy(p => rates.OrderKey(p.CurrencyId), StringComparer.Ordinal)
                .ThenBy(p => p.Id);

        void Release(int index, FundId fundId, ReservePosition position)
        {
            var share = request.Shares[index];
            var rest = positionRest[position.Id];
            if (shareRest[index] <= 0m || rest <= 0m)
            {
                return;
            }

            if (rates.Rate(share.CurrencyId, position.CurrencyId) is not { } rate)
            {
                missing.TryAdd((index, share.CurrencyId, position.CurrencyId), shareRest[index]);
                return;
            }

            decimal source, amount;
            if (share.CurrencyId == position.CurrencyId)
            {
                amount = Math.Min(shareRest[index], rest);
                source = amount;
            }
            else
            {
                var full = Down(shareRest[index] * rate.Value, rates.Digits(position.CurrencyId));
                if (full >= rest)
                {
                    amount = rest;
                    source = Math.Min(Up(rest / rate.Value, rates.Digits(share.CurrencyId)), shareRest[index]);
                }
                else
                {
                    amount = full;
                    source = shareRest[index];
                }
            }

            if (amount <= 0m)
            {
                return;
            }

            shareRest[index] -= source;
            positionRest[position.Id] = rest - amount;
            // Two parts on one account releasing one position give one line per (position, source account).
            var existing = releases.FindIndex(r =>
                r.FundId == fundId && r.AllocationId == position.Id && r.SourceAccountId == share.AccountId);
            if (existing >= 0)
            {
                var line = releases[existing];
                releases[existing] = line with { SourceAmount = line.SourceAmount + source, Amount = line.Amount + amount };
            }
            else
            {
                releases.Add(new PlannedRelease(fundId, position.Id, share.AccountId, source, amount, rate));
            }
        }

        // 1. Addressed positions on the account of each part.
        for (var index = 0; index < request.Shares.Count; index++)
        {
            var share = request.Shares[index];
            foreach (var (fundId, positions) in orderedFunds)
            {
                foreach (var position in Ordered(positions.Where(p => p.AccountId == share.AccountId), share.CurrencyId))
                {
                    Release(index, fundId, position);
                }
            }
        }

        // 2. General positions within what is left of the parts.
        for (var index = 0; index < request.Shares.Count; index++)
        {
            var share = request.Shares[index];
            foreach (var (fundId, positions) in orderedFunds)
            {
                foreach (var position in Ordered(positions.Where(p => p.AccountId is null), share.CurrencyId))
                {
                    Release(index, fundId, position);
                }
            }
        }

        if (missing.Count > 0)
        {
            return new PaymentReleasePlan(
                [],
                missing
                    .GroupBy(m => (m.Key.From, m.Key.To))
                    .Select(g => new MissingCoverageRate(g.Key.From, g.Key.To, g.Sum(m => m.Value)))
                    .ToList());
        }

        return new PaymentReleasePlan(releases, []);
    }

    private static decimal Down(decimal value, int digits) =>
        Math.Round(Math.Round(value, NoiseDigits, MidpointRounding.ToEven), digits, MidpointRounding.ToNegativeInfinity);

    private static decimal Up(decimal value, int digits) =>
        Math.Round(Math.Round(value, NoiseDigits, MidpointRounding.ToEven), digits, MidpointRounding.ToPositiveInfinity);
}

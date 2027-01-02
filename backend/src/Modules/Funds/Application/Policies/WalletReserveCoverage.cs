using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>An account of the wallet as the coverage sees it: current balance in its currency; IsActive — not archived.</summary>
public sealed record CoverageAccount(AccountId AccountId, CurrencyId CurrencyId, decimal Balance, bool IsActive);

/// <summary>A non-zero reserve position of an active fund (ADR-0032 §2): AccountId null — the whole wallet; Amount — nominal in CurrencyId.</summary>
public sealed record ReservePosition(Guid Id, FundId FundId, WalletId WalletId, AccountId? AccountId, CurrencyId CurrencyId, decimal Amount);

/// <summary>
/// One wallet for <see cref="ReservationCoverage.ForWallet"/>: its currency (the currency of the primary account, ADR-0032 §1),
/// the primary account, all accounts (archived included) and the positions of the active funds on it.
/// </summary>
public sealed record WalletCoverageInput(
    WalletId WalletId,
    CurrencyId WalletCurrencyId,
    AccountId? PrimaryAccountId,
    IReadOnlyList<CoverageAccount> Accounts,
    IReadOnlyList<ReservePosition> Positions);

/// <summary>
/// The one consistent set of current rates of a coverage calculation (ADR-0032 §3, ADR-0004) and the currency codes for the
/// stable order and the rounding. Rate(from, to) — units of "to" per one "from"; 1 for the same currency; null — no rate.
/// </summary>
public sealed class CoverageRates(
    IReadOnlyDictionary<(CurrencyId From, CurrencyId To), decimal?> rates,
    IReadOnlyDictionary<CurrencyId, string> codes)
{
    public static readonly CoverageRates None = new(new Dictionary<(CurrencyId, CurrencyId), decimal?>(), new Dictionary<CurrencyId, string>());

    public decimal? Rate(CurrencyId from, CurrencyId to) =>
        from == to ? 1m : rates.TryGetValue((from, to), out var rate) && rate is > 0m ? rate : null;

    /// <summary>The ISO code for the stable order; a currency without a known code is ordered by its id after the known ones.</summary>
    public string OrderKey(CurrencyId currencyId) =>
        codes.TryGetValue(currencyId, out var code) ? code : "~" + currencyId.Value.ToString("N");

    /// <summary>Digits of a converted amount (the same table as the client, CLDR); an unknown code — 2.</summary>
    public int Digits(CurrencyId currencyId) => CurrencyMinorUnits.Of(codes.GetValueOrDefault(currencyId));
}

/// <summary>A pair without a rate and the amount (in From) whose coverage or valuation it blocks (ADR-0032 §3).</summary>
public sealed record MissingCoverageRate(CurrencyId FromCurrencyId, CurrencyId ToCurrencyId, decimal Amount);

/// <summary>A part of a position covered by an account: Amount in the account currency (CurrencyId), PositionAmount in the position currency.</summary>
public sealed record CoveragePart(AccountId AccountId, CurrencyId CurrencyId, decimal Amount, decimal PositionAmount);

/// <summary>
/// Coverage of one position: nominal, parts, Deficit (uncovered, in the position currency) and the pairs without a rate.
/// IsProven — the deficit is exact; false — a needed rate is missing and the deficit is an upper bound.
/// </summary>
public sealed record PositionCoverage(
    ReservePosition Position,
    IReadOnlyList<CoveragePart> Parts,
    decimal Deficit,
    IReadOnlyList<MissingCoverageRate> MissingRates)
{
    public bool IsProven => MissingRates.Count == 0;
}

/// <summary>
/// Coverage of one account, in its currency: Reserved = full value of its addressed positions + the parts of general positions
/// it covers (+ on the primary account the uncovered rest of the general positions — the full value of all reserves is
/// subtracted once, ADR-0032 §3); Free = Balance − Reserved, Deficit per <see cref="ReservationCoverage.WalletDeficit"/>.
/// FreeIsProven — false when a rate needed to prove the free part is missing (no reserve increase, no automatic spill);
/// Addressed — the full value of its addressed positions alone.
/// </summary>
public sealed record AccountCoverageResult(
    AccountId AccountId, CurrencyId CurrencyId, decimal Balance, decimal Reserved, decimal Addressed, bool FreeIsProven)
{
    public decimal Free => ReservationCoverage.Free(Balance, Reserved);

    public decimal Deficit => ReservationCoverage.WalletDeficit(Balance, Reserved);

    /// <summary>
    /// True when an addressed position on this account has no rate to its currency: Addressed leaves it out, the free part
    /// after the addressed positions is unknown. A missing rate of a general position alone does not set it.
    /// </summary>
    public bool AddressedIsUnknown { get; init; }
}

/// <summary>Result of <see cref="ReservationCoverage.ForWallet"/>.</summary>
public sealed record WalletCoverage(
    WalletId WalletId,
    CurrencyId WalletCurrencyId,
    IReadOnlyList<AccountCoverageResult> Accounts,
    IReadOnlyList<PositionCoverage> Positions,
    decimal GeneralDeficit,
    IReadOnlyList<MissingCoverageRate> MissingRates)
{
    public AccountCoverageResult? Account(AccountId accountId) => Accounts.FirstOrDefault(a => a.AccountId == accountId);

    public PositionCoverage? Position(Guid positionId) => Positions.FirstOrDefault(p => p.Position.Id == positionId);

    public bool IsProven => MissingRates.Count == 0;

    /// <summary>The set of rates the coverage was computed with.</summary>
    public CoverageRates Rates { get; init; } = CoverageRates.None;
}

public static partial class ReservationCoverage
{
    /// <summary>
    /// The coverage of ADR-0032 §3 for one wallet — the single rule for commands, cards, spills and reports (#158):
    /// <list type="number">
    /// <item>addressed positions, each valued in its account currency; their deficit stays on that account (each addressed
    /// position shows the account shortage up to its value);</item>
    /// <item>general positions over the positive free part (after step 1) of the active accounts, in three passes over the
    /// wallet: the account of the same currency; the primary account; the other accounts;</item>
    /// </list>
    /// within a pass positions by currency code, then position id, accounts by id. One free amount is never spent twice; the
    /// result does not change the positions. Converted parts are rounded by the currency rules; the rounding rest goes once
    /// into the last part that completes a position, never above the account's free part. The uncovered rest of the general
    /// positions is valued in the wallet currency and added to the primary account, so that
    /// available = Σ balance − full value of all reserves, subtracted once. A missing rate is never taken as 0 or 1:1 — the
    /// pair and the amount are reported, the affected account's free part is unproven. An account with an addressed position
    /// that cannot be valued has an unknown free part: it covers no general positions (they go to the other accounts), and
    /// an uncovered rest of a general position that it might have covered is unproven (the blocking pair is named on it); a valued
    /// addressed position on it is not proven covered either (the shared account shortage is unknown: its deficit is the upper
    /// bound — the whole position — unless the valued positions alone already leave it uncovered).
    /// </summary>
    public static WalletCoverage ForWallet(WalletCoverageInput input, CoverageRates rates)
    {
        var accounts = input.Accounts.ToDictionary(a => a.AccountId);
        var free = input.Accounts.ToDictionary(a => a.AccountId, a => a.Balance);
        var reserved = input.Accounts.ToDictionary(a => a.AccountId, _ => 0m);
        var addressedValue = input.Accounts.ToDictionary(a => a.AccountId, _ => 0m);
        var unproven = new HashSet<AccountId>();
        // Accounts with an addressed position that could not be valued (no rate): their free part is unknown (Codex P2 on #183).
        var unvalued = new Dictionary<AccountId, List<MissingCoverageRate>>();
        var walletMissing = new List<MissingCoverageRate>();
        var results = new List<PositionCoverage>();

        IEnumerable<ReservePosition> Ordered(IEnumerable<ReservePosition> positions) =>
            positions.OrderBy(p => rates.OrderKey(p.CurrencyId), StringComparer.Ordinal).ThenBy(p => p.Id);

        // 1. Addressed positions, valued in the currency of their account. Their deficit stays on the account (ADR-0032 §3):
        // the account shortage is shown on each of its positions up to the position's value (ADR-0010 §4 — each fund sees
        // the part of the shortage it may be affected by), never spread by an order between the funds.
        var valued = new List<(ReservePosition Position, CoverageAccount Account, decimal Rate, decimal Value)>();
        foreach (var position in Ordered(input.Positions.Where(p => p.AccountId is not null)))
        {
            var account = accounts.GetValueOrDefault(position.AccountId!.Value);
            if (account is null)
            {
                // The account is not in the wallet (not expected: an account belongs to one wallet) — nothing covers it.
                results.Add(new PositionCoverage(position, [], position.Amount, []));
                continue;
            }

            if (rates.Rate(position.CurrencyId, account.CurrencyId) is not { } rate)
            {
                var missing = new MissingCoverageRate(position.CurrencyId, account.CurrencyId, position.Amount);
                walletMissing.Add(missing);
                unproven.Add(account.AccountId);
                if (!unvalued.TryGetValue(account.AccountId, out var blocking))
                {
                    unvalued[account.AccountId] = blocking = [];
                }

                blocking.Add(missing);
                results.Add(new PositionCoverage(position, [], position.Amount, [missing]));
                continue;
            }

            var value = Convert(position.Amount, position.CurrencyId, account.CurrencyId, rate, rates);
            free[account.AccountId] -= value;
            reserved[account.AccountId] += value;
            addressedValue[account.AccountId] += value;
            valued.Add((position, account, rate, value));
        }

        foreach (var (position, account, rate, value) in valued)
        {
            var accountDeficit = WalletDeficit(account.Balance, addressedValue[account.AccountId]);
            var deficit = Math.Min(value, accountDeficit);
            if (deficit < value && unvalued.TryGetValue(account.AccountId, out var neighbours))
            {
                // A neighbour addressed position on the same account has no value: the account shortage it shares is unknown, so
                // the coverage of this valued position is not proven — its deficit is an upper bound (the full position) and the
                // blocking pairs are named on it (counted once in the wallet's MissingRates). Proven only when the known
                // positions alone already leave this one fully uncovered (external critic on PR #190).
                results.Add(new PositionCoverage(position, [], position.Amount, neighbours));
                continue;
            }

            var covered = value - deficit;
            var coveredInPosition = deficit == 0m
                ? position.Amount
                : Math.Min(Back(covered, position.CurrencyId, account.CurrencyId, rate, rates), position.Amount);
            IReadOnlyList<CoveragePart> parts = covered > 0m
                ? [new CoveragePart(account.AccountId, account.CurrencyId, covered, coveredInPosition)]
                : [];
            results.Add(new PositionCoverage(position, parts, position.Amount - coveredInPosition, []));
        }

        // 2. General positions over the positive free parts, three passes.
        var general = Ordered(input.Positions.Where(p => p.AccountId is null)).ToList();
        var remaining = general.ToDictionary(p => p.Id, p => p.Amount);
        var generalParts = general.ToDictionary(p => p.Id, _ => new List<CoveragePart>());
        var generalMissing = general.ToDictionary(p => p.Id, _ => new List<MissingCoverageRate>());
        var generalBlocked = general.ToDictionary(p => p.Id, _ => new List<MissingCoverageRate>());
        var active = input.Accounts.Where(a => a.IsActive).OrderBy(a => a.AccountId.Value).ToList();
        var primary = input.PrimaryAccountId is { } primaryId ? active.FirstOrDefault(a => a.AccountId == primaryId) : null;

        void Cover(ReservePosition position, CoverageAccount account)
        {
            var rest = remaining[position.Id];
            if (rest <= 0m || free[account.AccountId] <= 0m)
            {
                return;
            }

            if (unvalued.TryGetValue(account.AccountId, out var blocking))
            {
                // Its free part is unknown (an addressed position there has no value): it never covers general positions, they go
                // to the other accounts. If a rest stays, the position's deficit is an upper bound — the blocking pairs are named on
                // it (already counted once in the wallet's MissingRates).
                generalBlocked[position.Id].AddRange(blocking.Where(b => !generalBlocked[position.Id].Contains(b)));
                return;
            }

            if (rates.Rate(position.CurrencyId, account.CurrencyId) is not { } rate)
            {
                generalMissing[position.Id].Add(new MissingCoverageRate(position.CurrencyId, account.CurrencyId, rest));
                unproven.Add(account.AccountId);
                return;
            }

            var available = free[account.AccountId];
            var need = rest * rate;
            decimal taken, coveredInPosition;
            if (available >= need)
            {
                // The last part of the position: the rounding rest goes here, once, never above the free part.
                taken = Math.Min(Convert(rest, position.CurrencyId, account.CurrencyId, rate, rates), available);
                coveredInPosition = rest;
            }
            else
            {
                taken = available;
                coveredInPosition = Math.Min(Back(taken, position.CurrencyId, account.CurrencyId, rate, rates), rest);
            }

            if (taken <= 0m)
            {
                return;
            }

            free[account.AccountId] -= taken;
            reserved[account.AccountId] += taken;
            remaining[position.Id] = rest - coveredInPosition;
            generalParts[position.Id].Add(new CoveragePart(account.AccountId, account.CurrencyId, taken, coveredInPosition));
        }

        foreach (var position in general)
        {
            foreach (var account in active.Where(a => a.CurrencyId == position.CurrencyId))
            {
                Cover(position, account);
            }
        }

        if (primary is not null)
        {
            foreach (var position in general.Where(p => p.CurrencyId != primary.CurrencyId))
            {
                Cover(position, primary);
            }
        }

        foreach (var position in general)
        {
            foreach (var account in active.Where(a => a.CurrencyId != position.CurrencyId && a != primary))
            {
                Cover(position, account);
            }
        }

        // The uncovered rest of the general positions: valued in the wallet currency, carried by the primary account.
        var generalDeficit = 0m;
        foreach (var position in general)
        {
            var rest = remaining[position.Id];
            if (rest > 0m)
            {
                if (rates.Rate(position.CurrencyId, input.WalletCurrencyId) is { } rate)
                {
                    var value = Convert(rest, position.CurrencyId, input.WalletCurrencyId, rate, rates);
                    generalDeficit += value;
                    if (primary is not null && primary.CurrencyId == input.WalletCurrencyId)
                    {
                        reserved[primary.AccountId] += value;
                    }
                }
                else if (!generalMissing[position.Id].Any(m => m.ToCurrencyId == input.WalletCurrencyId))
                {
                    // The same pair already blocked a pass (the primary account is in the wallet currency): reported once.
                    generalMissing[position.Id].Add(new MissingCoverageRate(position.CurrencyId, input.WalletCurrencyId, rest));
                }
            }

            walletMissing.AddRange(generalMissing[position.Id]);
            IReadOnlyList<MissingCoverageRate> positionMissing = rest > 0m
                ? [.. generalMissing[position.Id], .. generalBlocked[position.Id]]
                : generalMissing[position.Id];
            results.Add(new PositionCoverage(position, generalParts[position.Id], rest, positionMissing));
        }

        return new WalletCoverage(
            input.WalletId,
            input.WalletCurrencyId,
            input.Accounts
                .Select(a => new AccountCoverageResult(
                    a.AccountId, a.CurrencyId, a.Balance, reserved[a.AccountId], addressedValue[a.AccountId], !unproven.Contains(a.AccountId))
                    {
                        AddressedIsUnknown = unvalued.ContainsKey(a.AccountId),
                    })
                .ToList(),
            results,
            generalDeficit,
            walletMissing
                .GroupBy(m => (m.FromCurrencyId, m.ToCurrencyId))
                .Select(g => new MissingCoverageRate(g.Key.FromCurrencyId, g.Key.ToCurrencyId, g.Sum(m => m.Amount)))
                .ToList())
        {
            Rates = rates,
        };
    }

    /// <summary>
    /// How much more can be reserved without a new or larger deficit (ADR-0032 §3: general positions may be redistributed):
    /// for an account — its free part after its addressed positions, within the free parts of the whole wallet; for the
    /// whole wallet — the free parts of all active accounts. In <paramref name="currencyId"/> (the currency of the position),
    /// rounded down; free parts
    /// without a rate to it do not count (unproven); an account target with an unvalued addressed position — 0.
    /// </summary>
    public static decimal Available(WalletCoverage coverage, AccountId? accountId, CurrencyId currencyId, IReadOnlyCollection<AccountId> activeAccounts)
    {
        var rates = coverage.Rates;
        var slack = 0m;
        foreach (var account in coverage.Accounts.Where(a => activeAccounts.Contains(a.AccountId) && a.FreeIsProven && a.Free > 0m))
        {
            if (rates.Rate(account.CurrencyId, currencyId) is { } rate)
            {
                slack += account.CurrencyId == currencyId
                    ? account.Free
                    : Math.Round(account.Free * rate, rates.Digits(currencyId), MidpointRounding.ToZero);
            }
        }

        if (accountId is not { } id || coverage.Account(id) is not { } target)
        {
            return slack;
        }

        if (target.AddressedIsUnknown)
        {
            // An addressed position on the target has no value: its free part after the addressed positions is unknown, nothing
            // more may be reserved on it (ADR-0032 §3 «запретить увеличение там, где доступность нельзя доказать»).
            return 0m;
        }

        // The free part of the account after its addressed positions only (the general parts on it may move elsewhere).
        var afterAddressed = target.Balance - target.Addressed;
        if (target.CurrencyId != currencyId)
        {
            afterAddressed = rates.Rate(target.CurrencyId, currencyId) is { } toTarget
                ? Math.Round(afterAddressed * toTarget, rates.Digits(currencyId), MidpointRounding.ToZero)
                : 0m;
        }

        return Math.Max(0m, Math.Min(afterAddressed, slack));
    }

    private static decimal Convert(decimal amount, CurrencyId from, CurrencyId to, decimal rate, CoverageRates rates) =>
        from == to ? amount : Math.Round(amount * rate, rates.Digits(to), MidpointRounding.AwayFromZero);

    private static decimal Back(decimal amount, CurrencyId from, CurrencyId to, decimal rate, CoverageRates rates) =>
        from == to ? amount : Math.Round(amount / rate, rates.Digits(from), MidpointRounding.ToZero);
}

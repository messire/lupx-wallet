using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Why a linked payment is released (#159, clarification 3 of #174): a repeated request must not distribute again, an edit must.
/// </summary>
public enum PaymentReleaseIntent
{
    /// <summary>A new spending or loan payment. A payment already processed (<see cref="PaymentReleaseFact"/>) is a repeat — no-op.</summary>
    Payment,

    /// <summary>
    /// The operation counts again (restored, or an expense again after a type change): a cancelled distribution is planned again
    /// from the current positions of all the funds; a distribution that still counts is a repeat — no-op.
    /// </summary>
    Restore,

    /// <summary>
    /// The operation was edited (Expense → Expense): the distribution is planned again from the positions after a virtual
    /// cancellation of the previous lines of every fund and replaces them atomically. Unchanged payment facts (the fingerprint of
    /// <see cref="PaymentReleaseFact"/>) are a repeat — no-op, whatever the rates or positions now and however much was released.
    /// </summary>
    Edit,
}

/// <summary>
/// The linked payment to release (contract #159 §1.3): the operation, the wallet of its Main posting, its currency and date, its
/// postings (Main first, then the spill parts — the order of the paying parts), the optional manual rate of the fund spending
/// (operation currency → <see cref="ManualRateCurrencyId"/>, the fund currency), the optional R3 factor (what the target still
/// needs / what the operation is worth, &lt; 1 scales the parts down) and, for an edit, the previous wallets (locked too).
/// </summary>
public sealed record PaymentReleaseContext(
    OperationId OperationId,
    WalletId WalletId,
    CurrencyId OperationCurrencyId,
    DateOnly OperationDate,
    IReadOnlyList<PostingFact> Postings)
{
    public PaymentReleaseIntent Intent { get; init; } = PaymentReleaseIntent.Payment;

    public decimal? ManualRate { get; init; }

    public CurrencyId? ManualRateCurrencyId { get; init; }

    public decimal Factor { get; init; } = 1m;

    public IReadOnlyList<WalletId> PreviousWalletIds { get; init; } = [];

    /// <summary>Edit only: the operation date changed (the rate on the date may differ) — never a repeat.</summary>
    public bool DateChanged { get; init; }

    /// <summary>The wallets whose locks the release takes, in ascending order (contract #159 §1.3).</summary>
    public IEnumerable<WalletId> LockedWallets => PreviousWalletIds.Append(WalletId);
}

/// <summary>What a release or a restore did: <see cref="Amount"/> — the total (a sum over currencies); <see cref="Changed"/> — anything to save.</summary>
public sealed record PaymentReleaseOutcome(decimal Amount, bool Changed);

/// <summary>
/// The single application point of a linked payment release (ADR-0032 §4; contract #159 §1.3) for every path: a fund spending
/// (FundSpendingWorkflow), a loan payment, a restored or edited operation (ReleaseLinkedReserveCommand) and a cancelled one
/// (RestoreLinkedReserveCommand). It collects one set of rates (one currency; the rate of the payment for its pair — a spill part
/// gives amount / covered both ways; the manual rate of the spending and its inverse; the rate on the operation date —
/// IExchangeRateLookup, cross rates by ADR-0004; the current rate is never used for a fact), plans with the pure
/// <see cref="PaymentReleasePlanner"/> and applies the lines to the funds (<see cref="Fund.ReleaseForPayment"/>). A missing rate
/// refuses the whole write (<see cref="FundReleaseRateMissingException"/>, 409): the caller's transaction rolls the operation, the
/// lines and the journal back. Rates and currency codes are read only when a plan needs them. The caller takes the wallet locks
/// (<see cref="LockAsync"/>, ascending WalletId, re-entrant) before loading the funds and saves after.
/// </summary>
public sealed class PaymentReleaseService(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IWalletBalanceGateway walletBalanceGateway)
{
    private static readonly IReadOnlyDictionary<CurrencyId, string> NoCodes = new Dictionary<CurrencyId, string>();

    /// <summary>Takes the locks of the given wallets in ascending WalletId order (duplicates skipped).</summary>
    public async Task LockAsync(IEnumerable<WalletId> walletIds, CancellationToken cancellationToken)
    {
        foreach (var walletId in walletIds.Select(w => w.Value).Distinct().Order())
        {
            await unitOfWork.AcquireWalletLockAsync(new WalletId(walletId), cancellationToken);
        }
    }

    /// <summary>
    /// Distributes the payment over the positions of <paramref name="funds"/> (closed ones are skipped) and replaces the lines of
    /// the operation in each of them. Returns the released total (a sum over currencies — only "anything released" is meaningful).
    /// Does not save.
    /// </summary>
    public async Task<decimal> ReleaseAsync(PaymentReleaseContext context, IReadOnlyList<Fund> funds, CancellationToken cancellationToken) =>
        (await ReleaseWithOutcomeAsync(context, funds, cancellationToken)).Amount;

    /// <summary>
    /// <see cref="ReleaseAsync"/> that also says whether anything is to be saved (<see cref="PaymentReleaseOutcome.Changed"/>: a line,
    /// a journal event or the processed payment facts changed; a repeat changes nothing).
    /// </summary>
    public async Task<PaymentReleaseOutcome> ReleaseWithOutcomeAsync(
        PaymentReleaseContext context, IReadOnlyList<Fund> funds, CancellationToken cancellationToken)
    {
        var operationId = context.OperationId;
        IReadOnlyDictionary<CurrencyId, string>? codes = null;
        var paid = SharesOf(context.Postings);
        var shares = paid;
        if (context.Factor < 1m)
        {
            codes = await CodesAsync(cancellationToken);
            var scaled = new ReleaseRates(new Dictionary<(CurrencyId, CurrencyId), ReleaseRate>(), codes);
            shares = shares
                .Select(s => s with { Amount = Math.Round(s.Amount * Math.Max(context.Factor, 0m), scaled.Digits(s.CurrencyId), MidpointRounding.ToNegativeInfinity) })
                .Where(s => s.Amount > 0m)
                .ToList();
        }

        // The repeat is decided by the payment facts as a whole (critic GPT_FIX 0201 of #174), never per fund nor by how much of
        // the payment a fund released: the uncovered rest of a processed payment is never taken on a repeat, a payment that
        // released nothing stays processed, and a changed payment is planned again over every fund together.
        var fingerprint = FingerprintOf(context);
        var fact = await repository.FindPaymentReleaseFactAsync(operationId, cancellationToken);
        var active = funds.Where(f => f.IsActive).OrderBy(f => f.CreatedAt).ThenBy(f => f.Id.Value).ToList();
        if (IsRepeat(context, fact, fingerprint, active, shares, paid))
        {
            return new PaymentReleaseOutcome(0m, false);
        }

        var now = DateTimeOffset.UtcNow;
        var factChanged = true;
        if (fact is null)
        {
            repository.AddPaymentReleaseFact(PaymentReleaseFact.Create(operationId, fingerprint, now));
        }
        else
        {
            factChanged = fact.Released(fingerprint, now);
        }

        var targets = active;
        if (targets.Count == 0)
        {
            return new PaymentReleaseOutcome(0m, factChanged);
        }

        var eventsBefore = targets.Sum(f => f.DomainEvents.Count);

        var request = new PaymentReleaseRequest(context.WalletId, shares);
        var releasable = targets.Select(f => new ReleasableFund(f.Id, f.CreatedAt, VirtualPositions(f, operationId))).ToList();
        var plan = await PlanAsync(context, request, releasable, codes, cancellationToken);

        var released = 0m;
        foreach (var fund in targets)
        {
            var lines = plan.Releases
                .Where(r => r.FundId == fund.Id)
                .Select(r => new PaymentReleaseLine(
                    r.AllocationId,
                    r.SourceAccountId,
                    r.SourceAmount,
                    r.Amount,
                    r.Rate.Kind == ReleaseRateKind.Same ? null : r.Rate.Value,
                    r.Rate.Kind,
                    r.Rate.Kind == ReleaseRateKind.Historical ? r.Rate.AsOf : null))
                .ToList();

            var previous = fund.ActivePaymentReleases(operationId);
            if (previous.Count > 0 && !SameLines(previous, lines))
            {
                // An edit cancels the previous lines first: the archive checks of a cancellation apply (clarification 1).
                var blocked = await BlockedAsync(previous, cancellationToken);
                if (blocked.Count == previous.Count)
                {
                    continue;
                }

                if (blocked.Count > 0)
                {
                    throw new FundPaymentRestoreBlockedException(blocked.Select(r => r.AllocationId).Distinct().ToList());
                }
            }

            fund.ReleaseForPayment(operationId, lines);
            released += lines.Sum(l => l.Amount);
        }

        return new PaymentReleaseOutcome(released, factChanged || targets.Sum(f => f.DomainEvents.Count) != eventsBefore);
    }

    /// <summary>
    /// The operation was cancelled (deleted, or no longer an expense): every active line of it in the active funds comes back to
    /// its position exactly once, not limited by the free funds (ADR-0032 §4, §5 example 3). Locks the wallets of the lines in
    /// ascending order. A position of an archived account or wallet gets nothing back (the archive checks stay): when every line
    /// is such, nothing changes (the lines keep their amounts); when only part of them is, the whole cancellation is refused
    /// (<see cref="FundPaymentRestoreBlockedException"/>) instead of silently skipping part of the operation. Returns the restored
    /// total. Does not save.
    /// </summary>
    public async Task<decimal> RestoreAsync(OperationId operationId, CancellationToken cancellationToken) =>
        (await RestoreWithOutcomeAsync(operationId, cancellationToken)).Amount;

    /// <summary><see cref="RestoreAsync"/> that also says whether anything is to be saved (the lines or the payment facts changed).</summary>
    public async Task<PaymentReleaseOutcome> RestoreWithOutcomeAsync(OperationId operationId, CancellationToken cancellationToken)
    {
        var fact = await repository.FindPaymentReleaseFactAsync(operationId, cancellationToken);
        var funds = await repository.GetActiveWithLinkedReleaseAsync(operationId, cancellationToken);
        var lines = funds.SelectMany(f => f.ActivePaymentReleases(operationId)).ToList();
        if (lines.Count == 0)
        {
            // A payment that released nothing is cancelled too: its restore distributes it again once.
            return new PaymentReleaseOutcome(0m, fact?.Cancelled(DateTimeOffset.UtcNow) ?? false);
        }

        await LockAsync(lines.Select(r => r.WalletId), cancellationToken);
        var blocked = await BlockedAsync(lines, cancellationToken);
        if (blocked.Count == lines.Count)
        {
            // Nothing can come back: the lines keep their amounts and the distribution still counts.
            return new PaymentReleaseOutcome(0m, false);
        }

        if (blocked.Count > 0)
        {
            throw new FundPaymentRestoreBlockedException(blocked.Select(r => r.AllocationId).Distinct().ToList());
        }

        fact?.Cancelled(DateTimeOffset.UtcNow);
        return new PaymentReleaseOutcome(funds.Sum(f => f.RestorePaymentRelease(operationId)), true);
    }

    /// <summary>
    /// The fingerprint of the payment facts a distribution is planned from (SHA-256, hex): the wallet, the operation currency and
    /// date, every posting in order (account, wallet, currency, amount, role, covered amount, rate, manual flag) and the manual rate
    /// of the spending with its currency. Amounts are normalized (100 and 100.00 are one fact). Not included: the rates on the date,
    /// the positions of the funds and the R3 factor — what the funds can take now, not what was paid.
    /// </summary>
    public static string FingerprintOf(PaymentReleaseContext context)
    {
        static string N(decimal? value) => value is { } v ? v.ToString("0.############################", CultureInfo.InvariantCulture) : "-";
        var text = new StringBuilder("v1")
            .Append('|').Append(context.WalletId.Value)
            .Append('|').Append(context.OperationCurrencyId.Value)
            .Append('|').Append(context.OperationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Append('|').Append(N(context.ManualRate))
            .Append('|').Append(context.ManualRate is null ? "-" : context.ManualRateCurrencyId?.Value.ToString() ?? "-");
        foreach (var p in context.Postings)
        {
            text.Append("|P:").Append(p.AccountId.Value).Append(':').Append(p.WalletId.Value).Append(':').Append(p.CurrencyId.Value)
                .Append(':').Append(N(p.Amount)).Append(':').Append(p.Role).Append(':').Append(N(p.CoveredAmount))
                .Append(':').Append(N(p.Rate)).Append(':').Append(p.IsManualRate ? 'M' : '-');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// A repeated request (no-op) or a payment to distribute. With the processed facts (#159): a payment event is a repeat once the
    /// payment was processed; a restore — while its distribution counts; an edit — while it counts and the facts are the same.
    /// Without them (processed before the facts were kept): the former rule over the lines of all the funds together — any line
    /// (a payment), an active line (a restore), active lines that fully explain the unchanged date and parts (an edit).
    /// </summary>
    private static bool IsRepeat(
        PaymentReleaseContext context,
        PaymentReleaseFact? fact,
        string fingerprint,
        IReadOnlyList<Fund> funds,
        IReadOnlyList<PaymentShare> shares,
        IReadOnlyList<PaymentShare> paid)
    {
        if (fact is not null)
        {
            return context.Intent switch
            {
                PaymentReleaseIntent.Payment => true,
                PaymentReleaseIntent.Restore => fact.IsReleased,
                _ => fact.IsReleased && !context.DateChanged && fact.Fingerprint == fingerprint,
            };
        }

        var operationId = context.OperationId;
        var active = funds.SelectMany(f => f.ActivePaymentReleases(operationId)).ToList();
        return context.Intent switch
        {
            PaymentReleaseIntent.Payment => funds.Any(f => f.LinkedReleases.Any(r => r.OperationId == operationId)),
            PaymentReleaseIntent.Restore => active.Count > 0,
            _ => active.Count > 0 && !context.DateChanged && (Explains(active, shares) || Explains(active, paid)),
        };
    }

    /// <summary>The paying parts: the postings with a negative amount, per account in the order of the postings, positive.</summary>
    public static IReadOnlyList<PaymentShare> SharesOf(IReadOnlyList<PostingFact> postings)
    {
        var shares = new List<PaymentShare>();
        foreach (var posting in postings.Where(p => p.Amount < 0m))
        {
            var index = shares.FindIndex(s => s.AccountId == posting.AccountId);
            if (index >= 0)
            {
                shares[index] = shares[index] with { Amount = shares[index].Amount - posting.Amount };
            }
            else
            {
                shares.Add(new PaymentShare(posting.AccountId, posting.CurrencyId, -posting.Amount));
            }
        }

        return shares;
    }

    private async Task<PaymentReleasePlan> PlanAsync(
        PaymentReleaseContext context,
        PaymentReleaseRequest request,
        IReadOnlyList<ReleasableFund> funds,
        IReadOnlyDictionary<CurrencyId, string>? codes,
        CancellationToken cancellationToken)
    {
        var known = KnownRates(context);
        var attempted = new HashSet<(CurrencyId From, CurrencyId To)>();
        while (true)
        {
            var plan = PaymentReleasePlanner.Plan(request, funds, new ReleaseRates(known, codes ?? NoCodes));
            if (!plan.IsComplete)
            {
                var pairs = plan.MissingRates.Select(m => (m.FromCurrencyId, m.ToCurrencyId)).Where(attempted.Add).ToList();
                if (pairs.Count > 0)
                {
                    foreach (var (from, to) in pairs)
                    {
                        if (await exchangeRateLookup.GetHistoricalRateAsync(from, to, context.OperationDate, cancellationToken) is { } rate
                            && rate.Rate > 0m)
                        {
                            known[(from, to)] = new ReleaseRate(rate.Rate, ReleaseRateKind.Historical, rate.RatesAsOfDate);
                        }
                    }

                    continue;
                }
            }

            // Digits and the order of currencies matter only once a conversion is planned (or a pair is reported).
            if (codes is null && (!plan.IsComplete || plan.Releases.Any(r => r.Rate.Kind != ReleaseRateKind.Same)))
            {
                codes = await CodesAsync(cancellationToken);
                continue;
            }

            if (!plan.IsComplete)
            {
                var names = codes ?? NoCodes;
                throw new FundReleaseRateMissingException(plan.MissingRates
                    .Select(m => (Code(names, m.FromCurrencyId), Code(names, m.ToCurrencyId), m.Amount))
                    .ToList());
            }

            return plan;
        }
    }

    /// <summary>
    /// The rates a payment itself fixes, by priority (contract #159 §1.3): the payment rate of each spill part (operation currency
    /// ↔ account currency: |amount| / covered and back), then the manual rate of the spending (operation → fund currency and back).
    /// The rate on the operation date is looked up only for the pairs a plan still misses.
    /// </summary>
    private static Dictionary<(CurrencyId From, CurrencyId To), ReleaseRate> KnownRates(PaymentReleaseContext context)
    {
        var rates = new Dictionary<(CurrencyId From, CurrencyId To), ReleaseRate>();
        var operationCurrency = context.OperationCurrencyId;
        foreach (var posting in context.Postings.Where(p =>
                     p.Role == PostingRole.Spill && p.Amount < 0m && p.CoveredAmount is > 0m && p.CurrencyId != operationCurrency))
        {
            var paid = -posting.Amount;
            var covered = posting.CoveredAmount!.Value;
            rates.TryAdd((operationCurrency, posting.CurrencyId), new ReleaseRate(paid / covered, ReleaseRateKind.Payment, null));
            rates.TryAdd((posting.CurrencyId, operationCurrency), new ReleaseRate(covered / paid, ReleaseRateKind.Payment, null));
        }

        if (context.ManualRate is > 0m and var manual
            && context.ManualRateCurrencyId is { } fundCurrency
            && fundCurrency != operationCurrency)
        {
            rates.TryAdd((operationCurrency, fundCurrency), new ReleaseRate(manual, ReleaseRateKind.Manual, null));
            rates.TryAdd((fundCurrency, operationCurrency), new ReleaseRate(1m / manual, ReleaseRateKind.Manual, null));
        }

        return rates;
    }

    /// <summary>
    /// The positions of the fund as the planner sees them: the current nominal plus what the operation keeps released from it
    /// (the virtual cancellation of the previous lines — an edit plans from the state before the operation; contract C0).
    /// </summary>
    private static IReadOnlyList<ReservePosition> VirtualPositions(Fund fund, OperationId operationId)
    {
        var releasedBack = fund.ActivePaymentReleases(operationId)
            .GroupBy(r => r.AllocationId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        return fund.Allocations
            .Select(a => new ReservePosition(a.Id, fund.Id, a.WalletId, a.AccountId, a.CurrencyId, a.Amount + releasedBack.GetValueOrDefault(a.Id)))
            .Where(p => p.Amount > 0m)
            .ToList();
    }

    /// <summary>
    /// An edit repeats the stored distribution when every paying part is fully explained by the stored lines of its account and
    /// no stored line comes from an account that no longer pays. A part that released nothing or only partly is not explained:
    /// the edit is planned again.
    /// </summary>
    private static bool Explains(IReadOnlyList<FundLinkedRelease> lines, IReadOnlyList<PaymentShare> shares) =>
        lines.All(l => shares.Any(s => s.AccountId == l.SourceAccountId))
        && shares.All(s => lines.Where(l => l.SourceAccountId == s.AccountId).Sum(l => l.SourceAmount) == s.Amount);

    private static bool SameLines(IReadOnlyList<FundLinkedRelease> stored, IReadOnlyList<PaymentReleaseLine> lines) =>
        stored.Count == lines.Count && lines.All(line => stored.Any(r => r.ToLine() == line));

    /// <summary>
    /// The lines whose position can take no reserve back: its wallet is archived (or gone), or it is an addressed position of an
    /// archived (or deleted) account. A general position is never blocked by an account that paid or temporarily covered it
    /// (ADR-0032 §4, last sentence). One read of the accounts per wallet.
    /// </summary>
    private async Task<IReadOnlyList<FundLinkedRelease>> BlockedAsync(
        IReadOnlyList<FundLinkedRelease> lines, CancellationToken cancellationToken)
    {
        var accountsOf = new Dictionary<WalletId, IReadOnlyList<AccountBalanceInfo>>();
        var blocked = new List<FundLinkedRelease>();
        foreach (var line in lines)
        {
            if (!accountsOf.TryGetValue(line.WalletId, out var accounts))
            {
                accounts = await walletBalanceGateway.GetAccountsAsync(line.WalletId, cancellationToken);
                accountsOf[line.WalletId] = accounts;
            }

            var walletArchived = accounts.Count == 0 || accounts.Any(a => a.IsWalletArchived);
            var accountBlocked = line.AccountId is { } accountId
                && accounts.FirstOrDefault(a => a.Id == accountId) is not { IsArchived: false };
            if (walletArchived || accountBlocked)
            {
                blocked.Add(line);
            }
        }

        return blocked;
    }

    private async Task<IReadOnlyDictionary<CurrencyId, string>> CodesAsync(CancellationToken cancellationToken) =>
        (await currencyLookup.GetAllAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Code);

    private static string Code(IReadOnlyDictionary<CurrencyId, string> codes, CurrencyId currencyId) =>
        codes.TryGetValue(currencyId, out var code) ? code : currencyId.Value.ToString();
}

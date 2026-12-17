using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// #126: an append-only line of the reserve journal of a fund — one change of an allocation (a reserve or a release) with the
/// business date it happened on, written together with the change (Infrastructure, from the <see cref="Events.FundReserved"/> /
/// <see cref="Events.FundReleased"/> events of the same save). Not part of the aggregate (it is never loaded with the fund): the
/// dated fact of a contribution, which the allocation itself does not keep. A contribution of a month is a reserve of reason
/// Manual or Contribution minus a release of reason Manual or ContributionUndone; a release by a spending or a loan payment is a
/// repayment, not a cancelled contribution. Amount is signed, in the account currency.
/// </summary>
public sealed class FundReserveEntry
{
    public Guid Id { get; private set; }
    public FundId FundId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId AccountId { get; private set; }
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Positive — reserved, negative — released (account currency).</summary>
    public decimal Amount { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    /// <summary><c>Reserve:{FundReserveReason}</c> or <c>Release:{FundReleaseReason}</c>.</summary>
    public string Reason { get; private set; } = string.Empty;

    public Guid? OperationId { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>
    /// #125/#126 (critic C2): the type of the fund when the line was written — the actual of a debt repayment item is attributed by the
    /// type in effect at the time of the fact, so a later change of the type never rewrites closed months.
    /// </summary>
    public FundKind FundKind { get; private set; }

    private FundReserveEntry()
    {
        // EF Core only.
    }

    public static FundReserveEntry Create(
        FundId fundId, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal amount, DateOnly businessDate, string reason,
        Guid? operationId, DateTimeOffset recordedAt, FundKind fundKind = FundKind.Unclassified) => new()
    {
        Id = Guid.NewGuid(),
        FundKind = fundKind,
        FundId = fundId,
        WalletId = walletId,
        AccountId = accountId,
        CurrencyId = currencyId,
        Amount = amount,
        BusinessDate = businessDate,
        Reason = reason,
        OperationId = operationId,
        RecordedAt = recordedAt,
    };

    /// <summary>
    /// #126 (critic C1): the reasons that are a contribution (or the undo of an executed occurrence) — not a repayment, a closing, a
    /// restored release, and not a manual release: a withdrawal of the reserve is not «a contribution made», it only raises what is
    /// left to provide, so it never enlarges the budget of the month.
    /// </summary>
    public static readonly string[] ContributionReasons = ["Reserve:Manual", "Reserve:Contribution", "Release:ContributionUndone"];

    /// <summary>Whether <paramref name="reason"/> is one of <see cref="ContributionReasons"/>.</summary>
    public static bool IsContribution(string reason) => Array.IndexOf(ContributionReasons, reason) >= 0;
}

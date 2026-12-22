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

    /// <summary>A reserve by the user (#139: also the only way to set money aside since the contribution schedules were removed).</summary>
    public const string ManualReserve = "Reserve:Manual";

    /// <summary>A release by the user: a withdrawal of what was set aside (#139: lowers the contribution of its month, never below 0).</summary>
    public const string ManualRelease = "Release:Manual";

    /// <summary>Legacy (R3, removed by #139): a reserve by an executed contribution occurrence.</summary>
    public const string LegacyContributionReserve = "Reserve:Contribution";

    /// <summary>Legacy (R3, removed by #139): the release by an undone or decreased execution.</summary>
    public const string LegacyContributionUndo = "Release:ContributionUndone";

    /// <summary>
    /// #126, #139 (ADR-0027 §4): the reasons that move what was set aside — a reserve (by the user or a legacy execution), the undo of a
    /// legacy execution and a release by the user. A release by a spending or a loan payment (a repayment), the closing of the fund and
    /// a reserve given back by a deleted spending are not contributions.
    /// </summary>
    public static readonly string[] ContributionReasons = [ManualReserve, LegacyContributionReserve, LegacyContributionUndo, ManualRelease];

    /// <summary>#139: the legacy execution reasons — the journal part of a legacy execution record.</summary>
    public static readonly string[] LegacyExecutionReasons = [LegacyContributionReserve, LegacyContributionUndo];
}

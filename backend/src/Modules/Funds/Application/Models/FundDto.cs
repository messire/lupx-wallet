using LupexWallet.Funds.Domain;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Fund with reserve, spendings and coverage deficit (ADR-0010 §4, B13). All amounts of the fund itself are in the fund
/// currency; reserves and spendings in other currencies are converted at the current rate (spendings — at their manual
/// rate when given), amounts without a rate are left out and their currencies listed in MissingRateCurrencyIds
/// (ADR-0012 М3, М8; open questions 9, 11). RemainingAmount = max(target − spent, 0);
/// ToReserveAmount = max(remaining − reserved, 0); Progress = min(1, (spent + reserved) / target).
/// </summary>
public sealed record FundDto(
    Guid Id,
    string Name,
    Guid CurrencyId,
    decimal TargetAmount,
    decimal ReservedAmount,
    decimal SpentAmount,
    decimal Progress,
    decimal RemainingAmount,
    decimal ToReserveAmount,
    decimal DeficitAmount,
    bool IsReached,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId,
    FundStatus Status,
    bool HasAllocationHistory,
    bool HasSpendings,
    IReadOnlyList<FundAllocationDto> Allocations,
    IReadOnlyList<FundSpendingDto> Spendings,
    DateOnly? RatesAsOfDate,
    IReadOnlyList<Guid> MissingRateCurrencyIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt)
{
    // ---- R3 (ADR-0020 §4) ----

    /// <summary>Covered = min(target, spent + reserved), fund currency; spent and reserved stay separate amounts.</summary>
    public decimal CoveredAmount { get; init; }

    public DateOnly? TargetDate { get; init; }

    public int Priority { get; init; }

    public FundStrategy Strategy { get; init; }

    /// <summary>The automatic schedule; null for Manual.</summary>
    public FundContributionSettingsDto? Contribution { get; init; }

    /// <summary>The nearest open occurrence on or after today (its amount is what is needed, not what is coverable).</summary>
    public FundNextContributionDto? NextContribution { get; init; }

    /// <summary>Deadline: what no contribution date before the deadline can take, in the strategy's account currency.</summary>
    public decimal? ScheduleDeficit { get; init; }

    // ---- #125 ----

    /// <summary>Goal, Debt or Unclassified (a legacy fund outside the debt queue until its type is chosen).</summary>
    public FundKind Kind { get; init; }

    /// <summary>A debt whose return date (TargetDate) is before today and that is not fully returned (remaining &gt; 0).</summary>
    public bool IsOverdue { get; init; }

    /// <summary>The fund takes part in the debt repayment queue of a financial plan (#126): an active Debt without a loan link.</summary>
    public bool InDebtQueue { get; init; }
}

/// <summary>Automatic schedule of a fund (R3): wallet + currency of the account, day, Fixed amount, start, revision.</summary>
public sealed record FundContributionSettingsDto(
    Guid WalletId,
    Guid CurrencyId,
    Guid? AccountId,
    int Day,
    decimal? Amount,
    DateOnly? StartDate,
    int Revision,
    DateOnly EffectiveFrom);

/// <summary>The nearest open occurrence: key, date, amount in the account currency (null — Surplus or no rate), status.</summary>
public sealed record FundNextContributionDto(
    Guid ScheduleId,
    FundContributionScheduleKind ScheduleKind,
    int Revision,
    DateOnly OriginalDate,
    DateOnly Date,
    Guid CurrencyId,
    decimal? Amount,
    FundContributionStatus Status);

/// <summary>
/// Non-zero allocation of a fund on one account. Amount and DeficitAmount are in the account currency (CurrencyId);
/// ConvertedAmount — in the fund currency at the current rate, null without a rate.
/// </summary>
public sealed record FundAllocationDto(
    Guid WalletId, Guid AccountId, Guid CurrencyId, decimal Amount, decimal? ConvertedAmount, decimal DeficitAmount);

/// <summary>
/// A spending towards the target. Wallet, account (account C), amount, currency and date are taken from the transaction
/// as it is now (it may have been edited; issue #46, Р5 — the link stores no copies). CurrencyId — the operation's
/// currency. ConvertedAmount — in the fund currency by ManualRate (while the operation stays in the currency it was
/// recorded in), otherwise at the current rate; null without a rate. IsCounted — the operation is not deleted and is
/// still an expense (ADR-0012 М8: its currency may differ from the fund currency).
/// </summary>
public sealed record FundSpendingDto(
    Guid OperationId,
    Guid WalletId,
    Guid AccountId,
    decimal Amount,
    Guid CurrencyId,
    decimal? ManualRate,
    decimal? ConvertedAmount,
    DateOnly SpendingDate,
    bool IsCounted);

public sealed record FundPageDto(IReadOnlyList<FundDto> Data, string? NextCursor, bool HasMore);

/// <summary>
/// Per-wallet reservation summary (ADR-0010 §4, §7; ADR-0012 §4): the wallet amounts are in its display currency
/// (CurrencyId) at the current rates — accounts without a rate are left out and listed in ExcludedAccountIds; the
/// per-account amounts are in the account currency.
/// </summary>
public sealed record WalletReservationDto(
    Guid WalletId,
    Guid CurrencyId,
    decimal BalanceAmount,
    decimal ReservedAmount,
    decimal FreeAmount,
    decimal DeficitAmount,
    IReadOnlyList<AccountReservationDto> Accounts,
    DateOnly? RatesAsOfDate,
    IReadOnlyList<Guid> ExcludedAccountIds);

/// <summary>Reservation summary of one account, in the account currency (balance, reserved, free = balance − reserved, deficit).</summary>
public sealed record AccountReservationDto(
    Guid AccountId,
    Guid CurrencyId,
    bool IsArchived,
    decimal BalanceAmount,
    decimal ReservedAmount,
    decimal FreeAmount,
    decimal DeficitAmount);

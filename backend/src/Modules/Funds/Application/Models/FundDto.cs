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

    // ---- #125 ----

    /// <summary>Goal, Debt or Unclassified (a legacy fund outside the debt queue until its type is chosen).</summary>
    public FundKind Kind { get; init; }

    /// <summary>A debt whose return date (TargetDate) is before today and that is not fully returned (remaining &gt; 0).</summary>
    public bool IsOverdue { get; init; }

    /// <summary>The fund takes part in the debt repayment queue of a financial plan (#126): an active Debt without a loan link.</summary>
    public bool InDebtQueue { get; init; }
}

/// <summary>
/// Non-zero reserve position of a fund (ADR-0032 §2; #157): its stable Id, the wallet, the account (null — the whole wallet)
/// and the nominal Amount in the position currency (CurrencyId). DeficitAmount is in the same currency; ConvertedAmount — in
/// the fund currency at the current rate, null without a rate.
/// </summary>
public sealed record FundAllocationDto(
    Guid Id, Guid WalletId, Guid? AccountId, Guid CurrencyId, decimal Amount, decimal? ConvertedAmount, decimal DeficitAmount)
{
    /// <summary>The parts of the current coverage (ADR-0032 §3, #158): per account, in its currency and in the position currency.</summary>
    public IReadOnlyList<FundAllocationCoverageDto> Coverage { get; init; } = [];

    /// <summary>Pairs without a rate that block the coverage of this position, with the affected amount (in FromCurrencyId).</summary>
    public IReadOnlyList<MissingRateDto> MissingRates { get; init; } = [];
}

/// <summary>A covered part of a position: Amount in the account currency (CurrencyId), PositionAmount in the position currency.</summary>
public sealed record FundAllocationCoverageDto(Guid AccountId, Guid CurrencyId, decimal Amount, decimal PositionAmount);

/// <summary>A currency pair without a current rate and the amount (in FromCurrencyId) it leaves unvalued (ADR-0032 §3).</summary>
public sealed record MissingRateDto(Guid FromCurrencyId, Guid ToCurrencyId, decimal Amount);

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
    IReadOnlyList<Guid> ExcludedAccountIds)
{
    /// <summary>
    /// Uncovered rest of the general (whole-wallet) positions, in the wallet currency (ADR-0032 §3, #158); already included in
    /// ReservedAmount and DeficitAmount through the primary account.
    /// </summary>
    public decimal GeneralDeficitAmount { get; init; }

    /// <summary>Pairs without a rate that block the coverage in this wallet, with the affected amount (in FromCurrencyId).</summary>
    public IReadOnlyList<MissingRateDto> MissingRates { get; init; } = [];
}

/// <summary>Reservation summary of one account, in the account currency (balance, reserved, free = balance − reserved, deficit).</summary>
public sealed record AccountReservationDto(
    Guid AccountId,
    Guid CurrencyId,
    bool IsArchived,
    decimal BalanceAmount,
    decimal ReservedAmount,
    decimal FreeAmount,
    decimal DeficitAmount);

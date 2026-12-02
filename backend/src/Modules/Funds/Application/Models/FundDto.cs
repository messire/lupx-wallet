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
    DateTimeOffset? ClosedAt);

/// <summary>
/// Non-zero allocation of a fund on one account. Amount and DeficitAmount are in the account currency (CurrencyId);
/// ConvertedAmount — in the fund currency at the current rate, null without a rate.
/// </summary>
public sealed record FundAllocationDto(
    Guid WalletId, Guid AccountId, Guid CurrencyId, decimal Amount, decimal? ConvertedAmount, decimal DeficitAmount);

/// <summary>
/// A spending towards the target. Wallet, account, amount and date are taken from the operation as it is now (it may
/// have been edited); the values recorded at linking are used only if the operation is gone. CurrencyId — the operation's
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

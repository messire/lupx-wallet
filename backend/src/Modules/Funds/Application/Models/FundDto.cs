using LupexWallet.Funds.Domain;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Fund with reserve, spendings and coverage deficit (ADR-0010 §4, B13). RemainingAmount = max(target − spent, 0);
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
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt);

/// <summary>Non-zero allocation of a fund on one wallet.</summary>
public sealed record FundAllocationDto(Guid WalletId, decimal Amount, decimal DeficitAmount);

/// <summary>
/// A spending towards the target. Wallet, amount and date are taken from the operation as it is now (it may have
/// been edited); the values recorded at linking are used only if the operation is gone. CurrencyId — the operation's
/// currency (the fund currency if the operation is gone). IsCounted — the operation is not deleted, is still an
/// expense and is in the fund currency.
/// </summary>
public sealed record FundSpendingDto(Guid OperationId, Guid WalletId, decimal Amount, Guid CurrencyId, DateOnly SpendingDate, bool IsCounted);

public sealed record FundPageDto(IReadOnlyList<FundDto> Data, string? NextCursor, bool HasMore);

/// <summary>Per-wallet reservation summary (ADR-0010 §4, §7): balance, reserved, free, deficit.</summary>
public sealed record WalletReservationDto(
    Guid WalletId,
    Guid CurrencyId,
    decimal BalanceAmount,
    decimal ReservedAmount,
    decimal FreeAmount,
    decimal DeficitAmount);

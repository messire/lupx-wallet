using LupexWallet.Operations.Domain;

namespace LupexWallet.Operations.Application;

/// <param name="AccountId">Account C of the operation (ADR-0012 §2).</param>
/// <param name="AppliedDelta">Signed effect on account C, in the operation currency.</param>
/// <param name="SpillParts">Parts taken from other accounts, in spilling order; empty when there are none.</param>
public sealed record OperationDto(
    Guid Id,
    Guid WalletId,
    Guid? OperationTypeId,
    decimal Amount,
    Guid CurrencyId,
    DateOnly OperationDate,
    string? AdjustmentMode,
    Guid? TransferId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    bool IsCorrection,
    decimal? StatedBalanceAmount,
    Guid AccountId,
    decimal AppliedDelta,
    IReadOnlyList<OperationSpillPartDto> SpillParts)
{
    public static OperationDto FromDomain(Operation operation) => new(
        operation.Id.Value,
        operation.WalletId.Value,
        operation.OperationTypeId?.Value,
        operation.Amount.Amount,
        operation.CurrencyId.Value,
        operation.OperationDate,
        operation.AdjustmentMode?.ToString(),
        operation.TransferId?.Value,
        operation.CreatedAt,
        operation.UpdatedAt,
        operation.IsDeleted,
        operation.DeletedAt,
        operation.IsCorrection,
        operation.StatedBalance?.Amount,
        operation.AccountId.Value,
        operation.AppliedDelta.Amount,
        operation.SpillParts.Select(OperationSpillPartDto.FromDomain).ToList());
}

/// <param name="Amount">Signed, in the account currency (negative for an expense).</param>
/// <param name="CoveredAmount">Unsigned, in the operation currency.</param>
public sealed record OperationSpillPartDto(
    Guid AccountId, Guid CurrencyId, decimal Amount, decimal CoveredAmount, decimal Rate, bool IsManualRate)
{
    public static OperationSpillPartDto FromDomain(OperationSpillPart part) => new(
        part.AccountId.Value, part.CurrencyId.Value, part.Amount, part.CoveredAmount, part.Rate, part.IsManualRate);
}

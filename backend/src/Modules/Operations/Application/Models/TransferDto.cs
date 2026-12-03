using LupexWallet.Operations.Domain;

namespace LupexWallet.Operations.Application;

/// <param name="Amount">Debited from the source account, in <paramref name="CurrencyId"/>.</param>
/// <param name="TargetAmount">Credited to the target account, in <paramref name="TargetCurrencyId"/> (ADR-0012 §3).</param>
public sealed record TransferDto(
    Guid Id,
    Guid SourceWalletId,
    Guid TargetWalletId,
    Guid SourceOperationId,
    Guid TargetOperationId,
    decimal Amount,
    Guid CurrencyId,
    DateOnly TransferDate,
    DateTimeOffset CreatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    Guid SourceAccountId,
    Guid TargetAccountId,
    decimal TargetAmount,
    Guid TargetCurrencyId,
    decimal Rate)
{
    public static TransferDto FromDomain(Transfer transfer) => new(
        transfer.Id.Value,
        transfer.SourceWalletId.Value,
        transfer.TargetWalletId.Value,
        transfer.SourceOperationId.Value,
        transfer.TargetOperationId.Value,
        transfer.Amount.Amount,
        transfer.CurrencyId.Value,
        transfer.TransferDate,
        transfer.CreatedAt,
        transfer.IsDeleted,
        transfer.DeletedAt,
        transfer.SourceAccountId.Value,
        transfer.TargetAccountId.Value,
        transfer.TargetAmount.Amount,
        transfer.TargetCurrencyId.Value,
        transfer.Rate);
}

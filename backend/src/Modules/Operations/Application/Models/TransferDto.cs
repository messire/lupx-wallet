using LupexWallet.Operations.Domain;

namespace LupexWallet.Operations.Application;

/// <summary>A transaction of kind Transfer in the shape of the «Переводы» screen (ADR-0014 §3); the id is the transaction id.</summary>
/// <param name="Amount">Debited from the source account, in <paramref name="CurrencyId"/>.</param>
/// <param name="TargetAmount">Credited to the target account, in <paramref name="TargetCurrencyId"/> (ADR-0012 §3).</param>
public sealed record TransferDto(
    Guid Id,
    Guid SourceWalletId,
    Guid TargetWalletId,
    Guid SourceAccountId,
    Guid TargetAccountId,
    decimal Amount,
    Guid CurrencyId,
    decimal TargetAmount,
    Guid TargetCurrencyId,
    decimal Rate,
    bool IsManualRate,
    DateOnly TransferDate,
    DateTimeOffset CreatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt)
{
    public static TransferDto FromDomain(Operation transfer)
    {
        if (!transfer.IsTransfer)
        {
            throw new InvalidOperationException("The transaction is not a transfer.");
        }

        var source = transfer.PrimaryPosting;
        var target = transfer.TransferTarget!;
        return new TransferDto(
            transfer.Id.Value,
            source.WalletId.Value,
            target.WalletId.Value,
            source.AccountId.Value,
            target.AccountId.Value,
            transfer.Amount.Amount,
            transfer.CurrencyId.Value,
            target.Amount,
            target.CurrencyId.Value,
            target.Rate ?? target.Amount / transfer.Amount.Amount,
            target.IsManualRate,
            transfer.OperationDate,
            transfer.CreatedAt,
            transfer.IsDeleted,
            transfer.DeletedAt);
    }
}

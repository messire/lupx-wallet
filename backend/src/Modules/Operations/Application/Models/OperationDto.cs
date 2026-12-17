using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>A financial transaction of any kind (ADR-0014 §1).</summary>
/// <param name="WalletId">Wallet of the primary posting (Main / TransferSource).</param>
/// <param name="AccountId">Account of the primary posting: account C, or the source account of a transfer.</param>
/// <param name="Amount">The amount of the user action, in <paramref name="CurrencyId"/> (see <see cref="Operation.Amount"/>).</param>
/// <param name="Postings">All postings in their order, the primary one first.</param>
/// <param name="Description">Issue #130: the description of an income or an expense; null otherwise.</param>
/// <param name="FeeMode">Transfer fee (issue #120): mode, entered value and F in <paramref name="CurrencyId"/>; null otherwise.</param>
public sealed record OperationDto(
    Guid Id,
    OperationKind Kind,
    Guid WalletId,
    Guid AccountId,
    Guid? OperationTypeId,
    decimal Amount,
    Guid CurrencyId,
    DateOnly OperationDate,
    string? AdjustmentMode,
    decimal? StatedBalanceAmount,
    IReadOnlyList<PostingDto> Postings,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    TransferFeeMode? FeeMode,
    decimal? FeeValue,
    decimal? FeeAmount,
    string? Description = null)
{
    public bool IsCorrection => Kind == OperationKind.StatedBalanceCorrection;

    /// <summary>The credit of a transfer; null for any other kind.</summary>
    public PostingDto? TransferTarget => Postings.FirstOrDefault(p => p.Role == PostingRole.TransferTarget);

    /// <summary>
    /// N = Amount − fee: the transfer amount (issue #120; Amount is the debit G = N + F); Amount for a transfer without a
    /// fee and for any other kind.
    /// </summary>
    public decimal TransferAmount => TransferFee.TransferAmountOf(Amount, FeeAmount);

    public static OperationDto FromDomain(Operation operation) => new(
        operation.Id.Value,
        operation.Kind,
        operation.WalletId.Value,
        operation.AccountId.Value,
        operation.OperationTypeId?.Value,
        operation.Amount.Amount,
        operation.CurrencyId.Value,
        operation.OperationDate,
        operation.AdjustmentMode?.ToString(),
        operation.StatedBalance?.Amount,
        operation.Postings.Select(PostingDto.FromDomain).ToList(),
        operation.CreatedAt,
        operation.UpdatedAt,
        operation.IsDeleted,
        operation.DeletedAt,
        operation.FeeMode,
        operation.FeeValue,
        operation.FeeAmount,
        operation.Description);
}

/// <param name="Amount">Signed, in the account currency <paramref name="CurrencyId"/>.</param>
/// <param name="CoveredAmount">Spill only: unsigned, in the transaction currency.</param>
/// <param name="Rate">Spill and TransferTarget only.</param>
public sealed record PostingDto(
    Guid Id,
    PostingRole Role,
    Guid WalletId,
    Guid AccountId,
    Guid CurrencyId,
    decimal Amount,
    decimal? CoveredAmount,
    decimal? Rate,
    bool IsManualRate)
{
    public static PostingDto FromDomain(Posting posting) => new(
        posting.Id,
        posting.Role,
        posting.WalletId.Value,
        posting.AccountId.Value,
        posting.CurrencyId.Value,
        posting.Amount,
        posting.CoveredAmount,
        posting.Rate,
        posting.IsManualRate);

    public PostingFact ToFact() => new(
        new AccountId(AccountId), new WalletId(WalletId), new CurrencyId(CurrencyId), Amount, Role, CoveredAmount, Rate, IsManualRate);
}

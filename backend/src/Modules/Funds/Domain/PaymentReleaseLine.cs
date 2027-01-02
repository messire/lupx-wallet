using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// One line of the release of a linked payment (ADR-0032 §4; contract #159): what the part of the payment on
/// <see cref="SourceAccountId"/> released from the position <see cref="AllocationId"/> of the fund.
/// <see cref="SourceAmount"/> — in the currency of the source account, <see cref="Amount"/> — in the currency of the position;
/// <see cref="Rate"/> — units of the position currency per one unit of the source currency (null for one currency),
/// <see cref="RateKind"/> and <see cref="RateDate"/> — where the rate comes from and its date (a historical rate only).
/// </summary>
public sealed record PaymentReleaseLine(
    Guid AllocationId,
    AccountId SourceAccountId,
    decimal SourceAmount,
    decimal Amount,
    decimal? Rate,
    ReleaseRateKind RateKind,
    DateOnly? RateDate);

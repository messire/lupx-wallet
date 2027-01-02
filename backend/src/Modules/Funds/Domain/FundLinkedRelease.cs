using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Reserve released from one position of a fund by one part of one spending of the fund or one linked loan payment (ADR-0010 §4,
/// B9; ADR-0013 §5; ADR-0032 §4). Child entity of <see cref="Fund"/>, identified by the fund, the operation, the position
/// (<see cref="AllocationId"/>) and the account of the paying part (<see cref="SourceAccountId"/>; issue #159 — before it, by the
/// position only, and before #157 by the account). <see cref="Amount"/> is what is released now, in the currency of the position;
/// the cancellation of the operation sets it to 0 (the row stays), a new release of the operation (restore, edit) sets it again.
/// <see cref="SourceAmount"/> — the part of the payment used, in the currency of the source account; <see cref="Rate"/>,
/// <see cref="RateKind"/>, <see cref="RateDate"/> — the rate used (ADR-0032 §4: «сохранять фактические суммы освобождения по
/// позициям в их валютах и использованные курсы»). <see cref="WalletId"/> and <see cref="AccountId"/> are those of the position
/// (denormalized; <see cref="AccountId"/> null for a general position).
/// </summary>
public sealed class FundLinkedRelease
{
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }
    public Guid AllocationId { get; private set; }
    public AccountId SourceAccountId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId? AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public decimal SourceAmount { get; private set; }
    public decimal? Rate { get; private set; }
    public ReleaseRateKind RateKind { get; private set; }
    public DateOnly? RateDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The line keeps a release now (not cancelled).</summary>
    public bool IsActive => Amount != 0m;

    private FundLinkedRelease()
    {
        // EF Core only.
    }

    internal static FundLinkedRelease Create(
        FundId fundId, OperationId operationId, FundAllocation position, AccountId sourceAccountId, DateTimeOffset now) => new()
    {
        FundId = fundId,
        OperationId = operationId,
        AllocationId = position.Id,
        SourceAccountId = sourceAccountId,
        WalletId = position.WalletId,
        AccountId = position.AccountId,
        Amount = 0m,
        SourceAmount = 0m,
        RateKind = ReleaseRateKind.Same,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>The line as a value (what the stored distribution of the operation is).</summary>
    public PaymentReleaseLine ToLine() => new(AllocationId, SourceAccountId, SourceAmount, Amount, Rate, RateKind, RateDate);

    internal void Apply(PaymentReleaseLine line, DateTimeOffset now)
    {
        Amount = line.Amount;
        SourceAmount = line.SourceAmount;
        Rate = line.Rate;
        RateKind = line.RateKind;
        RateDate = line.RateDate;
        UpdatedAt = now;
    }

    /// <summary>The operation is cancelled: nothing is released now; the amounts used and the rate stay as the history.</summary>
    internal void Cancel(DateTimeOffset now)
    {
        Amount = 0m;
        UpdatedAt = now;
    }
}

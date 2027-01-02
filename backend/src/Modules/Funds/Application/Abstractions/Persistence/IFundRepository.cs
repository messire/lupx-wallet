using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>Repository port of the Fund aggregate; loads funds with their allocations, linked releases, spendings and reserve plans.</summary>
public interface IFundRepository
{
    void Add(Fund fund);

    void Remove(Fund fund);

    Task<Fund?> GetByIdAsync(FundId id, CancellationToken cancellationToken);

    /// <summary>The fund itself (<paramref name="fundId"/>) or the funds linked to the loan, only active ones, oldest first.</summary>
    Task<IReadOnlyList<Fund>> GetActiveLinkedAsync(Guid? fundId, Guid? loanId, CancellationToken cancellationToken);

    /// <summary>The fund (active or closed) that has a spending of the operation, or null.</summary>
    Task<Fund?> GetBySpendingOperationAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>
    /// Active funds that keep a non-zero reserve released by the payment operation (B9; the lines with Amount &gt; 0 — what its
    /// cancellation restores, #159), oldest first.
    /// </summary>
    Task<IReadOnlyList<Fund>> GetActiveWithLinkedReleaseAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>The processed facts of the linked payment (#159), tracked, or null — never processed (or processed before #159).</summary>
    Task<PaymentReleaseFact?> FindPaymentReleaseFactAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>Adds the processed facts of a linked payment processed for the first time (saved by the unit of work).</summary>
    void AddPaymentReleaseFact(PaymentReleaseFact fact);

    /// <summary>All active funds with their children, oldest first, read-only (ADR-0017 §8, IFundReservesSource).</summary>
    Task<IReadOnlyList<Fund>> ListActiveAsync(CancellationToken cancellationToken);

    /// <summary>Page ordered by CreatedAt.</summary>
    Task<FundPageResult> ListAsync(bool includeClosed, FundCursor? afterCursor, int limit, CancellationToken cancellationToken, FundKind? kind = null);

    /// <summary>
    /// The non-zero positions of all active funds (ADR-0032 §2), of one wallet or of all wallets, read-only — the input of the
    /// coverage (ReserveCoverageReader, #158).
    /// </summary>
    Task<IReadOnlyList<ReservePosition>> ListActivePositionsAsync(WalletId? walletId, CancellationToken cancellationToken);
}

public sealed record FundPageResult(IReadOnlyList<Fund> Items, bool HasMore);

/// <summary>Opaque cursor on CreatedAt (immutable, monotonic), see WalletCursor for the same choice.</summary>
public sealed record FundCursor(DateTimeOffset CreatedAt)
{
    public string Encode() => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(CreatedAt.ToString("O")));

    public static FundCursor? TryDecode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            return new FundCursor(DateTimeOffset.Parse(raw, System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

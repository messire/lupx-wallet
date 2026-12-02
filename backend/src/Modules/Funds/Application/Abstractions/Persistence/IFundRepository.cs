using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>Repository port of the Fund aggregate; loads funds with their allocations, linked releases and spendings.</summary>
public interface IFundRepository
{
    void Add(Fund fund);

    void Remove(Fund fund);

    Task<Fund?> GetByIdAsync(FundId id, CancellationToken cancellationToken);

    /// <summary>The fund itself (<paramref name="fundId"/>) or the funds linked to the loan, only active ones, oldest first.</summary>
    Task<IReadOnlyList<Fund>> GetActiveLinkedAsync(Guid? fundId, Guid? loanId, CancellationToken cancellationToken);

    /// <summary>The fund (active or closed) that has a spending of the operation, or null.</summary>
    Task<Fund?> GetBySpendingOperationAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>Active funds that keep a non-zero reserve released by the payment operation (B9), oldest first.</summary>
    Task<IReadOnlyList<Fund>> GetActiveWithLinkedReleaseAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>Page ordered by CreatedAt.</summary>
    Task<FundPageResult> ListAsync(bool includeClosed, FundCursor? afterCursor, int limit, CancellationToken cancellationToken);

    /// <summary>Sum of the allocations of all active funds on the account, in the account currency, as stored.</summary>
    Task<decimal> GetReservedOnAccountAsync(AccountId accountId, CancellationToken cancellationToken);

    /// <summary>Sum of the allocations of all active funds per requested account; accounts without reserves are absent.</summary>
    Task<IReadOnlyDictionary<AccountId, decimal>> GetReservedOnAccountsAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken);

    /// <summary>Sum of the allocations of all active funds per account (account currency); accounts without reserves are absent.</summary>
    Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sum of the allocations of all active funds per wallet and allocation currency; wallets without reserves are
    /// absent. Kept for the pre-stage-2 port member (one account per migrated wallet — the same result as before).
    /// </summary>
    Task<IReadOnlyList<WalletReservation>> GetReservedByWalletAsync(CancellationToken cancellationToken);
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

using LupexWallet.BalanceHistory.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Repository port (interface declared in Application, implementation in Infrastructure).
/// BalanceSnapshot identity is the pair (AccountId, SnapshotDate), see BalanceSnapshot.
/// </summary>
public interface IBalanceSnapshotRepository
{
    void Add(BalanceSnapshot snapshot);

    Task<BalanceSnapshot?> GetAsync(AccountId accountId, DateOnly snapshotDate, CancellationToken cancellationToken);

    /// <summary>All existing account snapshots in the [from, to] range — one query instead of N (cascading recalculation, ADR-0003; the display-currency chart).</summary>
    Task<IReadOnlyList<BalanceSnapshot>> GetRangeAsync(AccountId accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// Read-only snapshots of the given accounts on exactly the given dates — one query for the batch closing balances
    /// (ADR-0017 §8, IAccountClosingBalancesLookup).
    /// </summary>
    Task<IReadOnlyList<BalanceSnapshot>> GetForAccountsOnDatesAsync(
        IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken);

    /// <summary>All snapshots of every account of the wallet — for removal on wallet deletion or currency change (ADR-0002, §2).</summary>
    Task<IReadOnlyList<BalanceSnapshot>> GetAllForWalletAsync(WalletId walletId, CancellationToken cancellationToken);

    /// <summary>All snapshots of the account — for removal together with the account (К8, ADR-0013 §9).</summary>
    Task<IReadOnlyList<BalanceSnapshot>> GetAllForAccountAsync(AccountId accountId, CancellationToken cancellationToken);

    void Remove(BalanceSnapshot snapshot);

    /// <summary>
    /// A page of snapshots for the period [from, to] ordered by (date, account id) (docs/api/openapi.yaml:
    /// GET /wallets/{id}/balance-history): of one account when <paramref name="accountId"/> is given,
    /// otherwise of every account of the wallet.
    /// </summary>
    Task<BalanceSnapshotPageResult> ListAsync(
        WalletId walletId,
        AccountId? accountId,
        DateOnly from,
        DateOnly to,
        BalanceSnapshotCursor? afterCursor,
        int limit,
        CancellationToken cancellationToken);
}

/// <summary>
/// A cursor over (SnapshotDate, AccountId) — the composite primary key of BalanceSnapshot, so it
/// orders pages monotonically without another tiebreaker. A cursor issued before stage 2 holds the
/// date only (<see cref="AccountId"/> = null) and means "after every snapshot of that date" — the
/// same position it had when snapshots were per wallet (one per date).
/// </summary>
public sealed record BalanceSnapshotCursor(DateOnly SnapshotDate, AccountId? AccountId)
{
    private const char Separator = '|';

    public string Encode() => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
        AccountId is { } accountId ? $"{SnapshotDate:O}{Separator}{accountId.Value:D}" : $"{SnapshotDate:O}"));

    public static BalanceSnapshotCursor? TryDecode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var parts = raw.Split(Separator);
            return parts.Length switch
            {
                1 => new BalanceSnapshotCursor(DateOnly.Parse(parts[0]), null),
                2 => new BalanceSnapshotCursor(DateOnly.Parse(parts[0]), new AccountId(Guid.Parse(parts[1]))),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }
}

public sealed record BalanceSnapshotPageResult(IReadOnlyList<BalanceSnapshot> Items, bool HasMore);

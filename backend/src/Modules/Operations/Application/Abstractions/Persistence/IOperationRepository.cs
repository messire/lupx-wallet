using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Cursor on (OperationDate, IsCorrection, CreatedAt) — same reason as WalletCursor/NameCursor:
/// EF Core cannot translate member access through a typed Id in LINQ. A cursor without the
/// IsCorrection part (issued before balance corrections existed, or by the former transfer list) decodes as a regular
/// transaction.
/// </summary>
public sealed record OperationCursor(DateOnly OperationDate, DateTimeOffset CreatedAt, bool IsCorrection = false)
{
    public string Encode() => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
        $"{OperationDate:O}|{CreatedAt:O}|{(IsCorrection ? 1 : 0)}"));

    public static OperationCursor? TryDecode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var parts = raw.Split('|');
            var isCorrection = parts.Length > 2 && parts[2] == "1";
            return new OperationCursor(DateOnly.Parse(parts[0]), DateTimeOffset.Parse(parts[1]), isCorrection);
        }
        catch
        {
            return null;
        }
    }

    public static OperationCursor Of(Operation operation) => new(operation.OperationDate, operation.CreatedAt, operation.IsCorrection);
}

/// <param name="WalletId">Transactions with a posting on any account of the wallet (a transfer is in both wallets).</param>
/// <param name="AccountId">Transactions with a posting on the account (Main, Spill, TransferSource or TransferTarget).</param>
/// <param name="Kind">Only transactions of this kind.</param>
/// <param name="OperationTypeIds">ADR-0018: when set, transactions of any of these types (a whole branch); overrides
/// <paramref name="OperationTypeId"/>.</param>
/// <param name="Search">Issue #130: a case-insensitive substring of the description (trimmed, non-empty), applied in the
/// database together with the other filters, before the page is cut.</param>
public sealed record OperationListFilter(
    WalletId? WalletId,
    OperationTypeId? OperationTypeId,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    AccountId? AccountId = null,
    OperationKind? Kind = null,
    IReadOnlyList<OperationTypeId>? OperationTypeIds = null,
    string? Search = null);

public sealed record OperationPageResult(IReadOnlyList<Operation> Items, bool HasMore);

/// <summary>A posting of a non-deleted, non-correction transaction on an account: its date and signed amount.</summary>
public sealed record WalletLedgerEntry(DateOnly OperationDate, decimal Amount);

/// <summary>
/// The only repository of the Operations module (ADR-0014 §1): transactions of every kind with their postings.
/// Soft-deleted rows are never removed (ADR-0002, §3); GetByIdAsync/ListAsync return them too. The only physical removal
/// is <see cref="RemoveCorrection"/>, together with the account or the wallet (ADR-0002, §2; ADR-0013 §9).
/// </summary>
public interface IOperationRepository
{
    void Add(Operation operation);

    /// <summary>
    /// Issue #130: distinct descriptions of non-deleted transactions of the operation type that contain
    /// <paramref name="query"/> (case-insensitive; null or empty — any), one spelling per case-insensitive value (the
    /// most recently used one); those starting with the query first, then the most recently used; at most
    /// <paramref name="limit"/>.
    /// </summary>
    Task<IReadOnlyList<string>> GetDescriptionSuggestionsAsync(
        OperationTypeId operationTypeId, string? query, int limit, CancellationToken cancellationToken);
    Task<Operation?> GetByIdAsync(OperationId id, CancellationToken cancellationToken);

    /// <summary>
    /// The transaction one of whose transfer postings has <paramref name="postingId"/> — the id of a former transfer leg
    /// (ADR-0014 §5), for links made before issue #46; null when there is none.
    /// </summary>
    Task<Operation?> FindByTransferPostingIdAsync(Guid postingId, CancellationToken cancellationToken);

    /// <summary>
    /// Distinct wallets of all postings of the transaction without tracking, or null if it does not exist (used to take the
    /// wallet locks before loading the aggregate).
    /// </summary>
    Task<IReadOnlyList<WalletId>?> FindWalletIdsAsync(OperationId id, CancellationToken cancellationToken);

    /// <summary>
    /// Page ordered newest first: (OperationDate, IsCorrection, CreatedAt) descending, so a correction
    /// (the end-of-day balance) precedes the other transactions of its day (ADR-0003, §6, п.9). Zero corrections are not listed.
    /// </summary>
    Task<OperationPageResult> ListAsync(OperationListFilter filter, OperationCursor? afterCursor, int limit, CancellationToken cancellationToken);

    /// <summary>Tracked corrections of the wallet (all its accounts), ordered by date ascending.</summary>
    Task<IReadOnlyList<Operation>> GetCorrectionsAsync(WalletId walletId, CancellationToken cancellationToken);

    /// <summary>Tracked corrections of the account, ordered by date ascending.</summary>
    Task<IReadOnlyList<Operation>> GetCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken);

    /// <summary>Tracked correction of the account for the date, or null.</summary>
    Task<Operation?> GetCorrectionAsync(AccountId accountId, DateOnly operationDate, CancellationToken cancellationToken);

    /// <summary>
    /// The journal of the account as read-only projections from the database: the postings on the account of the
    /// non-deleted transactions other than corrections (every kind: Main, Spill, both transfer sides), skipping
    /// <paramref name="excludingIds"/> (transactions changed by the current command, which the caller supplies from memory).
    /// When <paramref name="throughDate"/> is set, postings dated after it are not read.
    /// </summary>
    Task<IReadOnlyList<WalletLedgerEntry>> GetAccountLedgerAsync(
        AccountId accountId, IReadOnlyCollection<OperationId> excludingIds, DateOnly? throughDate, CancellationToken cancellationToken);

    Task<bool> AnyCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<WalletId>> GetWalletIdsWithCorrectionsAsync(CancellationToken cancellationToken);

    /// <summary>Accounts of the wallet that have balance corrections.</summary>
    Task<IReadOnlyList<AccountId>> GetAccountIdsWithCorrectionsAsync(WalletId walletId, CancellationToken cancellationToken);

    /// <summary>Physically removes a correction (it is not soft-deletable); throws for any other kind.</summary>
    void RemoveCorrection(Operation correction);
}

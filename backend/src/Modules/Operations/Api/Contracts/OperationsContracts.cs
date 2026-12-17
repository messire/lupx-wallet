using System.Text.Json;

namespace LupexWallet.Operations.Api;

// DTO по контракту docs/api/openapi.yaml (схемы Operation, Posting, OperationTransferInfo, Transfer, Money,
// ExpenseSplit*, *CreateRequest/*Page; ADR-0014). Суммы в запросах — decimal: веб-настройки System.Text.Json принимают и
// строку ("150.00"), как в контракте.

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

/// <param name="WalletId">Wallet of the primary posting (Main; TransferSource for a transfer).</param>
/// <param name="AccountId">Account of the primary posting.</param>
/// <param name="Postings">All postings, the primary one first.</param>
/// <param name="Transfer">The target side of a transfer; null for any other kind.</param>
/// <param name="Description">Issue #130: the description of an income or an expense; null when none and for any other kind.</param>
public sealed record OperationResponse(
    Guid Id,
    string Kind,
    Guid WalletId,
    Guid AccountId,
    Guid? OperationTypeId,
    MoneyResponse Amount,
    IReadOnlyList<PostingResponse> Postings,
    DateOnly OperationDate,
    string? AdjustmentMode,
    MoneyResponse? StatedBalance,
    OperationTransferInfoResponse? Transfer,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    string? Description);

public sealed record PostingResponse(
    string Role, Guid WalletId, Guid AccountId, MoneyResponse Amount, MoneyResponse? CoveredAmount, string? Rate, bool IsManualRate);

/// <param name="Rate">T / amount of the operation (G, the debit, the fee included) — the effective rate.</param>
/// <param name="Fee">Transfer fee (issue #120), charged on top of the transfer amount; null without one.</param>
/// <param name="TransferAmount">N = G − F: the amount entered as the transfer amount — converted or credited.</param>
/// <param name="ConversionRate">T / transferAmount, from the stored amounts.</param>
public sealed record OperationTransferInfoResponse(
    Guid TargetWalletId, Guid TargetAccountId, MoneyResponse TargetAmount, string Rate, bool IsManualRate,
    TransferFeeResponse? Fee, MoneyResponse TransferAmount, string ConversionRate);

/// <param name="Mode">Fixed or Percent.</param>
/// <param name="Value">The value as entered: an amount in the source currency, or a percent of the transfer amount.</param>
/// <param name="Amount">The fee F in the source currency, exact (never rounded to the currency digits).</param>
public sealed record TransferFeeResponse(string Mode, string Value, MoneyResponse Amount);

/// <summary>
/// The optional fee of a new transfer (issue #120). Both fields or neither; <c>Value</c> is a decimal string (a JSON
/// number is accepted too) and is parsed from its raw text, never through double. A zero value — no fee.
/// </summary>
public sealed record TransferFeeRequest(string? Mode, JsonElement? Value);

public sealed record OperationPartRequest(Guid AccountId, decimal Amount, decimal CoveredAmount);

/// <param name="CurrencyId">Required (ADR-0014 §7); nullable only so that a missing value is answered with 400 currency-required.</param>
/// <param name="Description">Issue #130: optional; absent, null or blank — none. A JsonElement so that a non-string is a 400.</param>
public sealed record OperationCreateRequest(
    Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly OperationDate, string? AdjustmentMode,
    Guid? CurrencyId = null, IReadOnlyList<OperationPartRequest>? Parts = null, JsonElement Description = default);

/// <param name="Description">
/// Issue #130, PATCH semantics: a JsonElement so that an absent field (ValueKind Undefined — unchanged) differs from an
/// explicit null (cleared); "" or blank text clears it too.
/// </param>
public sealed record OperationUpdateRequest(
    Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly OperationDate, string? AdjustmentMode,
    Guid? CurrencyId = null, IReadOnlyList<OperationPartRequest>? Parts = null, JsonElement Description = default);

/// <summary>Issue #130: GET /operations/description-suggestions.</summary>
public sealed record DescriptionSuggestionsResponse(IReadOnlyList<string> Data);

/// <summary>
/// Nullable on purpose: "amount" is required by the contract, and a missing field must be answered with 400 instead of
/// silently stating a zero balance (the default of a non-nullable decimal).
/// </summary>
public sealed record StatedBalanceRequest(decimal? Amount);

public sealed record OperationPageResponse(IReadOnlyList<OperationResponse> Data, CursorPageMeta Pagination);

/// <param name="OperationDate">Optional date of the expense (review W3 N4): accounts whose accounting starts after it are not proposed.</param>
public sealed record ExpenseSplitRequest(
    Guid WalletId, Guid CurrencyId, decimal Amount, Guid? OperationId = null, DateOnly? OperationDate = null);

public sealed record ExpenseSplitProposalPartResponse(
    Guid? AccountId, Guid CurrencyId, MoneyResponse Amount, MoneyResponse CoveredAmount, string Rate, MoneyResponse Free);

public sealed record ExpenseSplitProposalResponse(
    Guid WalletId,
    MoneyResponse Amount,
    IReadOnlyList<ExpenseSplitProposalPartResponse> Parts,
    MoneyResponse UncoveredAmount,
    IReadOnlyList<Guid> AccountsWithoutRate,
    DateOnly? RatesAsOfDate);

public sealed record TransferResponse(
    Guid Id,
    Guid SourceWalletId,
    Guid TargetWalletId,
    Guid SourceAccountId,
    Guid TargetAccountId,
    MoneyResponse Amount,
    MoneyResponse TargetAmount,
    string Rate,
    bool IsManualRate,
    DateOnly TransferDate,
    DateTimeOffset CreatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    TransferFeeResponse? Fee,
    MoneyResponse TransferAmount,
    string ConversionRate);

/// <summary>
/// Source: sourceAccountId (required; nullable only so that a missing value is answered with 400 account-required);
/// target: targetAccountId, or targetWalletId + targetCurrencyId?. <c>Amount</c> and <c>TargetAmount</c> are a decimal
/// string or a JSON number, parsed exactly from their raw text like the fee value (review #120 R2): a value
/// <see cref="decimal"/> cannot hold without rounding is answered with 400, never stored rounded. <c>Description</c> is
/// not part of a transfer (issue #130): a non-blank one is answered with 400 operation-description-invalid; absent, null
/// or blank — accepted and ignored.
/// </summary>
public sealed record TransferCreateRequest(
    Guid? SourceAccountId,
    JsonElement Amount,
    DateOnly TransferDate,
    Guid? TargetAccountId = null,
    Guid? TargetWalletId = null,
    Guid? TargetCurrencyId = null,
    JsonElement? TargetAmount = null,
    TransferFeeRequest? Fee = null,
    JsonElement Description = default);

public sealed record TransferPageResponse(IReadOnlyList<TransferResponse> Data, CursorPageMeta Pagination);

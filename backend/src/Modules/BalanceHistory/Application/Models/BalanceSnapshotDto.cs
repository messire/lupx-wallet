using LupexWallet.BalanceHistory.Domain;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// A balance on a date (docs/api/openapi.yaml: BalanceSnapshot). An account balance (AccountId set, in the
/// account currency) or — AccountId null — the wallet balance in its display currency (ADR-0012 М13, К5),
/// which also carries <see cref="RatesAsOfDate"/> and <see cref="ExcludedAccountIds"/>.
/// </summary>
public sealed record BalanceSnapshotDto(
    Guid WalletId,
    Guid? AccountId,
    DateOnly Date,
    decimal BalanceAmount,
    Guid CurrencyId,
    DateOnly? RatesAsOfDate = null,
    IReadOnlyList<Guid>? ExcludedAccountIds = null)
{
    public bool IsWalletBalance => AccountId is null;

    public static BalanceSnapshotDto FromDomain(BalanceSnapshot snapshot) =>
        new(snapshot.WalletId.Value, snapshot.AccountId.Value, snapshot.SnapshotDate, snapshot.Balance.Amount, snapshot.CurrencyId.Value);
}

public sealed record BalanceSnapshotPageDto(IReadOnlyList<BalanceSnapshotDto> Data, string? NextCursor, bool HasMore);

/// <summary>One point of the wallet chart in the display currency (docs/api/openapi.yaml: WalletDisplayBalancePoint).</summary>
public sealed record WalletDisplayBalancePointDto(
    DateOnly Date, decimal BalanceAmount, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds);

public sealed record WalletDisplayBalancePointPageDto(
    Guid WalletId, Guid DisplayCurrencyId, IReadOnlyList<WalletDisplayBalancePointDto> Data, string? NextCursor, bool HasMore);

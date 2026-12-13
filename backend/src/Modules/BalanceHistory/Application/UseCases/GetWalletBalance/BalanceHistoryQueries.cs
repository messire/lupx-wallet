using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// UC-18/UC-20 (docs/api/openapi.yaml: GET /wallets/{walletId}/balance). With <see cref="AccountId"/> — the
/// account balance in its currency; without it — the wallet balance in the display currency (ADR-0012 М13, К5):
/// on a date at that date's historical rates, without a date at the latest rates (= Wallet.currentBalance).
/// Null → wallet not found, or the account is not one of the wallet's (404).
/// </summary>
public sealed record GetWalletBalanceQuery(Guid WalletId, DateOnly? Date, Guid? AccountId = null)
    : IRequest<BalanceSnapshotDto?>, IQuery<BalanceSnapshotDto?>;

public sealed class GetWalletBalanceQueryHandler(
    IWalletBalanceGateway walletGateway,
    IWalletTotalsSource walletTotals,
    AccountBalanceOnDateCalculator balanceCalculator,
    WalletDisplayBalanceCalculator displayCalculator,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetWalletBalanceQuery, BalanceSnapshotDto?>
{
    public async Task<BalanceSnapshotDto?> Handle(GetWalletBalanceQuery request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;

        if (request.AccountId is { } rawAccountId)
        {
            var account = await walletGateway.GetAccountAsync(new AccountId(rawAccountId), cancellationToken);
            if (account is null || account.WalletId != walletId)
            {
                return null;
            }

            // Без date — текущий баланс счёта, поддерживается синхронно на каждой операции
            // (IWalletBalanceGateway), поэтому всегда актуален без обращения к слепкам.
            var amount = request.Date is { } date
                ? await balanceCalculator.GetAsync(account, date, cancellationToken)
                : account.CurrentBalance.Amount;

            return new BalanceSnapshotDto(
                walletId.Value, account.Id.Value, request.Date ?? today, amount, account.CurrencyId.Value);
        }

        var wallet = await WalletDisplay.FindAsync(walletTotals, walletId, cancellationToken);
        if (wallet is null)
        {
            return null;
        }

        WalletDisplayBalancePointDto point;
        if (request.Date is not { } onDate)
        {
            // По последним курсам — тот же расчёт, что Wallet.currentBalance (ADR-0013 §4).
            point = await displayCalculator.ConvertLatestAsync(
                wallet.Accounts.Select(a => new AccountAmount(a.AccountId, a.CurrencyId, a.CurrentBalance)).ToList(),
                wallet.DisplayCurrencyId,
                today,
                cancellationToken);
        }
        else
        {
            var accounts = await walletGateway.GetAccountsAsync(walletId, cancellationToken);
            point = (await displayCalculator.CalculateAsync(accounts, wallet.DisplayCurrencyId, onDate, onDate, cancellationToken))[0];
        }

        return new BalanceSnapshotDto(
            walletId.Value, null, point.Date, point.BalanceAmount, wallet.DisplayCurrencyId.Value, point.RatesAsOfDate, point.ExcludedAccountIds);
    }
}

/// <summary>
/// Account snapshot history for a period (docs/api/openapi.yaml: GET /wallets/{walletId}/balance-history): one
/// account with <see cref="AccountId"/>, otherwise every account of the wallet, ordered by (date, account id).
/// Null → wallet not found, or the account is not one of the wallet's (404).
/// </summary>
public sealed record ListWalletBalanceHistoryQuery(
    Guid WalletId, DateOnly From, DateOnly To, string? Cursor, int Limit, Guid? AccountId = null)
    : IRequest<BalanceSnapshotPageDto?>, IQuery<BalanceSnapshotPageDto?>;

public sealed class ListWalletBalanceHistoryQueryHandler(
    IBalanceSnapshotRepository repository,
    IWalletBalanceGateway walletGateway) : IRequestHandler<ListWalletBalanceHistoryQuery, BalanceSnapshotPageDto?>
{
    public async Task<BalanceSnapshotPageDto?> Handle(ListWalletBalanceHistoryQuery request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        AccountId? accountId = null;

        if (request.AccountId is { } rawAccountId)
        {
            var account = await walletGateway.GetAccountAsync(new AccountId(rawAccountId), cancellationToken);
            if (account is null || account.WalletId != walletId)
            {
                return null;
            }

            accountId = account.Id;
        }
        else if ((await walletGateway.GetAccountsAsync(walletId, cancellationToken)).Count == 0)
        {
            // A wallet always has at least one account (М1) — no accounts means no wallet.
            return null;
        }

        var cursor = BalanceSnapshotCursor.TryDecode(request.Cursor);
        var limit = PageLimit.Clamp(request.Limit);

        var page = await repository.ListAsync(walletId, accountId, request.From, request.To, cursor, limit, cancellationToken);

        var items = page.Items.Select(BalanceSnapshotDto.FromDomain).ToList();
        var nextCursor = page.HasMore && page.Items.Count > 0
            ? new BalanceSnapshotCursor(page.Items[^1].SnapshotDate, page.Items[^1].AccountId).Encode()
            : null;

        return new BalanceSnapshotPageDto(items, nextCursor, page.HasMore);
    }
}

/// <summary>
/// The wallet chart in its display currency (docs/api/openapi.yaml: GET /wallets/{walletId}/display-balance-history;
/// ADR-0012 М13, К5) — computed on request by <see cref="WalletDisplayBalanceCalculator"/>. One point per date of
/// [max(from, earliest accounting start of the wallet's accounts), min(to, today)]; cursor — the last date of the
/// page. Null → wallet not found (404).
/// </summary>
public sealed record ListWalletDisplayBalanceHistoryQuery(Guid WalletId, DateOnly From, DateOnly To, string? Cursor, int Limit)
    : IRequest<WalletDisplayBalancePointPageDto?>, IQuery<WalletDisplayBalancePointPageDto?>;

public sealed class ListWalletDisplayBalanceHistoryQueryHandler(
    IWalletBalanceGateway walletGateway,
    IWalletTotalsSource walletTotals,
    WalletDisplayBalanceCalculator displayCalculator,
    IBusinessDateProvider businessDateProvider)
    : IRequestHandler<ListWalletDisplayBalanceHistoryQuery, WalletDisplayBalancePointPageDto?>
{
    public async Task<WalletDisplayBalancePointPageDto?> Handle(
        ListWalletDisplayBalanceHistoryQuery request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var wallet = await WalletDisplay.FindAsync(walletTotals, walletId, cancellationToken);
        if (wallet is null)
        {
            return null;
        }

        var accounts = await walletGateway.GetAccountsAsync(walletId, cancellationToken);
        var empty = new WalletDisplayBalancePointPageDto(walletId.Value, wallet.DisplayCurrencyId.Value, [], null, false);
        if (accounts.Count == 0)
        {
            return empty;
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var earliestStart = accounts.Min(a => a.AccountingStartDate);

        var start = request.From < earliestStart ? earliestStart : request.From;
        if (BalanceSnapshotCursor.TryDecode(request.Cursor) is { } cursor && cursor.SnapshotDate >= start)
        {
            start = cursor.SnapshotDate.AddDays(1);
        }

        var end = request.To < today ? request.To : today;
        if (start > end)
        {
            return empty;
        }

        var limit = PageLimit.Clamp(request.Limit);
        var pageEnd = start.AddDays(limit - 1);
        var hasMore = pageEnd < end;
        if (!hasMore)
        {
            pageEnd = end;
        }

        var points = await displayCalculator.CalculateAsync(accounts, wallet.DisplayCurrencyId, start, pageEnd, cancellationToken);
        var nextCursor = hasMore ? new BalanceSnapshotCursor(pageEnd, null).Encode() : null;

        return new WalletDisplayBalancePointPageDto(walletId.Value, wallet.DisplayCurrencyId.Value, points, nextCursor, hasMore);
    }
}

internal static class PageLimit
{
    public static int Clamp(int limit) => Math.Clamp(limit <= 0 ? 20 : limit, 1, 100);
}

internal static class WalletDisplay
{
    /// <summary>
    /// The wallet with its display currency and accounts. Wallets publishes the display currency only through
    /// IWalletTotalsSource (ADR-0013 §3), so the wallet is picked from the full list (a handful of wallets).
    /// </summary>
    public static async Task<WalletAccountsTotalInfo?> FindAsync(
        IWalletTotalsSource walletTotals, WalletId walletId, CancellationToken cancellationToken) =>
        (await walletTotals.GetAllWithAccountsAsync(cancellationToken)).FirstOrDefault(w => w.WalletId == walletId);
}

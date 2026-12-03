using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Read-only contract published by Wallets for ExchangeRates — the set of
/// currencies actually used by wallets, the current primary currency and the earliest
/// accounting start date (the left edge of rate history, ADR-0004 §9). ExchangeRates
/// uses the primary currency as the target; refresh source currencies come from the
/// active ReferenceData currencies (ADR-0004 §4).
/// Archived wallets are included — their balance history can still be shown in the
/// primary currency.
/// Stage 2 (ADR-0012, ADR-0013 §3; signature unchanged): PrimaryCurrencyId = display currency of the
/// primary wallet; AllWalletCurrencyIds = currencies of all accounts (archived included) ∪ display
/// currencies of all wallets; EarliestAccountingStartDate — the earliest among accounts and wallets.
/// </summary>
public interface IWalletCurrencySet
{
    Task<WalletCurrencySetResult> GetAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Only the current primary currency (the display currency of the primary wallet), one query — for cross rates
    /// (ADR-0013 §6), which go through the current primary currency only; null while there is no wallet.
    /// </summary>
    Task<CurrencyId?> GetPrimaryCurrencyIdAsync(CancellationToken cancellationToken);
}

public sealed record WalletCurrencySetResult(
    CurrencyId? PrimaryCurrencyId,
    IReadOnlyList<CurrencyId> AllWalletCurrencyIds,
    DateOnly? EarliestAccountingStartDate);

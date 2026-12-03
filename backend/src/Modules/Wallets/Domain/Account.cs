using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Domain;

/// <summary>
/// Account — the part of a wallet in one currency (ADR-0012 §1, М1; ADR-0013 §1). A child entity of the
/// <see cref="Wallet"/> aggregate: it is created, changed and removed only through the wallet, which checks
/// the invariants "one account per currency", "the last account stays" and "an account with history is
/// archived, not deleted". Balances are stored as bare decimals plus the account currency (like the wallet
/// before stage 2); <see cref="Money"/> is computed on read.
/// </summary>
public sealed class Account
{
    private decimal _initialBalanceAmount;
    private decimal _currentBalanceAmount;

    public AccountId Id { get; private set; }
    public WalletId WalletId { get; private set; }
    public CurrencyId CurrencyId { get; private set; }

    /// <summary>Own accounting start date of the account (ADR-0012 М12, К4).</summary>
    public DateOnly AccountingStartDate { get; private set; }

    /// <summary>Hidden from selection for new operations, balance and history still count (К8).</summary>
    public bool IsArchived { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Money InitialBalance => new(_initialBalanceAmount, CurrencyId);
    public Money CurrentBalance => new(_currentBalanceAmount, CurrencyId);

    private Account()
    {
        // Только для EF Core — материализация через backing fields.
    }

    internal static Account Create(
        AccountId id, WalletId walletId, Money initialBalance, DateOnly accountingStartDate, DateTimeOffset createdAt) => new()
    {
        Id = id,
        WalletId = walletId,
        CurrencyId = initialBalance.CurrencyId,
        _initialBalanceAmount = initialBalance.Amount,
        _currentBalanceAmount = initialBalance.Amount,
        AccountingStartDate = accountingStartDate,
        IsArchived = false,
        CreatedAt = createdAt,
    };

    internal void ApplyDelta(Money delta)
    {
        if (delta.CurrencyId != CurrencyId)
        {
            throw new AccountCurrencyMismatchException();
        }

        _currentBalanceAmount += delta.Amount;
    }

    internal void Archive() => IsArchived = true;

    /// <summary>К10-Б: only automatically, when a new operation or transfer lands in the account currency.</summary>
    internal void Unarchive() => IsArchived = false;

    /// <summary>Deprecated PUT /wallets/{id}/currency (single-account wallet without history only).</summary>
    internal void ChangeCurrency(CurrencyId currencyId) => CurrencyId = currencyId;
}

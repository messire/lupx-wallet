using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Reserved part of one account's money inside a fund (ADR-0010 §4; ADR-0012 М3, open question 9 A). Child entity
/// of <see cref="Fund"/>, changed only through the fund; identified by the fund and the account (issue #46, Р7: one
/// allocation per fund and account, no surrogate id). The amount is in the account currency (<see cref="CurrencyId"/>,
/// immutable: the currency of an account never changes, ADR-0014 §7), as stored; it is converted into the fund currency
/// at the current rate when read. <see cref="WalletId"/> is kept as a denormalized column (the wallet of the account:
/// wallet reservation probe, filters). A released allocation stays with amount 0: it is the allocation history that
/// forbids deleting the fund.
/// </summary>
public sealed class FundAllocation
{
    public FundId FundId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId AccountId { get; private set; }

    /// <summary>Currency of the account (= of <see cref="Amount"/>).</summary>
    public CurrencyId CurrencyId { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>
    /// Release blocker #97 (ADR-0023 §2): the reserve on the account at the R3 tracking start of the legacy reserve plans
    /// (business date of the migration) — the initial fact a reconciliation attributes (account currency). Set once by
    /// the migration; 0 for an allocation created later. Never changed by reserves, releases or spendings after the cutoff.
    /// </summary>
    public decimal InitialAmount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundAllocation()
    {
        // EF Core only.
    }

    internal static FundAllocation Create(
        FundId fundId, WalletId walletId, AccountId accountId, CurrencyId currencyId, DateTimeOffset now) => new()
    {
        FundId = fundId,
        WalletId = walletId,
        AccountId = accountId,
        CurrencyId = currencyId,
        Amount = 0m,
        CreatedAt = now,
        UpdatedAt = now,
    };

    internal void SetAmount(decimal amount, DateTimeOffset now)
    {
        Amount = amount;
        UpdatedAt = now;
    }
}

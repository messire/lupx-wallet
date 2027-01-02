using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// A reserve position of a fund (ADR-0032 §2; issue #157): the nominal set aside in the fund for one wallet, in the position's
/// own currency (<see cref="CurrencyId"/>), either on one account of the wallet (<see cref="AccountId"/> — an addressed
/// position) or for the whole wallet (<see cref="AccountId"/> null — a general position). Child entity of <see cref="Fund"/>,
/// changed only through the fund. <see cref="Id"/> is the stable identifier of the position: the journal and the linked
/// releases refer to it. One position per fund, wallet, scope (the account or the whole wallet) and currency — also for the
/// whole wallet (PostgreSQL: two partial unique indexes). The currencies of the fund, the position and the account may differ;
/// the position never creates an account, a posting or an exchange. The amount is the stored nominal; its coverage and value
/// in other currencies are computed when read. A released position stays with amount 0: it is the allocation history that
/// forbids deleting the fund.
/// <para>
/// Before #157 a position was identified by the fund and the account and its currency was the account currency; the migration
/// ReservePositions kept those positions addressed, with their amount, currency and account (ADR-0032 §5). Until the coverage
/// calculation (#158) the public write creates only addressed positions in the account currency.
/// </para>
/// </summary>
public sealed class FundAllocation
{
    public Guid Id { get; private set; }
    public FundId FundId { get; private set; }
    public WalletId WalletId { get; private set; }

    /// <summary>The account of an addressed position; null — the position belongs to the whole wallet.</summary>
    public AccountId? AccountId { get; private set; }

    /// <summary>Currency of the position (= of <see cref="Amount"/>); immutable.</summary>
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

    /// <summary>The position belongs to the whole wallet, not to one account (ADR-0032 §2).</summary>
    public bool IsWalletWide => AccountId is null;

    private FundAllocation()
    {
        // EF Core only.
    }

    internal static FundAllocation Create(
        FundId fundId, WalletId walletId, AccountId? accountId, CurrencyId currencyId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        FundId = fundId,
        WalletId = walletId,
        AccountId = accountId,
        CurrencyId = currencyId,
        Amount = 0m,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>The position of this fund, wallet, scope and currency (ADR-0032 §2: an increase adds to it).</summary>
    internal bool Matches(WalletId walletId, AccountId? accountId, CurrencyId currencyId) =>
        WalletId == walletId && AccountId == accountId && CurrencyId == currencyId;

    internal void SetAmount(decimal amount, DateTimeOffset now)
    {
        Amount = amount;
        UpdatedAt = now;
    }
}

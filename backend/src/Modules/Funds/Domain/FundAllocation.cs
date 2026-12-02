using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Reserved part of one account's money inside a fund (ADR-0010 §4; ADR-0012 М3, open question 9 A). Child entity
/// of <see cref="Fund"/>, changed only through the fund. The amount is in the account currency
/// (<see cref="CurrencyId"/>), as stored; it is converted into the fund currency at the current rate when read.
/// <see cref="WalletId"/> is kept as a denormalized column (the wallet of the account: wallet reservation probe,
/// filters). A released allocation stays with amount 0: it is the allocation history that forbids deleting the fund.
/// </summary>
public sealed class FundAllocation
{
    public Guid Id { get; private set; }
    public FundId FundId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId AccountId { get; private set; }

    /// <summary>Currency of the account (= of <see cref="Amount"/>).</summary>
    public CurrencyId CurrencyId { get; private set; }

    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundAllocation()
    {
        // EF Core only.
    }

    internal static FundAllocation Create(
        FundId fundId, WalletId walletId, AccountId accountId, CurrencyId currencyId, DateTimeOffset now) => new()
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

    internal void SetAmount(decimal amount, DateTimeOffset now)
    {
        Amount = amount;
        UpdatedAt = now;
    }

    /// <summary>
    /// A fully released allocation follows the account currency again (the deprecated PUT /wallets/{id}/currency may
    /// have changed the currency of an account without reserves since). A non-zero allocation keeps its currency:
    /// an account with a reserve cannot change currency.
    /// </summary>
    internal void FollowAccountCurrency(CurrencyId currencyId)
    {
        if (Amount == 0m)
        {
            CurrencyId = currencyId;
        }
    }
}

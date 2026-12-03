using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// ADR-0010 §4, B7 (ADR-0012 М3): free funds of an account = its balance − reserves of all active funds on the account,
/// in the account currency; a reserve from an account of any currency; expenses are not blocked. The account of a request
/// is the account itself or the only account of the wallet (deprecated form, ADR-0013 §10).
/// </summary>
public sealed class ReservationPolicyTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = AccountId.OfMigratedWallet(Wallet);
    private static readonly AccountId EurAccount = AccountId.New();

    private static Fund CreateFund() => Fund.Create(FundId.New(), "Фонд", 1000m, Usd, null, null, null);

    private static AccountBalanceInfo Account(
        AccountId id, CurrencyId currency, decimal balance, bool archived = false, bool walletArchived = false) =>
        new(id, Wallet, currency, new Money(0m, currency), new Money(balance, currency), new DateOnly(2026, 1, 1), archived, walletArchived);

    private static ReservationPolicy Policy(AccountId accountId, decimal reservedOnAccount)
    {
        var repository = Substitute.For<IFundRepository>();
        repository.GetReservedOnAccountAsync(accountId, Arg.Any<CancellationToken>()).Returns(reservedOnAccount);
        return new ReservationPolicy(repository);
    }

    [Fact]
    public async Task Reserve_WithinFreeFunds_CreatesAllocation()
    {
        var fund = CreateFund();

        await Policy(UsdAccount, reservedOnAccount: 200m).ReserveAsync(fund, Account(UsdAccount, Usd, 500m), 300m, CancellationToken.None);

        fund.AllocatedOn(Wallet).Should().Be(300m, "exactly the free amount can be reserved");
    }

    [Fact]
    public async Task Reserve_FromAnAccountInAnotherCurrency_IsAllowed_InTheAccountCurrency()
    {
        // ADR-0012 М3: a reserve in a USD fund from the EUR account of the wallet; the free funds are those of the EUR account.
        var fund = CreateFund();

        await Policy(EurAccount, reservedOnAccount: 50m).ReserveAsync(fund, Account(EurAccount, Eur, 100m), 50m, CancellationToken.None);

        var allocation = fund.Allocations.Single();
        allocation.AccountId.Should().Be(EurAccount);
        allocation.CurrencyId.Should().Be(Eur);
        allocation.Amount.Should().Be(50m);
    }

    [Fact]
    public async Task Reserve_MoreThanFreeFunds_Throws()
    {
        var fund = CreateFund();

        var act = () => Policy(UsdAccount, reservedOnAccount: 200m).ReserveAsync(fund, Account(UsdAccount, Usd, 500m), 300.0001m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(300m);
        fund.AllocatedOn(Wallet).Should().Be(0m);
    }

    [Fact]
    public async Task Reserve_FreeFundsAreThoseOfTheAccount_NotOfTheWholeWallet()
    {
        var fund = CreateFund();

        var act = () => Policy(EurAccount, reservedOnAccount: 0m).ReserveAsync(fund, Account(EurAccount, Eur, 10m), 11m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(10m);
    }

    [Fact]
    public async Task Reserve_BalanceBelowReserves_ReportsZeroFree()
    {
        var fund = CreateFund();

        var act = () => Policy(UsdAccount, reservedOnAccount: 150m).ReserveAsync(fund, Account(UsdAccount, Usd, 100m), 1m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(0m);
    }

    [Fact]
    public async Task Reserve_ArchivedWallet_Throws()
    {
        var act = () => Policy(UsdAccount, 0m).ReserveAsync(CreateFund(), Account(UsdAccount, Usd, 500m, walletArchived: true), 1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundWalletArchivedException>();
    }

    [Fact]
    public async Task Reserve_ArchivedAccount_Throws()
    {
        var act = () => Policy(EurAccount, 0m).ReserveAsync(CreateFund(), Account(EurAccount, Eur, 500m, archived: true), 1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundAccountArchivedException>();
    }

    [Fact]
    public async Task Reserve_NonPositiveAmount_IsAValidationErrorEvenWithoutFreeFunds()
    {
        var act = () => Policy(UsdAccount, 0m).ReserveAsync(CreateFund(), Account(UsdAccount, Usd, -10m), -1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundAmountMustBePositiveException>();
    }

    // ---- FundAccountResolver (ADR-0013 §10) ----

    private static FundAccountResolver Resolver(params AccountBalanceInfo[] accounts)
    {
        var gateway = Substitute.For<IWalletBalanceGateway>();
        gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            (IReadOnlyList<AccountBalanceInfo>)accounts.Where(a => a.WalletId == ci.Arg<WalletId>()).ToList());
        gateway.GetAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            accounts.FirstOrDefault(a => a.Id == ci.Arg<AccountId>()));
        return new FundAccountResolver(gateway);
    }

    [Fact]
    public async Task Resolve_ByAccount_ReturnsIt()
    {
        var account = await Resolver(Account(UsdAccount, Usd, 1m), Account(EurAccount, Eur, 1m))
            .ResolveAsync(EurAccount.Value, null, CancellationToken.None);

        account.Id.Should().Be(EurAccount);
    }

    [Fact]
    public async Task Resolve_DeprecatedWalletForm_WithOneAccount_ReturnsIt()
    {
        var account = await Resolver(Account(UsdAccount, Usd, 1m)).ResolveAsync(null, Wallet.Value, CancellationToken.None);

        account.Id.Should().Be(UsdAccount);
    }

    [Fact]
    public async Task Resolve_DeprecatedWalletForm_WithSeveralAccounts_ThrowsAccountRequired()
    {
        var act = () => Resolver(Account(UsdAccount, Usd, 1m), Account(EurAccount, Eur, 1m)).ResolveAsync(null, Wallet.Value, CancellationToken.None);

        await act.Should().ThrowAsync<FundAccountRequiredException>();
    }

    [Fact]
    public async Task Resolve_UnknownWalletOrAccount_Throws()
    {
        var resolver = Resolver(Account(UsdAccount, Usd, 1m));

        await resolver.Invoking(r => r.ResolveAsync(null, Guid.NewGuid(), CancellationToken.None)).Should().ThrowAsync<FundWalletNotFoundException>();
        await resolver.Invoking(r => r.ResolveAsync(Guid.NewGuid(), null, CancellationToken.None)).Should().ThrowAsync<FundAccountNotFoundException>();
        await resolver.Invoking(r => r.ResolveAsync(null, null, CancellationToken.None)).Should().ThrowAsync<FundAccountRequiredException>();
    }

    [Fact]
    public async Task Resolve_AccountOfAnotherWallet_Throws()
    {
        var act = () => Resolver(Account(UsdAccount, Usd, 1m)).ResolveAsync(UsdAccount.Value, Guid.NewGuid(), CancellationToken.None);

        await act.Should().ThrowAsync<FundAccountWalletMismatchException>();
    }
}

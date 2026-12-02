using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Operations.AccountTestSupport;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// POST /operations/expense-split (ADR-0012 §2, ADR-0013 §5): предложение частей списания расхода — то же, что сделал
/// бы POST /operations без parts; ничего не сохраняется и счёт не создаётся (К1).
/// </summary>
public sealed class ProposeExpenseSplitQueryHandlerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IOperationRepository _repository = Substitute.For<IOperationRepository>();
    private readonly IWalletBalanceGateway _gateway = Substitute.For<IWalletBalanceGateway>();
    private readonly ICurrencyLookup _currencies = AllCurrenciesActive();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();

    private ProposeExpenseSplitQueryHandler CreateHandler() => new(_repository, _gateway, _currencies, Planner(rates: _rates));

    [Fact]
    public async Task OwnerExample_ProposesAccountCFirstThenTheOtherAccount()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur, currentBalance: 100m);
        var usd = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, eur, usd);
        _rates.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns((1.1m, new DateOnly(2026, 12, 1)));

        var proposal = await CreateHandler().Handle(new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 150m), CancellationToken.None);

        proposal.Parts.Should().HaveCount(2);
        proposal.Parts[0].Should().Be(new ExpenseSplitProposalPartDto(eur.Id.Value, Eur.Value, -100m, 100m, 1m, 100m));
        proposal.Parts[1].Should().Be(new ExpenseSplitProposalPartDto(usd.Id.Value, Usd.Value, -55m, 50m, 1.1m, 100m));
        proposal.UncoveredAmount.Should().Be(0m);
        proposal.AccountsWithoutRate.Should().BeEmpty();
        proposal.RatesAsOfDate.Should().Be(new DateOnly(2026, 12, 1));
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CurrencyWithoutAccount_FirstPartHasNoAccountAndNothingIsCreated_K1()
    {
        var walletId = WalletId.New();
        var eur = _gateway.ArrangeSingleAccountWallet(walletId, Eur, currentBalance: 100m);
        _rates.GetLatestRateWithDateAsync(Usd, Eur, Arg.Any<CancellationToken>()).Returns((0.5m, new DateOnly(2026, 12, 1)));

        var proposal = await CreateHandler().Handle(new ProposeExpenseSplitQuery(walletId.Value, Usd.Value, 40m), CancellationToken.None);

        proposal.Parts[0].AccountId.Should().BeNull();
        proposal.Parts[0].Amount.Should().Be(0m);
        proposal.Parts[1].AccountId.Should().Be(eur.Id.Value);
        proposal.Parts[1].Amount.Should().Be(-20m);
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OperationDate_AccountStartingLater_IsNotProposed_WithoutDateItIs()
    {
        var walletId = WalletId.New();
        var date = new DateOnly(2026, 11, 10);
        var eur = Account(walletId, Eur, currentBalance: 10m, accountingStartDate: new DateOnly(2026, 1, 1));
        var usd = Account(walletId, Usd, currentBalance: 100m, accountingStartDate: date.AddDays(1));
        _gateway.ArrangeAccounts(walletId, eur, usd);
        _rates.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns((1m, new DateOnly(2026, 12, 1)));

        var dated = await CreateHandler().Handle(
            new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 50m, OperationDate: date), CancellationToken.None);
        var undated = await CreateHandler().Handle(new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 50m), CancellationToken.None);

        dated.Parts.Should().ContainSingle("review W3 N4: POST /operations on that date would reject the USD account");
        dated.UncoveredAmount.Should().Be(40m);
        undated.Parts.Select(p => p.AccountId).Should().Equal(eur.Id.Value, usd.Id.Value);
    }

    [Fact]
    public async Task NoRate_ListsTheAccountsWithoutRateAndLeavesTheRestUncovered()
    {
        var walletId = WalletId.New();
        var usd = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, Account(walletId, Eur, currentBalance: 10m), usd);

        var proposal = await CreateHandler().Handle(new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 50m), CancellationToken.None);

        proposal.AccountsWithoutRate.Should().Equal(usd.Id.Value);
        proposal.UncoveredAmount.Should().Be(40m);
        proposal.Parts.Should().ContainSingle().Which.Amount.Should().Be(-50m);
    }

    [Fact]
    public async Task ForAnEdit_TheOperationsCurrentEffectIsTakenOut()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur, currentBalance: 0m, id: AccountOf(walletId));
        var usd = Account(walletId, Usd, currentBalance: 45m);
        _gateway.ArrangeAccounts(walletId, eur, usd);
        _rates.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns((1.1m, new DateOnly(2026, 12, 1)));
        var existing = Operation.Create(
            OperationId.New(), walletId, eur.Id, OperationTypeId.New(), OperationEffectKind.Expense, new Money(150m, Eur), Today, null,
            new Money(-100m, Eur), [new SpillPartSpec(usd.Id, Usd, 55m, 50m, 1.1m, false)]);
        _repository.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var proposal = await CreateHandler().Handle(
            new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 150m, existing.Id.Value), CancellationToken.None);

        proposal.Parts[0].Amount.Should().Be(-100m);
        proposal.Parts[1].Amount.Should().Be(-55m);
        proposal.Parts[1].Free.Should().Be(100m);
    }

    [Fact]
    public async Task NonPositiveAmount_ThrowsOperationAmountMustBePositive()
    {
        var act = () => CreateHandler().Handle(new ProposeExpenseSplitQuery(Guid.NewGuid(), Eur.Value, 0m), CancellationToken.None);

        await act.Should().ThrowAsync<OperationAmountMustBePositiveException>();
    }

    [Fact]
    public async Task UnknownWallet_ThrowsWalletReferenceNotFound()
    {
        _gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<AccountBalanceInfo>());

        var act = () => CreateHandler().Handle(new ProposeExpenseSplitQuery(Guid.NewGuid(), Eur.Value, 10m), CancellationToken.None);

        await act.Should().ThrowAsync<WalletReferenceNotFoundException>();
    }

    [Fact]
    public async Task UnknownOperation_ThrowsKeyNotFound()
    {
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, Eur);

        var act = () => CreateHandler().Handle(
            new ProposeExpenseSplitQuery(walletId.Value, Eur.Value, 10m, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }
}

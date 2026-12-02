using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Backfill commands (ADR-0003, §3/§4; ADR-0013 §8): per account from (latest snapshot of the account + 1) or from
/// the account's own accounting start date; the wallet command does the same for each account of the wallet.
/// </summary>
public sealed class BackfillWalletBalanceSnapshotsCommandHandlerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IBalanceHistoryUnitOfWork _unitOfWork = Substitute.For<IBalanceHistoryUnitOfWork>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();
    private readonly List<BalanceSnapshot> _added = [];

    public BackfillWalletBalanceSnapshotsCommandHandlerTests()
    {
        _repository.When(r => r.Add(Arg.Any<BalanceSnapshot>())).Do(call => _added.Add(call.Arg<BalanceSnapshot>()));
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());
    }

    private BalanceRecalculationService Recalculation() => new(_repository, _unitOfWork, _walletGateway, _operationsLookup);

    private AccountBalanceInfo Arrange(AccountBalanceInfo account, DateOnly? latestSnapshot)
    {
        _walletGateway.GetAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        _repository.GetLatestSnapshotDateAsync(account.Id, Arg.Any<CancellationToken>()).Returns(latestSnapshot);
        return account;
    }

    [Fact]
    public async Task AccountCommand_NoSnapshots_StartsFromTheAccountsAccountingStartDate()
    {
        var account = Arrange(Account(WalletId.New(), Eur, initialBalance: 50m, accountingStartDate: Today.AddDays(-2)), null);

        await new BackfillAccountBalanceSnapshotsCommandHandler(_repository, _walletGateway, Recalculation())
            .Handle(new BackfillAccountBalanceSnapshotsCommand(account.Id), CancellationToken.None);

        _added.Select(s => s.SnapshotDate).Should().Equal(Today.AddDays(-2), Today.AddDays(-1), Today);
        _added.Should().OnlyContain(s => s.AccountId == account.Id && s.Balance.Amount == 50m);
    }

    [Fact]
    public async Task AccountCommand_WithSnapshots_StartsTheDayAfterTheLatestOne()
    {
        var account = Arrange(Account(WalletId.New(), Eur), Today.AddDays(-1));

        await new BackfillAccountBalanceSnapshotsCommandHandler(_repository, _walletGateway, Recalculation())
            .Handle(new BackfillAccountBalanceSnapshotsCommand(account.Id), CancellationToken.None);

        await _repository.Received(1).GetRangeAsync(account.Id, Today, Today, Arg.Any<CancellationToken>());
        _added.Should().ContainSingle(s => s.SnapshotDate == Today);
    }

    [Fact]
    public async Task AccountCommand_AccountNotFound_DoesNothing()
    {
        var accountId = AccountId.New();
        _walletGateway.GetAccountAsync(accountId, Arg.Any<CancellationToken>()).Returns((AccountBalanceInfo?)null);

        await new BackfillAccountBalanceSnapshotsCommandHandler(_repository, _walletGateway, Recalculation())
            .Handle(new BackfillAccountBalanceSnapshotsCommand(accountId), CancellationToken.None);

        await _repository.DidNotReceive().GetLatestSnapshotDateAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>());
        _added.Should().BeEmpty();
    }

    [Fact]
    public async Task WalletCommand_BackfillsEachAccountFromItsOwnPosition()
    {
        var walletId = WalletId.New();
        var eur = Arrange(Account(walletId, Eur, accountingStartDate: Today.AddDays(-5)), Today.AddDays(-1));
        var usd = Arrange(Account(walletId, Usd, accountingStartDate: Today.AddDays(-1)), null);
        _walletGateway.GetAccountsAsync(walletId, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { eur, usd });

        await new BackfillWalletBalanceSnapshotsCommandHandler(_repository, _walletGateway, Recalculation())
            .Handle(new BackfillWalletBalanceSnapshotsCommand(walletId), CancellationToken.None);

        _added.Where(s => s.AccountId == eur.Id).Select(s => s.SnapshotDate).Should().Equal(Today);
        _added.Where(s => s.AccountId == usd.Id).Select(s => s.SnapshotDate).Should().Equal(Today.AddDays(-1), Today);
    }
}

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
/// BalanceRecalculationService (ddd-model.md, §2.6; ADR-0003; ADR-0013 §8) — the cascade per account:
/// InitialBalance + the account's daily deltas (operations on the account and spill parts taken from it)
/// for every date of [max(fromDate, AccountingStartDate) .. today], under the lock of the account's wallet.
/// </summary>
public sealed class BalanceRecalculationServiceTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IBalanceHistoryUnitOfWork _unitOfWork = Substitute.For<IBalanceHistoryUnitOfWork>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();
    private readonly List<BalanceSnapshot> _added = [];

    public BalanceRecalculationServiceTests()
    {
        _repository.When(r => r.Add(Arg.Any<BalanceSnapshot>())).Do(call => _added.Add(call.Arg<BalanceSnapshot>()));
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());
    }

    private BalanceRecalculationService CreateService() => new(_repository, _unitOfWork, _walletGateway, _operationsLookup, TestBusinessDate.Utc);

    private AccountBalanceInfo Arrange(AccountBalanceInfo account)
    {
        _walletGateway.GetAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        return account;
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_AcquiresTheLockOfTheAccountsWalletBeforeTouchingSnapshots()
    {
        var walletId = WalletId.New();
        var account = Arrange(Account(walletId, Eur));

        await CreateService().RecalculateAccountFromAsync(account.Id, Today, CancellationToken.None);

        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
            _operationsLookup.GetDailyAccountDeltasUpToAsync(account.Id, Today, Arg.Any<CancellationToken>());
            _repository.GetRangeAsync(account.Id, Today, Today, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_AccountNotFound_ReturnsWithoutLockingOrSaving()
    {
        var accountId = AccountId.New();
        _walletGateway.GetAccountAsync(accountId, Arg.Any<CancellationToken>()).Returns((AccountBalanceInfo?)null);

        var act = () => CreateService().RecalculateAccountFromAsync(accountId, Today, CancellationToken.None);

        await act.Should().NotThrowAsync();
        await _unitOfWork.DidNotReceive().AcquireWalletLockAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_FromDateAfterToday_DoesNothing()
    {
        var account = Arrange(Account(WalletId.New(), Eur));

        await CreateService().RecalculateAccountFromAsync(account.Id, Today.AddDays(5), CancellationToken.None);

        _added.Should().BeEmpty();
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_FromDateBeforeAccountStart_ClampsToTheAccountsOwnStartDate()
    {
        // К4: each account has its own accounting start date (an account added later than the wallet).
        var account = Arrange(Account(WalletId.New(), Usd, initialBalance: 1000m, accountingStartDate: Today));

        await CreateService().RecalculateAccountFromAsync(account.Id, Today.AddYears(-1), CancellationToken.None);

        _added.Should().ContainSingle(s => s.SnapshotDate == Today && s.Balance.Amount == 1000m);
        await _repository.Received(1).GetRangeAsync(account.Id, Today, Today, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_DeltasIncludeSpillParts_SnapshotsFollowTheAccountsRunningBalance()
    {
        // The USD account: +200 income two days ago; yesterday a EUR expense took 110 USD from it as a spill part
        // (ADR-0012 §2) and on the same day a USD expense of 30 — the lookup may return several rows per date.
        var walletId = WalletId.New();
        var usd = Arrange(Account(walletId, Usd, initialBalance: 100m));
        var from = Today.AddDays(-2);
        _operationsLookup.GetDailyAccountDeltasUpToAsync(usd.Id, Today, Arg.Any<CancellationToken>())
            .Returns(Deltas((Today.AddDays(-10), 5m), (from, 200m), (from.AddDays(1), -110m), (from.AddDays(1), -30m)));

        await CreateService().RecalculateAccountFromAsync(usd.Id, from, CancellationToken.None);

        _added.Should().HaveCount(3).And.OnlyContain(s => s.AccountId == usd.Id && s.WalletId == walletId && s.CurrencyId == Usd);
        _added.Single(s => s.SnapshotDate == from).Balance.Amount.Should().Be(305m, "100 + 5 before the range + 200");
        _added.Single(s => s.SnapshotDate == from.AddDays(1)).Balance.Amount.Should().Be(165m, "305 - 110 (spill part) - 30");
        _added.Single(s => s.SnapshotDate == Today).Balance.Amount.Should().Be(165m);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecalculateAccountFromAsync_ExistingSnapshots_UpdatesOnlyChangedOnes()
    {
        var account = Arrange(Account(WalletId.New(), Eur, initialBalance: 100m));
        var changed = Snapshot(account, Today.AddDays(-1), 999m);
        var unchanged = Snapshot(account, Today, 100m);
        changed.ClearDomainEvents();
        unchanged.ClearDomainEvents();
        _repository.GetRangeAsync(account.Id, Today.AddDays(-1), Today, Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot> { changed, unchanged });

        await CreateService().RecalculateAccountFromAsync(account.Id, Today.AddDays(-1), CancellationToken.None);

        changed.Balance.Amount.Should().Be(100m);
        changed.DomainEvents.OfType<BalanceSnapshotUpdated>().Should().ContainSingle();
        unchanged.DomainEvents.Should().BeEmpty("an unchanged value must not produce an audit entry");
        _added.Should().BeEmpty();
    }

    [Fact]
    public async Task RecalculateWalletFromAsync_RecalculatesEveryAccountOfTheWalletIncludingArchived()
    {
        var walletId = WalletId.New();
        var eur = Arrange(Account(walletId, Eur, initialBalance: 10m));
        var usd = Arrange(Account(walletId, Usd, initialBalance: 20m, isArchived: true));
        _walletGateway.GetAccountsAsync(walletId, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { eur, usd });

        await CreateService().RecalculateWalletFromAsync(walletId, Today, CancellationToken.None);

        _added.Should().HaveCount(2);
        _added.Should().ContainSingle(s => s.AccountId == eur.Id && s.Balance.Amount == 10m);
        _added.Should().ContainSingle(s => s.AccountId == usd.Id && s.Balance.Amount == 20m);
    }
}

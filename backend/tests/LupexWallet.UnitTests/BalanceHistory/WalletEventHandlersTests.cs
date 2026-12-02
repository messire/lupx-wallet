using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Wallets event subscribers (ADR-0002, §2; К8, ADR-0013 §9): snapshots are derived data — removed with the wallet
/// (all accounts) or with an account (that account only), BalanceSnapshotDeleted for audit, under the wallet lock;
/// on a currency change removed in a SEPARATE SaveChanges and rebuilt for every account in its current currency.
/// </summary>
public sealed class WalletEventHandlersTests
{
    private static readonly CurrencyId OldCurrency = new(Guid.NewGuid());
    private static readonly CurrencyId NewCurrency = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IBalanceHistoryUnitOfWork _unitOfWork = Substitute.For<IBalanceHistoryUnitOfWork>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();

    public WalletEventHandlersTests()
    {
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());
    }

    private BalanceRecalculationService Recalculation() => new(_repository, _unitOfWork, _walletGateway, _operationsLookup);

    [Fact]
    public async Task WalletDeleted_RemovesTheSnapshotsOfEveryAccountUnderTheWalletLockAndSavesOnce()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, OldCurrency);
        var usd = Account(walletId, NewCurrency);
        var snapshots = new[] { Snapshot(eur, Today, 1m), Snapshot(usd, Today, 2m) };
        _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>()).Returns(snapshots);

        await new WalletDeletedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<WalletDeleted>(new WalletDeleted(walletId)), CancellationToken.None);

        foreach (var snapshot in snapshots)
        {
            _repository.Received(1).Remove(snapshot);
            snapshot.DomainEvents.OfType<BalanceSnapshotDeleted>().Should().ContainSingle();
        }

        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
            _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task WalletDeleted_NoSnapshots_DoesNotSave()
    {
        var walletId = WalletId.New();
        _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>()).Returns(Array.Empty<BalanceSnapshot>());

        await new WalletDeletedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<WalletDeleted>(new WalletDeleted(walletId)), CancellationToken.None);

        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AccountRemoved_RemovesOnlyThatAccountsSnapshotsUnderTheWalletLock()
    {
        var walletId = WalletId.New();
        var account = Account(walletId, NewCurrency);
        var snapshot = Snapshot(account, Today, 5m);
        _repository.GetAllForAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(new[] { snapshot });

        await new AccountRemovedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<AccountRemoved>(new AccountRemoved(walletId, account.Id, NewCurrency)), CancellationToken.None);

        _repository.Received(1).Remove(snapshot);
        snapshot.DomainEvents.OfType<BalanceSnapshotDeleted>().Should().ContainSingle()
            .Which.AccountId.Should().Be(account.Id);
        await _repository.DidNotReceive().GetAllForWalletAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WalletCurrencyChanged_RemovesOldSnapshotsInASeparateSaveThenRebuildsInTheAccountsNewCurrency()
    {
        var walletId = WalletId.New();
        var start = Today.AddDays(-1);
        var before = Account(walletId, OldCurrency, accountingStartDate: start);
        var after = before with { CurrencyId = NewCurrency, InitialBalance = new Money(7m, NewCurrency) };
        var old = Snapshot(before, start, 7m);
        _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>()).Returns(new[] { old });
        _walletGateway.GetAccountsAsync(walletId, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { after });
        _walletGateway.GetAccountAsync(after.Id, Arg.Any<CancellationToken>()).Returns(after);
        var added = new List<BalanceSnapshot>();
        _repository.When(r => r.Add(Arg.Any<BalanceSnapshot>())).Do(call => added.Add(call.Arg<BalanceSnapshot>()));

        await new WalletCurrencyChangedHandler(_repository, _unitOfWork, Recalculation()).Handle(
            new DomainEventNotification<WalletCurrencyChanged>(new WalletCurrencyChanged(walletId, OldCurrency, NewCurrency)),
            CancellationToken.None);

        _repository.Received(1).Remove(old);
        added.Select(s => s.SnapshotDate).Should().Equal(start, Today);
        added.Should().OnlyContain(s => s.CurrencyId == NewCurrency && s.AccountId == after.Id);
        await _unitOfWork.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}

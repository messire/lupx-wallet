using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Operations event subscribers (ADR-0003; ADR-0013 §1, §8): each account in AffectedAccountIds (account C and the
/// accounts of the spill parts, or both sides of a transfer — ADR-0014 §6) is recalculated from the operation date.
/// The recalculation start is observed through the snapshot range the real service reads.
/// </summary>
public sealed class OperationEventHandlersTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IBalanceHistoryUnitOfWork _unitOfWork = Substitute.For<IBalanceHistoryUnitOfWork>();
    private readonly IWalletBalanceGateway _walletGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletOperationsLookup _operationsLookup = Substitute.For<IWalletOperationsLookup>();

    private readonly WalletId _walletId = WalletId.New();
    private readonly AccountBalanceInfo _eur;
    private readonly AccountBalanceInfo _usd;

    public OperationEventHandlersTests()
    {
        _repository.GetRangeAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<BalanceSnapshot>());
        _operationsLookup.GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new List<DailyOperationsDelta>());

        _eur = Arrange(Account(_walletId, Eur));
        _usd = Arrange(Account(_walletId, Usd));
        _walletGateway.GetAccountsAsync(_walletId, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { _eur, _usd });
    }

    private AccountBalanceInfo Arrange(AccountBalanceInfo account)
    {
        _walletGateway.GetAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        return account;
    }

    private BalanceRecalculationService Recalculation() => new(_repository, _unitOfWork, _walletGateway, _operationsLookup, TestBusinessDate.Utc);

    private Task RecalculatedFrom(AccountBalanceInfo account, DateOnly from) =>
        _repository.Received(1).GetRangeAsync(account.Id, from, Today, Arg.Any<CancellationToken>());

    private Task NotRecalculated(AccountBalanceInfo account) =>
        _repository.DidNotReceive().GetRangeAsync(account.Id, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task OperationCreated_WithAffectedAccounts_RecalculatesAccountCAndThePartAccountsOnly()
    {
        var thirdAccount = Arrange(Account(_walletId, new CurrencyId(Guid.NewGuid())));
        var date = Today.AddDays(-3);

        await new OperationCreatedHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationCreated>(new OperationCreated(OperationId.New(), OperationKind.Expense, date, [_eur.Id, _usd.Id], [_walletId])),
            CancellationToken.None);

        await RecalculatedFrom(_eur, date);
        await RecalculatedFrom(_usd, date);
        await NotRecalculated(thirdAccount);
    }

    [Fact]
    public async Task OperationCreated_TransferBetweenWallets_RecalculatesBothSidesOnly()
    {
        // ADR-0014 §3, §6: a transfer is one transaction and raises one event naming both postings.
        var otherWallet = WalletId.New();
        var otherAccount = Arrange(Account(otherWallet, Usd));
        var date = Today.AddDays(-2);

        await new OperationCreatedHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationCreated>(new OperationCreated(
                OperationId.New(), OperationKind.Transfer, date, [_eur.Id, otherAccount.Id], [_walletId, otherWallet])),
            CancellationToken.None);

        await RecalculatedFrom(_eur, date);
        await RecalculatedFrom(otherAccount, date);
        await NotRecalculated(_usd);
    }

    [Fact]
    public async Task OperationUpdated_PreviousAndCurrentAccounts_EachFromItsDate_SharedAccountFromTheEarlier()
    {
        // Moved from (EUR + part USD, 5 days ago) to (USD only, 2 days ago): EUR from -5, USD from min(-5, -2).
        var previousDate = Today.AddDays(-5);
        var date = Today.AddDays(-2);

        await new OperationUpdatedHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationUpdated>(new OperationUpdated(
                OperationId.New(), OperationKind.Expense, OperationKind.Expense, date, previousDate,
                [_usd.Id], [_eur.Id, _usd.Id], [_walletId], [_walletId])),
            CancellationToken.None);

        await RecalculatedFrom(_eur, previousDate);
        await RecalculatedFrom(_usd, previousDate);
    }

    [Fact]
    public async Task OperationUpdated_MovedToAnotherWallet_RecalculatesPreviousAndNewAccountsFromTheirDates()
    {
        var otherWallet = WalletId.New();
        var otherAccount = Arrange(Account(otherWallet, Eur));
        _walletGateway.GetAccountsAsync(otherWallet, Arg.Any<CancellationToken>()).Returns(new List<AccountBalanceInfo> { otherAccount });
        var previousDate = Today.AddDays(-4);
        var date = Today.AddDays(-1);

        await new OperationUpdatedHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationUpdated>(new OperationUpdated(
                OperationId.New(), OperationKind.Income, OperationKind.Income, date, previousDate,
                [otherAccount.Id], [_eur.Id], [otherWallet], [_walletId])),
            CancellationToken.None);

        await RecalculatedFrom(_eur, previousDate);
        await RecalculatedFrom(otherAccount, date);
        await NotRecalculated(_usd);
    }

    [Fact]
    public async Task OperationDeletedAndRestored_RecalculateTheAffectedAccounts()
    {
        var date = Today.AddDays(-1);

        await new OperationDeletedHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationDeleted>(new OperationDeleted(OperationId.New(), OperationKind.Income, date, [_usd.Id], [_walletId])),
            CancellationToken.None);
        await new OperationRestoredHandler(Recalculation()).Handle(
            new DomainEventNotification<OperationRestored>(new OperationRestored(OperationId.New(), OperationKind.Income, date, [_usd.Id], [_walletId])),
            CancellationToken.None);

        await _repository.Received(2).GetRangeAsync(_usd.Id, date, Today, Arg.Any<CancellationToken>());
        await NotRecalculated(_eur);
    }

    [Fact]
    public async Task CorrectionRecalculated_WithAccount_RecalculatesThatAccountOnly()
    {
        var date = Today.AddDays(-6);

        await new CorrectionRecalculatedHandler(Recalculation()).Handle(
            new DomainEventNotification<CorrectionRecalculated>(new CorrectionRecalculated(OperationId.New(), _walletId, date, _eur.Id)),
            CancellationToken.None);

        await RecalculatedFrom(_eur, date);
        await NotRecalculated(_usd);
    }
}

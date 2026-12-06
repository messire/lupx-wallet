using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Пакетные остатки на конец дня (ADR-0017 §8): AccountBalanceOnDateCalculator.GetManyAsync даёт по каждой паре
/// (счёт, дата) то же, что GetAsync (до начала учёта — 0, слепок, иначе InitialBalance + дельты), фиксированным числом
/// запросов — один на слепки и не больше одного на дельты; порт IAccountClosingBalancesLookup берёт счета из
/// IWalletScopeSource и пропускает неизвестные.
/// </summary>
public sealed class AccountClosingBalancesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly Start = new(2026, 10, 1);
    private static readonly DateOnly Oct31 = new(2026, 10, 31);
    private static readonly DateOnly Nov30 = new(2026, 11, 30);

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IWalletOperationsLookup _operations = Substitute.For<IWalletOperationsLookup>();
    private readonly WalletId _walletId = WalletId.New();

    private AccountBalanceOnDateCalculator Calculator() => new(_repository, _operations);

    private void Snapshots(params BalanceSnapshot[] snapshots) =>
        _repository.GetForAccountsOnDatesAsync(
                Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<IReadOnlyCollection<DateOnly>>(), Arg.Any<CancellationToken>())
            .Returns(snapshots);

    private void BatchDeltas(params (AccountId Account, DateOnly Date, decimal Delta)[] deltas) =>
        _operations.GetDailyDeltasOfAccountsUpToAsync(
                Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlyDictionary<AccountId, IReadOnlyList<DailyOperationsDelta>>)deltas
                .Where(d => call.ArgAt<IReadOnlyCollection<AccountId>>(0).Contains(d.Account) && d.Date <= call.ArgAt<DateOnly>(1))
                .GroupBy(d => d.Account)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<DailyOperationsDelta>)g.Select(d => new DailyOperationsDelta(d.Date, d.Delta)).ToList()));

    [Fact]
    public async Task EveryPair_FollowsTheSingleDateRule_BeforeStartZero_StartDateIncludesInitial_SnapshotWins()
    {
        var withSnapshot = Account(_walletId, Usd, initialBalance: 100m, accountingStartDate: Start);
        var withDeltas = Account(_walletId, Usd, initialBalance: 200m, accountingStartDate: Start);
        Snapshots(Snapshot(withSnapshot, Oct31, 777m));
        BatchDeltas((withDeltas.Id, Start, 5m), (withDeltas.Id, Oct31, 10m), (withDeltas.Id, Nov30, -50m), (withSnapshot.Id, Start, 1m));

        var before = Start.AddDays(-1);
        var result = await Calculator().GetManyAsync([withSnapshot, withDeltas], [before, Start, Oct31, Nov30, Oct31], CancellationToken.None);

        result.Should().HaveCount(8, "дубли дат схлопываются");
        result[(withSnapshot.Id, before)].Should().Be(0m);
        result[(withSnapshot.Id, Start)].Should().Be(101m, "на дату начала учёта — InitialBalance и дельты этого дня");
        result[(withSnapshot.Id, Oct31)].Should().Be(777m, "есть слепок");
        result[(withSnapshot.Id, Nov30)].Should().Be(101m);
        result[(withDeltas.Id, before)].Should().Be(0m);
        result[(withDeltas.Id, Start)].Should().Be(205m);
        result[(withDeltas.Id, Oct31)].Should().Be(215m);
        result[(withDeltas.Id, Nov30)].Should().Be(165m);

        await _repository.Received(1).GetForAccountsOnDatesAsync(
            Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<IReadOnlyCollection<DateOnly>>(), Arg.Any<CancellationToken>());
        await _operations.Received(1).GetDailyDeltasOfAccountsUpToAsync(
            Arg.Is<IReadOnlyCollection<AccountId>>(ids => ids.Count == 2), Nov30, Arg.Any<CancellationToken>());
        await _operations.DidNotReceive().GetDailyAccountDeltasUpToAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().GetAsync(Arg.Any<AccountId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameAsGetAsync_ForEveryPair()
    {
        var account = Account(_walletId, Usd, initialBalance: 50m, accountingStartDate: Start);
        Snapshots(Snapshot(account, Oct31, 70m));
        BatchDeltas((account.Id, Start.AddDays(3), 7m), (account.Id, Nov30, 3m));
        _repository.GetAsync(account.Id, Oct31, Arg.Any<CancellationToken>()).Returns(Snapshot(account, Oct31, 70m));
        _operations.GetDailyAccountDeltasUpToAsync(account.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call => BalanceHistoryTestData.Deltas((Start.AddDays(3), 7m), (Nov30, 3m)).Where(d => d.OperationDate <= call.ArgAt<DateOnly>(1)).ToList());

        DateOnly[] dates = [Start.AddDays(-5), Start, Start.AddDays(3), Oct31, Nov30];
        var many = await Calculator().GetManyAsync([account], dates, CancellationToken.None);

        foreach (var date in dates)
        {
            many[(account.Id, date)].Should().Be(await Calculator().GetAsync(account, date, CancellationToken.None), date.ToString());
        }
    }

    [Fact]
    public async Task AllPairsCoveredBySnapshotsOrBeforeStart_DoNotReadDeltas()
    {
        var account = Account(_walletId, Usd, initialBalance: 10m, accountingStartDate: Oct31);
        Snapshots(Snapshot(account, Nov30, 12m));

        var result = await Calculator().GetManyAsync([account], [Start, Nov30], CancellationToken.None);

        result[(account.Id, Start)].Should().Be(0m);
        result[(account.Id, Nov30)].Should().Be(12m);
        await _operations.DidNotReceiveWithAnyArgs().GetDailyDeltasOfAccountsUpToAsync(default!, default, default);
    }

    [Fact]
    public async Task NoAccountsOrNoDates_ReadNothing()
    {
        (await Calculator().GetManyAsync([], [Nov30], CancellationToken.None)).Should().BeEmpty();
        (await Calculator().GetManyAsync([Account(_walletId, Usd)], [], CancellationToken.None)).Should().BeEmpty();
        await _repository.DidNotReceiveWithAnyArgs().GetForAccountsOnDatesAsync(default!, default!, default);
    }

    [Fact]
    public async Task Port_TakesAccountsFromTheWalletScope_SkipsUnknownOnes()
    {
        var known = AccountId.New();
        var scope = Substitute.For<IWalletScopeSource>();
        scope.GetWalletsWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new WalletScopeView(_walletId, "Кошелёк", Usd, true, true, false,
                [new AccountScopeView(known, Usd, 40m, 90m, Start, false), new AccountScopeView(AccountId.New(), Usd, 1m, 1m, Start, false)]),
        ]);
        Snapshots();
        BatchDeltas((known, Oct31, 50m));

        var balances = await new AccountClosingBalancesLookup(scope, Calculator())
            .GetClosingBalancesAsync([known, AccountId.New()], [Oct31, Start.AddDays(-1)], CancellationToken.None);

        balances.Should().Equal(
            new AccountClosingBalance(known, Start.AddDays(-1), 0m),
            new AccountClosingBalance(known, Oct31, 90m));
    }
}

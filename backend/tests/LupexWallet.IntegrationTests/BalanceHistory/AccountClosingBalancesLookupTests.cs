using System.Net;
using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.BalanceHistory;

/// <summary>
/// Порт IAccountClosingBalancesLookup на реальной БД (ADR-0017 §8): пакетные остатки на конец дня по парам (счёт, дата)
/// тем же правилом, что GET /wallets/{id}/balance?date= (AccountBalanceOnDateCalculator): до начала учёта — 0, на дату
/// начала учёта — InitialBalance и операции этого дня, дальше — слепок или InitialBalance + дельты; удалённая операция
/// не учитывается; одинаково со слепками и без них; неизвестный счёт пропускается.
/// </summary>
public sealed class AccountClosingBalancesLookupTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = RecordLifecycleTestHelpers.Today;
    private static readonly DateOnly Start = Today.AddDays(-40);

    private sealed record Arranged(Guid WalletA, AccountId AccountA, Guid WalletB, AccountId AccountB, DateOnly[] Dates);

    private async Task<Arranged> ArrangeAsync()
    {
        await AuthenticateAsync();
        var income = await Client.CreateOperationTypeIdAsync("Income");
        var expense = await Client.CreateOperationTypeIdAsync("Expense");

        var walletA = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: Start, name: "A");
        var walletB = await Client.CreateWalletAsync(initialBalanceAmount: 1_000m, accountingStartDate: Start.AddDays(10), name: "B");

        await Client.CreateOperationReturningIdAsync(walletA.Id, income, 20m, Start);
        await Client.CreateOperationReturningIdAsync(walletA.Id, expense, 30m, Start.AddDays(5));
        var deleted = await Client.CreateOperationReturningIdAsync(walletA.Id, income, 500m, Start.AddDays(7));
        (await Client.DeleteAsync($"/api/v1/operations/{deleted}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await Client.CreateOperationReturningIdAsync(walletA.Id, income, 7m, Start.AddDays(20));
        await Client.CreateOperationReturningIdAsync(walletB.Id, expense, 50m, Start.AddDays(15));

        DateOnly[] dates = [Start.AddDays(-1), Start, Start.AddDays(5), Start.AddDays(7), Start.AddDays(10), Start.AddDays(20), Today];
        return new Arranged(walletA.Id, new AccountId(walletA.Accounts[0].Id), walletB.Id, new AccountId(walletB.Accounts[0].Id), dates);
    }

    private async Task<IReadOnlyList<AccountClosingBalance>> LookupAsync(IReadOnlyCollection<AccountId> accounts, IReadOnlyCollection<DateOnly> dates)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAccountClosingBalancesLookup>()
            .GetClosingBalancesAsync(accounts, dates, CancellationToken.None);
    }

    private static Dictionary<(AccountId, DateOnly), decimal> ByPair(IEnumerable<AccountClosingBalance> balances) =>
        balances.ToDictionary(b => (b.AccountId, b.Date), b => b.Balance);

    private static void AssertExpected(Arranged a, Dictionary<(AccountId, DateOnly), decimal> result)
    {
        result.Should().HaveCount(2 * a.Dates.Length, "по записи на счёт и дату, неизвестный счёт пропущен");

        result[(a.AccountA, Start.AddDays(-1))].Should().Be(0m, "до начала учёта — 0");
        result[(a.AccountA, Start)].Should().Be(120m, "на дату начала учёта — InitialBalance и операции этого дня");
        result[(a.AccountA, Start.AddDays(5))].Should().Be(90m);
        result[(a.AccountA, Start.AddDays(7))].Should().Be(90m, "удалённая операция не учитывается");
        result[(a.AccountA, Start.AddDays(10))].Should().Be(90m);
        result[(a.AccountA, Start.AddDays(20))].Should().Be(97m);
        result[(a.AccountA, Today)].Should().Be(97m);

        result[(a.AccountB, Start.AddDays(-1))].Should().Be(0m);
        result[(a.AccountB, Start.AddDays(7))].Should().Be(0m, "у счёта B учёт начинается позже");
        result[(a.AccountB, Start.AddDays(10))].Should().Be(1_000m);
        result[(a.AccountB, Start.AddDays(20))].Should().Be(950m);
        result[(a.AccountB, Today)].Should().Be(950m);
    }

    [Fact]
    public async Task ManyAccountsAndDatesInOneCall_FollowTheBalanceOnDateRule()
    {
        var a = await ArrangeAsync();

        var balances = await LookupAsync([a.AccountA, a.AccountB, AccountId.New()], [.. a.Dates, Start]);

        balances.Select(b => b.Date).Should().BeInAscendingOrder();
        var result = ByPair(balances);
        AssertExpected(a, result);

        foreach (var date in a.Dates)
        {
            result[(a.AccountA, date)].Should().Be(await Client.GetWalletBalanceOnDateAsync(a.WalletA, date), $"A {date}");
            result[(a.AccountB, date)].Should().Be(await Client.GetWalletBalanceOnDateAsync(a.WalletB, date), $"B {date}");
        }
    }

    [Fact]
    public async Task WithoutSnapshots_TheSameFromDeltas()
    {
        var a = await ArrangeAsync();
        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            await connection.ExecuteAsync("DELETE FROM balance_history.balance_snapshots");
        }

        AssertExpected(a, ByPair(await LookupAsync([a.AccountA, a.AccountB], a.Dates)));
    }

    [Fact]
    public async Task EmptyAccountsOrDates_IsEmpty()
    {
        var a = await ArrangeAsync();

        (await LookupAsync([], a.Dates)).Should().BeEmpty();
        (await LookupAsync([a.AccountA], [])).Should().BeEmpty();
    }
}

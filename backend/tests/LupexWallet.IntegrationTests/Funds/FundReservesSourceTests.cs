using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Порт IFundReservesSource на реальной БД (ADR-0017 §7, §8): только активные фонды, oldest-first; цель, остаток до цели
/// (= <c>remaining</c> GET /funds/{id}), связь с кредитом и текущие ненулевые аллокации по счетам — те же, что в фонде.
/// </summary>
public sealed class FundReservesSourceTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task ListsActiveFundsOldestFirst_WithRemainingAndAllocationsAsTheFundShowsThem_ClosedFundIsAbsent()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");
        var creditor = "Банк";
        var loanId = (await Client.CreateLoanAsync(creditor, wallet.CurrencyId, 1000m)).Id;

        var first = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Первый");
        await Client.ReserveFundAsync(first.Id, wallet.Id, 300m);
        (await Client.SpendAsync(first.Id, wallet.Id, expenseTypeId, 200m)).EnsureSuccessStatusCode();

        var closed = await Client.CreateFundAsync(wallet.CurrencyId, 100m, name: "Закрытый");
        await Client.ReserveFundAsync(closed.Id, wallet.Id, 50m);
        (await Client.PostAsync($"/api/v1/funds/{closed.Id}/close", null)).EnsureSuccessStatusCode();

        var second = await Fixture.CreateLegacyLoanFundAsync(Client, wallet.CurrencyId, 400m, loanId, name: "Второй");
        await Client.ReserveFundAsync(second.Id, wallet.Id, 150m);

        using var scope = Fixture.Factory.Services.CreateScope();
        var views = await scope.ServiceProvider.GetRequiredService<IFundReservesSource>()
            .ListActiveFundReservesAsync(CancellationToken.None);

        views.Select(v => v.Name).Should().Equal("Первый", "Второй");
        var accountId = new AccountId(await Client.SingleAccountIdAsync(wallet.Id));

        var firstFund = await Client.GetFundAsync(first.Id);
        var firstView = views[0];
        firstView.FundId.Should().Be(new FundId(first.Id));
        firstView.TargetAmount.Should().Be(500m);
        firstView.RemainingToTarget.Should().Be(300m).And.Be(firstFund.Remaining.Value());
        firstView.LinkedLoanId.Should().BeNull();
        firstView.Positions.Should().ContainSingle().Which.Should().Be(new FundReservePosition(
            firstView.Positions[0].AllocationId, new WalletId(wallet.Id), accountId, new CurrencyId(wallet.CurrencyId), 100m));
        firstFund.Allocations.Single().Amount.Value().Should().Be(100m, "трата 200 высвободила резерв на счёте (B9)");

        var secondView = views[1];
        secondView.LinkedLoanId.Should().Be(loanId);
        secondView.RemainingToTarget.Should().Be(400m);
        secondView.CurrencyId.Should().Be(new CurrencyId(wallet.CurrencyId));
        secondView.Positions.Should().ContainSingle().Which.Amount.Should().Be(150m);
        secondView.CreatedAt.Should().BeAfter(firstView.CreatedAt);
    }

    /// <summary>Codex review of #133: the journal start is read for any fund status (a closed goal too); an unknown id is absent.</summary>
    [Fact]
    public async Task ListReserveJournalStarts_ReturnsAClosedFundToo_UnknownIdIsAbsent()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var closed = await Client.CreateFundAsync(wallet.CurrencyId, 100m, name: "Закрытая цель");
        (await Client.PostAsync($"/api/v1/funds/{closed.Id}/close", null)).EnsureSuccessStatusCode();
        var unknown = FundId.New();

        using var scope = Fixture.Factory.Services.CreateScope();
        var starts = await scope.ServiceProvider.GetRequiredService<IFundReservesSource>()
            .ListReserveJournalStartsAsync([new FundId(closed.Id), unknown], CancellationToken.None);

        starts.Should().ContainKey(new FundId(closed.Id)).WhoseValue.Should().BeNull("a fund created after the migration has a complete journal");
        starts.Should().NotContainKey(unknown);
    }

    [Fact]
    public async Task ListSpendingLinks_ReturnsTheFundOfEachSpending_AlsoOfAClosedFund_OtherOperationsAreAbsent()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Покупки");
        var open = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Открытый");
        var closed = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Закрытый");
        var openSpending = await SpendingOperationIdAsync(open.Id, wallet.Id, expenseTypeId, 30m);
        var closedSpending = await SpendingOperationIdAsync(closed.Id, wallet.Id, expenseTypeId, 40m);
        (await Client.PostAsync($"/api/v1/funds/{closed.Id}/close", null)).EnsureSuccessStatusCode();
        var plain = await Client.CreateOperationReturningIdAsync(wallet.Id, expenseTypeId, 5m, FundsTestHelpers.Today);

        using var scope = Fixture.Factory.Services.CreateScope();
        var source = scope.ServiceProvider.GetRequiredService<IFundReservesSource>();
        var links = await source.ListSpendingLinksAsync(
            [new OperationId(openSpending), new OperationId(closedSpending), new OperationId(plain)], CancellationToken.None);

        links.Should().BeEquivalentTo(new[]
        {
            new FundSpendingLink(new OperationId(openSpending), new FundId(open.Id)),
            new FundSpendingLink(new OperationId(closedSpending), new FundId(closed.Id)),
        });
        (await source.ListSpendingLinksAsync([], CancellationToken.None)).Should().BeEmpty();
    }

    private async Task<Guid> SpendingOperationIdAsync(Guid fundId, Guid walletId, Guid operationTypeId, decimal amount)
    {
        var fund = await (await Client.SpendAsync(fundId, walletId, operationTypeId, amount)).ReadAsync<FundResponse>();
        return fund.Spendings.Single().OperationId;
    }
}

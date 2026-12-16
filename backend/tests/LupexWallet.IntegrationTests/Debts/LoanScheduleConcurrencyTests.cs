using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// ADR-0026 §6 on real PostgreSQL (ReadCommitted, TransactionBehavior): a schedule write locks the loan row, then share-locks
/// the linked operations in ascending id; an edit, a soft delete or a restore of such an operation (wallet advisory lock →
/// row update) and a new payment (loan lock first) run concurrently with it. Every outcome must be one admissible order:
/// either the write saw the other change (409, nothing written) or the other change came after it; never a 500, a lost
/// update, a partial write or a deadlock (each round has a timeout).
/// </summary>
public sealed class LoanScheduleConcurrencyTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DebtsTestHelpers.Today;
    private static readonly TimeSpan RoundTimeout = TimeSpan.FromSeconds(30);

    private HttpClient NewClient() => Fixture.Factory.CreateClient().WithToken(Fixture.Token);

    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId, LoanResponse Loan)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 100_000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        var creditor = await Client.CreateCreditorAsync("Банк");
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(-3), numberOfPayments: 12);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 500m)).ReadAsync<LoanResponse>();
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 500m)).ReadAsync<LoanResponse>();
        return (wallet, expenseTypeId, loan);
    }

    private static async Task<HttpResponseMessage[]> RaceAsync(params Func<Task<HttpResponseMessage>>[] actions)
    {
        var all = Task.WhenAll(actions.Select(a => Task.Run(a)));
        var finished = await Task.WhenAny(all, Task.Delay(RoundTimeout));
        finished.Should().BeSameAs(all, "a deadlock or a hang would never finish the round");
        return await all;
    }

    private static void ShouldBeAdmissible(HttpResponseMessage response, params HttpStatusCode[] allowed) =>
        response.StatusCode.Should().BeOneOf(allowed, response.Content.ReadAsStringAsync().GetAwaiter().GetResult());

    [Fact]
    public async Task AmountChange_vs_LinkedOperationEdit_OneAdmissibleOrder_NoLostUpdate()
    {
        var (wallet, expenseTypeId, loan) = await ArrangeAsync();
        var operationId = loan.Payments[^1].OperationId;

        for (var round = 0; round < 8; round++)
        {
            var state = await Client.GetLoanAsync(loan.Id);
            var newPayment = 400m + round;
            var newAmount = 300m + round;

            var responses = await RaceAsync(
                () => NewClient().ChangeAmountAsync(loan.Id, 4, newAmount, "ThisAndFollowing", revision: state.ScheduleRevision),
                () => NewClient().PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
                {
                    WalletId = wallet.Id, OperationTypeId = expenseTypeId, Amount = newPayment, OperationDate = Today, CurrencyId = wallet.CurrencyId,
                }));

            ShouldBeAdmissible(responses[0], HttpStatusCode.OK, HttpStatusCode.Conflict);
            ShouldBeAdmissible(responses[1], HttpStatusCode.OK);
            var after = await Client.GetLoanAsync(loan.Id);
            after.PaidAmount.Value().Should().Be(500m + newPayment, "the operation edit is never lost");
            var expectedItem = responses[0].StatusCode == HttpStatusCode.OK ? newAmount : state.Schedule[4].Amount.Value();
            after.Schedule.Skip(4).Should().OnlyContain(x => x.Amount.Value() == expectedItem, "all or nothing");
            after.AmountToRepay.Value().Should().Be(after.Schedule.Sum(x => x.Amount.Value()));
        }
    }

    [Fact]
    public async Task AmountChange_vs_LinkedOperationDeleteAndRestore_And_NewPayment_NoDeadlock()
    {
        var (wallet, expenseTypeId, loan) = await ArrangeAsync();
        var operationId = loan.Payments[^1].OperationId;

        for (var round = 0; round < 6; round++)
        {
            var state = await Client.GetLoanAsync(loan.Id);
            var deleted = state.Payments.Single(p => p.OperationId == operationId).IsOperationDeleted;
            var responses = await RaceAsync(
                () => NewClient().ChangeAmountAsync(loan.Id, 6, 450m - round, "ThisAndFollowing", revision: state.ScheduleRevision),
                () => deleted
                    ? NewClient().PostAsync($"/api/v1/operations/{operationId}/restore", null)
                    : NewClient().DeleteAsync($"/api/v1/operations/{operationId}"),
                () => NewClient().PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 10m));

            ShouldBeAdmissible(responses[0], HttpStatusCode.OK, HttpStatusCode.Conflict);
            responses[1].IsSuccessStatusCode.Should().BeTrue(await responses[1].Content.ReadAsStringAsync());
            ShouldBeAdmissible(responses[2], HttpStatusCode.Created);

            var after = await Client.GetLoanAsync(loan.Id);
            after.Payments.Single(p => p.OperationId == operationId).IsOperationDeleted.Should().Be(!deleted);
            after.AmountToRepay.Value().Should().Be(after.Schedule.Sum(x => x.Amount.Value()));
            if (responses[0].StatusCode == HttpStatusCode.OK)
            {
                after.Schedule.Skip(6).Should().OnlyContain(x => x.Amount.Value() == 450m - round);
            }
        }
    }

    [Fact]
    public async Task TwoAmountChanges_WithTheSameRevision_ExactlyOneWins()
    {
        var (_, _, loan) = await ArrangeAsync();

        for (var round = 0; round < 5; round++)
        {
            var state = await Client.GetLoanAsync(loan.Id);
            var responses = await RaceAsync(
                () => NewClient().ChangeAmountAsync(loan.Id, 5, 310m + round, "ThisAndFollowing", revision: state.ScheduleRevision),
                () => NewClient().ChangeAmountAsync(loan.Id, 7, 420m + round, "Single", revision: state.ScheduleRevision));

            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
            responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
            var after = await Client.GetLoanAsync(loan.Id);
            var won = responses[0].StatusCode == HttpStatusCode.OK
                ? after.Schedule.Skip(5).All(x => x.Amount.Value() == 310m + round)
                : after.Schedule[7].Amount.Value() == 420m + round;
            won.Should().BeTrue("the winner's change is stored as a whole");
        }
    }
}

using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Реализация порта <see cref="ILoanScheduleSource"/> на реальной БД (ADR-0017 §6, §8; issue #58, P1.2): все кредиты,
/// включая погашенные и отменённые, полный график, ограниченный суммой кредита, оплаты по фактам операций
/// (удалённая операция не учитывается), просрочка относительно переданного <c>asOf</c>. ADR-0026: у кредита новой модели
/// итог = Σ графика — нет OverLimit/Unscheduled, позиции стабильны при изменении суммы; ограничение — только у legacy.
/// </summary>
public sealed class LoanScheduleSourceTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DebtsTestHelpers.Today;

    private async Task<IReadOnlyList<LoanScheduleView>> ListAsync(DateOnly asOf)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ILoanScheduleSource>().ListLoanSchedulesAsync(asOf, CancellationToken.None);
    }

    private async Task ReplaceScheduleAsync(Guid loanId, params (DateOnly DueDate, decimal Amount)[] items) =>
        await (await Client.PutScheduleAsync(loanId, new { Items = items.Select(x => new { x.DueDate, x.Amount }).ToArray() }))
            .ReadAsync<LoanResponse>();

    [Fact]
    public async Task ListLoanSchedules_AllLoans_LimitedSchedule_UndatedObligation_CancelledAndRepaid()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        var creditor = await Client.CreateCreditorAsync("Банк");

        // Кредит 1000, график 2 × 700, оплачено 700 (+ удалённая оплата 100) → ожидается 300, сверх суммы кредита 400.
        var limited = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m);
        await ReplaceScheduleAsync(limited.Id, (Today.AddMonths(-1), 700m), (Today.AddMonths(1), 700m));
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, limited.Id, 1000m); // legacy record (ADR-0026 §7)
        await (await Client.PayAsync($"/api/v1/loans/{limited.Id}/payments", wallet.Id, expenseTypeId, 700m)).ReadAsync<LoanResponse>();
        var withDeleted = await (await Client.PayAsync($"/api/v1/loans/{limited.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();
        (await Client.DeleteAsync($"/api/v1/operations/{withDeleted.Payments.Last().OperationId}")).EnsureSuccessStatusCode();

        // Кредит 1000, график 700, оплачено 850 → по графику 700, без графика оплачено 150, осталось 150.
        var undated = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m);
        await ReplaceScheduleAsync(undated.Id, (Today.AddMonths(1), 700m));
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, undated.Id, 1000m); // legacy record (ADR-0026 §7)
        await (await Client.PayAsync($"/api/v1/loans/{undated.Id}/payments", wallet.Id, expenseTypeId, 850m)).ReadAsync<LoanResponse>();

        // Погашенный кредит остаётся; отменённый ничего не ожидает, оплата остаётся.
        var repaid = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 200m);
        await ReplaceScheduleAsync(repaid.Id, (Today.AddMonths(-2), 200m));
        await (await Client.PayAsync($"/api/v1/loans/{repaid.Id}/payments", wallet.Id, expenseTypeId, 200m)).ReadAsync<LoanResponse>();

        var cancelled = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 300m);
        await ReplaceScheduleAsync(cancelled.Id, (Today.AddMonths(-1), 150m), (Today.AddMonths(-1), 150m));
        await (await Client.PayAsync($"/api/v1/loans/{cancelled.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();
        await (await Client.PostAsync($"/api/v1/loans/{cancelled.Id}/cancel", null)).ReadAsync<LoanResponse>();

        var views = (await ListAsync(Today)).ToDictionary(x => x.LoanId);

        views.Should().HaveCount(4);

        var l = views[limited.Id];
        l.Status.Should().Be("Active");
        l.CreditorName.Should().Be("Банк");
        l.CountedPaid.Should().Be(700m);
        l.Payments.Should().HaveCount(2);
        l.Payments.Count(p => p.IsCounted).Should().Be(1);
        l.Items.Select(x => x.PayableAmount).Should().Equal(700m, 300m);
        l.Items.Select(x => x.OverLimitAmount).Should().Equal(0m, 400m);
        l.Items.Select(x => x.RemainingAmount).Should().Equal(0m, 300m);
        l.Items.Select(x => x.Status).Should().Equal("Paid", "Expected");
        l.UnscheduledAmount.Should().Be(0m);

        var u = views[undated.Id];
        u.Items.Single().Should().BeEquivalentTo(new { PayableAmount = 700m, PaidAmount = 700m, RemainingAmount = 0m });
        u.UnscheduledAmount.Should().Be(300m);
        u.UnscheduledPaid.Should().Be(150m);
        u.UnscheduledRemaining.Should().Be(150m);
        u.OverpaidAmount.Should().Be(0m);

        views[repaid.Id].Status.Should().Be("Repaid");
        views[repaid.Id].Items.Single().Status.Should().Be("Paid");

        var c = views[cancelled.Id];
        c.Status.Should().Be("Cancelled");
        c.Items.Should().HaveCount(2, "два пункта одной даты не сливаются");
        c.Items.Select(x => x.Position).Should().Equal(1, 2); // new items take positions after the replaced one (ADR-0026 §5)
        c.Items.Select(x => x.PaidAmount).Should().Equal(100m, 0m);
        c.Items.Select(x => x.CancelledAmount).Should().Equal(50m, 150m);
        c.Items.Should().OnlyContain(x => x.RemainingAmount == 0m && !x.IsOverdue);
    }

    [Fact]
    public async Task ListLoanSchedules_OverdueIsRelativeToAsOf()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1_000m);
        var creditor = await Client.CreateCreditorAsync("Банк");
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m);
        var due = Today.AddDays(10);
        await ReplaceScheduleAsync(loan.Id, (due, 100m));

        var onDue = (await ListAsync(due)).Single().Items.Single();
        onDue.IsOverdue.Should().BeFalse();
        onDue.Status.Should().Be("Expected");

        var after = (await ListAsync(due.AddDays(1))).Single().Items.Single();
        after.IsOverdue.Should().BeTrue();
        after.Status.Should().Be("Overdue");
        after.OriginalStatus.Should().Be("Overdue");
    }

    /// <summary>
    /// ADR-0026 (issue #121): 12 × 500, 4 paid, «this and following» from the 5th → 300. The port gives Σ = 4400, remaining
    /// 2400, no over-limit and no undated part; the positions are the same as before the change.
    /// </summary>
    [Fact]
    public async Task ListLoanSchedules_NewModel_AfterBulkAmountChange_ConsistentTotals_StablePositions()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        var creditor = await Client.CreateCreditorAsync("Банк");
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(-3), numberOfPayments: 12);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        foreach (var _ in Enumerable.Range(0, 4))
        {
            await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 500m)).ReadAsync<LoanResponse>();
        }

        var before = (await ListAsync(Today)).Single();
        await (await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing")).ReadAsync<LoanResponse>();
        var view = (await ListAsync(Today)).Single();

        view.AmountToRepay.Should().Be(4400m);
        view.Items.Select(x => (x.Position, x.DueDate)).Should().Equal(before.Items.Select(x => (x.Position, x.DueDate)));
        view.Items.Select(x => x.Amount).Should().Equal([500m, 500m, 500m, 500m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m]);
        view.Items.Should().OnlyContain(x => x.OverLimitAmount == 0m && x.PayableAmount == x.Amount);
        view.Items.Sum(x => x.RemainingAmount).Should().Be(2400m);
        (view.UnscheduledAmount, view.UnscheduledRemaining, view.OverpaidAmount).Should().Be((0m, 0m, 0m));
    }
}

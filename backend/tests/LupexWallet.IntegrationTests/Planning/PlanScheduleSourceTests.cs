using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Planning.Api;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// Issue #58, P1.1 (ADR-0017 §8): реализация порта <see cref="IPlanScheduleSource"/> на реальной БД — все планы и статусы,
/// отменённая часть и переплата, перенос между месяцами, просрочка относительно переданного asOf и старая просрочка
/// без нижней границы. Планы и исполнения создаются через API (исполнение — реальная операция).
/// </summary>
public sealed class PlanScheduleSourceTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<Guid> CreatePlanAsync(Guid operationTypeId, Guid currencyId, DateOnly date, string amount, Guid? walletId = null)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = operationTypeId,
            Amount = amount,
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = date,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!.Id;
    }

    private static string OccurrenceUrl(Guid planId, DateOnly date, string action) =>
        $"/api/v1/planned-transactions/{planId}/occurrences/{date:yyyy-MM-dd}/{action}";

    private async Task ExecuteAsync(Guid planId, DateOnly date, string amount)
    {
        var response = await Client.PostAsJsonAsync(OccurrenceUrl(planId, date, "execute"), new { Amount = amount });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private async Task FinishAsync(Guid planId) =>
        (await Client.PostAsync($"/api/v1/planned-transactions/{planId}/finish", null)).EnsureSuccessStatusCode();

    private async Task<T> WithSourceAsync<T>(Func<IPlanScheduleSource, Task<T>> read)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<IPlanScheduleSource>());
    }

    private static void IdentityHolds(IEnumerable<PlanScheduleItem> items)
    {
        foreach (var item in items)
        {
            (item.PlannedAmount + item.OverpaidAmount).Should().Be(item.ExecutedAmount + item.ExpectedAmount + item.CancelledAmount);
        }
    }

    [Fact]
    public async Task ListSchedule_AllPlansAndStatuses_WithCancelledAndOverpaidParts()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, accountingStartDate: Today.AddYears(-1));
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var currency = wallet.CurrencyId;

        var partial = await CreatePlanAsync(expenseType, currency, Today.AddDays(-3), "100", wallet.Id);
        await ExecuteAsync(partial, Today.AddDays(-3), "40");

        var finished = await CreatePlanAsync(expenseType, currency, Today.AddDays(-2), "100", wallet.Id);
        await ExecuteAsync(finished, Today.AddDays(-2), "40");
        await FinishAsync(finished);

        var finishedUnexecuted = await CreatePlanAsync(expenseType, currency, Today.AddDays(-4), "70");
        await FinishAsync(finishedUnexecuted);

        var overpaid = await CreatePlanAsync(expenseType, currency, Today.AddDays(-1), "100", wallet.Id);
        await ExecuteAsync(overpaid, Today.AddDays(-1), "120");

        var skipped = await CreatePlanAsync(incomeType, currency, Today.AddDays(2), "50");
        (await Client.PostAsync(OccurrenceUrl(skipped, Today.AddDays(2), "skip"), null)).EnsureSuccessStatusCode();

        var moved = await CreatePlanAsync(incomeType, currency, Today.AddDays(5), "80");
        (await Client.PostAsJsonAsync(OccurrenceUrl(moved, Today.AddDays(5), "move"), new { Date = Today.AddDays(50) }))
            .EnsureSuccessStatusCode();

        var items = await WithSourceAsync(s => s.ListScheduleAsync(Today.AddDays(-30), Today.AddDays(30), Today, CancellationToken.None));

        items.Select(i => i.PlannedTransactionId.Value).Should().Equal(partial, finished, overpaid, skipped);
        IdentityHolds(items);

        var p = items[0];
        (p.OccurrenceStatus, p.PlannedAmount, p.ExecutedAmount, p.ExpectedAmount, p.CancelledAmount, p.IsOverdue)
            .Should().Be((PlanScheduleOccurrenceStatus.PartiallyExecuted, 100m, 40m, 60m, 0m, true));
        p.Executions.Should().ContainSingle().Which.Should().Match<PlanScheduleExecution>(e => e.Amount == 40m && e.IsCounted);
        (p.Direction, p.CurrencyId, p.WalletId, p.OperationTypeId).Should().Be(
            (PlanScheduleDirection.Expense, new CurrencyId(currency), new WalletId(wallet.Id), new OperationTypeId(expenseType)));

        var f = items[1];
        (f.PlanStatus, f.PlannedAmount, f.ExecutedAmount, f.ExpectedAmount, f.CancelledAmount, f.IsOverdue)
            .Should().Be((PlanScheduleStatus.Finished, 100m, 40m, 0m, 60m, false));

        var o = items[2];
        (o.OccurrenceStatus, o.ExecutedAmount, o.ExpectedAmount, o.OverpaidAmount).Should().Be(
            (PlanScheduleOccurrenceStatus.Executed, 120m, 0m, 20m));

        var s = items[3];
        (s.OccurrenceStatus, s.Direction, s.CancelledAmount, s.ExpectedAmount).Should().Be(
            (PlanScheduleOccurrenceStatus.Skipped, PlanScheduleDirection.Income, 50m, 0m));

        // asOf is passed in, not read from the clock: before the partial occurrence it is not overdue yet.
        var earlier = await WithSourceAsync(src => src.ListScheduleAsync(Today.AddDays(-30), Today.AddDays(30), Today.AddDays(-5), CancellationToken.None));
        earlier.Single(i => i.PlannedTransactionId.Value == partial).IsOverdue.Should().BeFalse();

        // A move to another month keeps the key (plan, original date) and brings the occurrence to the target range.
        var later = await WithSourceAsync(src => src.ListScheduleAsync(Today.AddDays(31), Today.AddDays(60), Today, CancellationToken.None));
        later.Should().ContainSingle().Which.Should().Match<PlanScheduleItem>(i =>
            i.PlannedTransactionId.Value == moved && i.OccurrenceDate == Today.AddDays(5)
            && i.EffectiveDate == Today.AddDays(50) && i.IsMoved && i.ExpectedAmount == 80m);
    }

    [Fact]
    public async Task ListOutstandingBefore_ReturnsOldExpectedOccurrencesOfActivePlansOnly()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, accountingStartDate: Today.AddYears(-1));
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Связь");
        var currency = wallet.CurrencyId;

        var old = await CreatePlanAsync(expenseType, currency, Today.AddDays(-400), "50");
        var oldFinished = await CreatePlanAsync(expenseType, currency, Today.AddDays(-450), "30");
        await FinishAsync(oldFinished);
        var recent = await CreatePlanAsync(expenseType, currency, Today.AddDays(-3), "20");

        var before = Today.AddDays(-366);
        var items = await WithSourceAsync(s => s.ListOutstandingBeforeAsync(before, Today, CancellationToken.None));

        items.Should().ContainSingle().Which.Should().Match<PlanScheduleItem>(i =>
            i.PlannedTransactionId.Value == old && i.EffectiveDate == Today.AddDays(-400)
            && i.ExpectedAmount == 50m && i.IsOverdue && i.PlanStatus == PlanScheduleStatus.Active);
        items.Should().NotContain(i => i.PlannedTransactionId.Value == recent || i.PlannedTransactionId.Value == oldFinished);
    }

    // ---- Ревью #58, R2: связи «операция → наступление» по операциям ----

    [Fact]
    public async Task ListExecutionLinks_ReturnsCountedExecutionsOfTheGivenOperations()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, accountingStartDate: Today.AddYears(-1));
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var plan = await CreatePlanAsync(expenseType, wallet.CurrencyId, Today.AddDays(-40), "100", wallet.Id);
        var other = await CreatePlanAsync(expenseType, wallet.CurrencyId, Today.AddDays(30), "50", wallet.Id);
        await ExecuteAsync(plan, Today.AddDays(-40), "100");
        // Досрочное исполнение будущего наступления — операцией сегодняшнего дня.
        (await Client.PostAsJsonAsync(OccurrenceUrl(other, Today.AddDays(30), "execute"), new { Amount = "50", OperationDate = Today }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        using var scope = Fixture.Factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<LupexWallet.Operations.Application.IOperationFactsLookup>();
        var executions = await WithSourceAsync(source => source.ListScheduleAsync(Today.AddDays(-60), Today.AddDays(60), Today, CancellationToken.None));
        var operationIds = executions.SelectMany(i => i.Executions.Select(e => e.OperationId)).ToList();
        operationIds.Should().HaveCount(2);
        var facts = await lookup.GetByIdsAsync(operationIds, CancellationToken.None);

        var links = await WithSourceAsync(source => source.ListExecutionLinksAsync(facts, CancellationToken.None));

        links.Should().BeEquivalentTo(
        [
            new PlanExecutionLink(facts.Single(f => f.Amount == 100m).OperationId, new PlannedTransactionId(plan), Today.AddDays(-40)),
            new PlanExecutionLink(facts.Single(f => f.Amount == 50m).OperationId, new PlannedTransactionId(other), Today.AddDays(30)),
        ]);
        (await WithSourceAsync(source => source.ListExecutionLinksAsync(facts.Where(f => f.Amount == 50m).ToList(), CancellationToken.None)))
            .Should().ContainSingle().Which.PlannedTransactionId.Should().Be(new PlannedTransactionId(other));
        (await WithSourceAsync(source => source.ListExecutionLinksAsync([], CancellationToken.None))).Should().BeEmpty();

        // Удалённая операция не засчитывается и связью не считается.
        var deletedFact = facts.Single(f => f.Amount == 50m) with { IsDeleted = true };
        (await WithSourceAsync(source => source.ListExecutionLinksAsync([deletedFact], CancellationToken.None))).Should().BeEmpty();
    }
}

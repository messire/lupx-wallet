using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Planning.Api;
using Xunit;
using MoneyResponse = LupexWallet.IntegrationTests.Infrastructure.MoneyResponse;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// Release blocker #96 (ADR-0020 §2, §4; ADR-0022): исполнение наступления плана, связанного с фондом (FundId), — один
/// атомарный сценарий: одна операция расхода, трата фонда (spent ↑) и освобождение его резерва на счетах, которых коснулась
/// операция, по существующим правилам Funds (как POST /funds/{id}/spendings). Свободные деньги не уменьшаются дважды.
/// Частичное исполнение, добирание с другого счёта, другая валюта, удаление/восстановление/правка операции, повтор,
/// конкуренция и откат; несвязанный план и план, подтверждённый как график кредита, — как раньше.
/// </summary>
public sealed class FundLinkedExecutionApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record Problem(string Type, string Title, int Status, string? Detail);
    private sealed record Reservation(Guid WalletId, Guid CurrencyId, MoneyResponse Balance, MoneyResponse Reserved, MoneyResponse Free);

    private sealed record Setup(WalletResponse Wallet, Guid ExpenseTypeId, FundResponse Fund);

    /// <summary>Wallet 1 000, fund target 1 000 with a reserve of 400 on the wallet's only account.</summary>
    private async Task<Setup> ArrangeAsync(decimal target = 1000m, decimal reserve = 400m)
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, accountingStartDate: Today.AddYears(-1), name: "Карта");
        var expense = await Client.CreateOperationTypeIdAsync("Expense", "Отпуск — оплата");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, target, name: "Отпуск");
        if (reserve > 0m)
        {
            await Client.ReserveFundAsync(fund.Id, wallet.Id, reserve);
        }

        return new Setup(wallet, expense, fund);
    }

    private async Task<PlannedTransactionResponse> CreatePlanAsync(
        Guid typeId, Guid currencyId, Guid walletId, decimal amount, Guid? fundId, DateOnly? start = null)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start ?? Today,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var plan = (await response.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!;
        if (fundId is { } id)
        {
            var link = await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{plan.Id}/fund-link", new { FundId = id });
            link.StatusCode.Should().Be(HttpStatusCode.OK, await link.Content.ReadAsStringAsync());
        }

        return plan;
    }

    private Task<HttpResponseMessage> ExecuteAsync(Guid planId, decimal? amount = null, object[]? parts = null, string? manualRate = null) =>
        Client.PostAsJsonAsync($"/api/v1/planned-transactions/{planId}/occurrences/{Today:yyyy-MM-dd}/execute", new
        {
            Amount = amount?.ToString(CultureInfo.InvariantCulture),
            Parts = parts,
            ManualRate = manualRate,
        });

    private async Task<PlannedOccurrenceExecutionResultResponse> ExecuteOkAsync(Guid planId, decimal? amount = null)
    {
        var response = await ExecuteAsync(planId, amount);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PlannedOccurrenceExecutionResultResponse>())!;
    }

    private async Task<PlannedOccurrenceResponse> OccurrenceAsync(Guid planId)
    {
        var list = (await Client.GetFromJsonAsync<PlannedOccurrenceListResponse>(
            $"/api/v1/planned-occurrences?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&plannedTransactionId={planId}"))!;
        return list.Data.Single();
    }

    private async Task<Reservation> ReservationAsync(Guid walletId) =>
        (await Client.GetFromJsonAsync<Reservation>($"/api/v1/funds/wallet-reservations/{walletId}"))!;

    private async Task<decimal> BalanceAsync(Guid walletId) =>
        (await Client.GetFromJsonAsync<WalletResponse>($"/api/v1/wallets/{walletId}"))!.CurrentBalance.Value();

    /// <summary>Live (not deleted) expense operations of the wallet.</summary>
    private async Task<List<Guid>> LiveOperationIdsAsync(Guid walletId)
    {
        using var page = JsonDocument.Parse(await Client.GetStringAsync($"/api/v1/operations?walletId={walletId}&limit=100"));
        return page.RootElement.GetProperty("data").EnumerateArray()
            .Where(o => o.GetProperty("kind").GetString() == "Expense")
            .Select(o => o.GetProperty("id").GetGuid())
            .ToList();
    }

    private static decimal AllocationOn(FundResponse fund, Guid accountId) =>
        fund.Allocations.SingleOrDefault(a => a.AccountId == accountId)?.Amount.Value() ?? 0m;

    private static async Task<Problem> ProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Problem>())!;

    // ---- Оракул issue #96 ----

    [Fact]
    public async Task Executing_a_fund_linked_occurrence_is_one_operation_that_releases_the_reserve_and_counts_as_spent()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);
        (await ReservationAsync(s.Wallet.Id)).Free.Value().Should().Be(600m, "1 000 − резерв 400");

        var result = await ExecuteOkAsync(plan.Id);

        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().Equal([result.OperationId], "одна операция, не две");
        (await BalanceAsync(s.Wallet.Id)).Should().Be(600m, "cash −400");
        var fund = await Client.GetFundAsync(s.Fund.Id);
        fund.Reserved.Value().Should().Be(0m, "reserved −400 освобождено на счёте платежа");
        fund.Spent.Value().Should().Be(400m, "spent +400");
        fund.Spendings.Should().ContainSingle().Which.OperationId.Should().Be(result.OperationId);
        var reservation = await ReservationAsync(s.Wallet.Id);
        reservation.Reserved.Value().Should().Be(0m);
        reservation.Free.Value().Should().Be(600m, "free не уменьшается дважды: 600 до и после");
        result.Occurrence.Status.Should().Be("Executed");
        result.Occurrence.Executions.Should().ContainSingle().Which.OperationId.Should().Be(result.OperationId);
        (await OccurrenceAsync(plan.Id)).Status.Should().Be("Executed");
    }

    [Fact]
    public async Task Partial_execution_then_the_rest_releases_by_each_part_and_keeps_fund_and_plan_in_step()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);

        var first = await ExecuteOkAsync(plan.Id, 150m);
        first.Occurrence.Status.Should().Be("PartiallyExecuted");
        first.Occurrence.ExpectedAmount.Amount.Should().Be("250");
        var afterFirst = await Client.GetFundAsync(s.Fund.Id);
        (afterFirst.Reserved.Value(), afterFirst.Spent.Value()).Should().Be((250m, 150m));

        var second = await ExecuteOkAsync(plan.Id);
        second.Occurrence.Status.Should().Be("Executed");
        var fund = await Client.GetFundAsync(s.Fund.Id);
        (fund.Reserved.Value(), fund.Spent.Value()).Should().Be((0m, 400m));
        fund.Spendings.Select(x => x.OperationId).Should().BeEquivalentTo([first.OperationId, second.OperationId]);
        (await BalanceAsync(s.Wallet.Id)).Should().Be(600m);
        (await ReservationAsync(s.Wallet.Id)).Free.Value().Should().Be(600m);

        var again = await ExecuteAsync(plan.Id, 1m);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict, "повтор исполненного наступления");
        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Delete_restore_and_edit_of_the_operation_keep_fund_and_plan_consistent()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);
        var result = await ExecuteOkAsync(plan.Id);

        (await Client.DeleteAsync($"/api/v1/operations/{result.OperationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deleted = await Client.GetFundAsync(s.Fund.Id);
        (deleted.Reserved.Value(), deleted.Spent.Value()).Should().Be((400m, 0m), "резерв возвращается, трата не считается");
        (await OccurrenceAsync(plan.Id)).Status.Should().Be("Expected");
        (await BalanceAsync(s.Wallet.Id)).Should().Be(1000m);
        (await ReservationAsync(s.Wallet.Id)).Free.Value().Should().Be(600m);

        (await Client.PostAsync($"/api/v1/operations/{result.OperationId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await Client.GetFundAsync(s.Fund.Id);
        (restored.Reserved.Value(), restored.Spent.Value()).Should().Be((0m, 400m));
        (await OccurrenceAsync(plan.Id)).Status.Should().Be("Executed");

        var patch = await Client.PatchAsJsonAsync($"/api/v1/operations/{result.OperationId}", new
        {
            WalletId = s.Wallet.Id,
            OperationTypeId = s.ExpenseTypeId,
            CurrencyId = s.Wallet.CurrencyId,
            Amount = 300m,
            OperationDate = Today,
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var edited = await Client.GetFundAsync(s.Fund.Id);
        edited.Spent.Value().Should().Be(300m, "spent следует текущей сумме операции");
        var occurrence = await OccurrenceAsync(plan.Id);
        occurrence.Status.Should().Be("PartiallyExecuted");
        occurrence.ExecutedAmount.Amount.Should().Be("300", "план и фонд видят одну и ту же операцию");
        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Concurrent_executions_of_the_occurrence_create_one_operation_and_release_once()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ExecuteAsync(plan.Id)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Where(r => r.StatusCode != HttpStatusCode.Created).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);
        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().ContainSingle();
        var fund = await Client.GetFundAsync(s.Fund.Id);
        (fund.Reserved.Value(), fund.Spent.Value()).Should().Be((0m, 400m));
        fund.Spendings.Should().ContainSingle();
        (await BalanceAsync(s.Wallet.Id)).Should().Be(600m);
    }

    [Fact]
    public async Task A_payment_above_the_fund_remaining_is_rejected_by_Funds_and_rolls_everything_back()
    {
        var s = await ArrangeAsync(target: 300m, reserve: 300m);
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);

        var response = await ExecuteAsync(plan.Id);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemAsync(response)).Type.Should().Be("https://lupexwallet/errors/fund-conflict");
        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().BeEmpty("операция откатывается вместе с исполнением");
        (await BalanceAsync(s.Wallet.Id)).Should().Be(1000m);
        var fund = await Client.GetFundAsync(s.Fund.Id);
        (fund.Reserved.Value(), fund.Spent.Value()).Should().Be((300m, 0m));
        (await OccurrenceAsync(plan.Id)).Status.Should().Be("Expected");

        var within = await ExecuteOkAsync(plan.Id, 300m);
        within.Occurrence.Status.Should().Be("PartiallyExecuted");
        (await Client.GetFundAsync(s.Fund.Id)).Spent.Value().Should().Be(300m);
    }

    [Fact]
    public async Task A_plan_linked_to_a_closed_fund_is_not_executed_silently_as_a_plain_expense()
    {
        var s = await ArrangeAsync(reserve: 0m);
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);
        (await Client.PostAsync($"/api/v1/funds/{s.Fund.Id}/close", null)).IsSuccessStatusCode.Should().BeTrue();

        var response = await ExecuteAsync(plan.Id);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemAsync(response)).Type.Should().Be("https://lupexwallet/errors/fund-conflict");
        (await LiveOperationIdsAsync(s.Wallet.Id)).Should().BeEmpty();

        (await Client.DeleteAsync($"/api/v1/planned-transactions/{plan.Id}/fund-link")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ExecuteOkAsync(plan.Id)).Occurrence.Status.Should().Be("Executed", "без связи — обычный расход, как раньше");
    }

    [Fact]
    public async Task An_unlinked_plan_still_records_a_plain_expense_and_leaves_the_fund_alone()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, fundId: null);

        var result = await ExecuteOkAsync(plan.Id);

        result.Occurrence.Status.Should().Be("Executed");
        (await BalanceAsync(s.Wallet.Id)).Should().Be(600m);
        var fund = await Client.GetFundAsync(s.Fund.Id);
        (fund.Reserved.Value(), fund.Spent.Value()).Should().Be((400m, 0m));
        fund.Spendings.Should().BeEmpty();
        (await ReservationAsync(s.Wallet.Id)).Free.Value().Should().Be(200m, "обычный расход уменьшает свободные деньги");
    }

    // ---- Валюта и добирание с других счетов (ADR-0012 М7, М8; ADR-0013 §5) ----

    [Fact]
    public async Task A_spilled_payment_releases_the_reserve_on_every_account_it_touched()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 200m));
        var eur = wallet.Account(world.Eur).Id;
        var usd = wallet.Account(world.Usd).Id;
        var fund = await Client.CreateFundAsync(world.Eur, 500m, name: "Ремонт");
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = eur, Amount = "40" })).EnsureSuccessStatusCode();
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = usd, Amount = "100" })).EnsureSuccessStatusCode();
        var plan = await CreatePlanAsync(world.ExpenseTypeId, world.Eur, wallet.Id, 150m, fund.Id);

        var result = await ExecuteOkAsync(plan.Id);

        var operation = await Client.GetFromJsonAsync<McOperation>($"/api/v1/operations/{result.OperationId}");
        var spilled = operation!.Parts.Single(p => p.AccountId == usd);
        var eurShare = 150m - spilled.CoveredAmount.Value;
        var usdShare = -spilled.Amount.Value;
        var after = await Client.GetFundAsync(fund.Id);
        usdShare.Should().BePositive("the expense spilled over the USD account");
        AllocationOn(after, eur).Should().Be(Math.Max(0m, 40m - eurShare));
        AllocationOn(after, usd).Should().Be(Math.Max(0m, 100m - usdShare));
        after.Spent.Value().Should().Be(150m);
        after.Spendings.Should().ContainSingle().Which.OperationId.Should().Be(result.OperationId);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);

        (await Client.DeleteAsync($"/api/v1/operations/{result.OperationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var back = await Client.GetFundAsync(fund.Id);
        AllocationOn(back, eur).Should().Be(40m);
        AllocationOn(back, usd).Should().Be(100m);
    }

    [Fact]
    public async Task A_payment_in_another_currency_counts_in_the_fund_currency_by_the_current_or_the_manual_rate()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        // The first wallet is the primary one: the rates of the world are quoted to EUR (MultiCurrencyWorld).
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 0m), (world.Usd, 500m));
        var usd = wallet.Account(world.Usd).Id;
        var fund = await Client.CreateFundAsync(world.Eur, 1000m, name: "Машина");
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = usd, Amount = "100" })).EnsureSuccessStatusCode();
        var plan = await CreatePlanAsync(world.ExpenseTypeId, world.Usd, wallet.Id, 50m, fund.Id);

        var current = await ExecuteOkAsync(plan.Id, 30m);
        var afterCurrent = await Client.GetFundAsync(fund.Id);
        afterCurrent.Spent.Value().Should().Be(24m, "30 USD × 0.8 (текущий курс USD→EUR)");
        AllocationOn(afterCurrent, usd).Should().Be(70m, "освобождено 30 USD в валюте счёта");

        var manual = await ExecuteAsync(plan.Id, 20m, manualRate: "0.5");
        manual.StatusCode.Should().Be(HttpStatusCode.Created, await manual.Content.ReadAsStringAsync());
        var afterManual = await Client.GetFundAsync(fund.Id);
        afterManual.Spent.Value().Should().Be(34m, "24 + 20 USD × ручной 0.5");
        AllocationOn(afterManual, usd).Should().Be(50m);
        afterManual.Spendings.Should().HaveCount(2);
        current.OperationId.Should().NotBeEmpty();
        (await OccurrenceAsync(plan.Id)).Status.Should().Be("Executed");
    }

    [Fact]
    public async Task Fund_link_is_shown_on_the_occurrence()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.Wallet.CurrencyId, s.Wallet.Id, 400m, s.Fund.Id);

        using var list = JsonDocument.Parse(await Client.GetStringAsync(
            $"/api/v1/planned-occurrences?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&plannedTransactionId={plan.Id}"));

        list.RootElement.GetProperty("data")[0].GetProperty("fundId").GetGuid().Should().Be(s.Fund.Id);
    }
}

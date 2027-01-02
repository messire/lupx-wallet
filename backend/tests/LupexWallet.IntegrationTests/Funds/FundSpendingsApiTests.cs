using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Audit;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Spendings towards a fund's target end-to-end (POST /funds/{id}/spendings; ADR-0010 §4, B9, B13–B15 — the former debt
/// repayments): a real expense created atomically, remaining = target − counted spendings, the fund's reserve on the paying
/// wallet is released and comes back when the expense is soft-deleted, a restored expense counts again, the delete rule.
/// </summary>
public sealed class FundSpendingsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record Problem(string Type, string Title, int Status, string? Detail);
    private sealed record OperationProbe(Guid Id, Guid? OperationTypeId, MoneyResponse Amount, bool IsDeleted);
    private sealed record OperationProbePage(List<OperationProbe> Data);

    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId)> ArrangeAsync(decimal balance = 1000m)
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: balance);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение долга");
        return (wallet, expenseTypeId);
    }

    [Fact]
    public async Task Create_WithCreditorAndStartDate_ReturnsNewShape()
    {
        var (wallet, _) = await ArrangeAsync();
        var start = FundsTestHelpers.Today.AddMonths(-2);

        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m, name: "Долг Ивану", creditorName: "  Иван ", startDate: start);

        fund.CreditorName.Should().Be("Иван");
        // #125: the start date is read-only — the business date of the creation, the request value is ignored.
        fund.StartDate.Should().NotBeNull().And.NotBe(start);
        fund.Spent.Value().Should().Be(0m);
        fund.Remaining.Value().Should().Be(500m);
        fund.ToReserve.Value().Should().Be(500m);
        fund.IsReached.Should().BeFalse();
        fund.HasSpendings.Should().BeFalse();
        fund.Spendings.Should().BeEmpty();
        fund.Progress.Should().Be("0");

        var updated = await (await Client.PatchAsJsonAsync($"/api/v1/funds/{fund.Id}", new
        {
            Name = "Долг Ивану", TargetAmount = "600", CurrencyId = wallet.CurrencyId, CreditorName = (string?)null, StartDate = (DateOnly?)null,
        })).ReadAsync<FundResponse>();
        updated.CreditorName.Should().BeNull("PATCH passes all fields in full");
        updated.StartDate.Should().Be(fund.StartDate, "#125: PATCH keeps the stored start date (read-only)");
        updated.TargetAmount.Value().Should().Be(600m);
    }

    [Fact]
    public async Task Spending_PartialThenFull_CreatesExpenseOperations_ChangesWalletBalance_AndReachesTheTarget()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync(balance: 1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m, creditorName: "Иван");

        var partialResponse = await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 200m);
        partialResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var partial = await partialResponse.ReadAsync<FundResponse>();
        partial.Spent.Value().Should().Be(200m);
        partial.Remaining.Value().Should().Be(300m);
        partial.IsReached.Should().BeFalse();
        partial.HasSpendings.Should().BeTrue();
        var spending = partial.Spendings.Should().ContainSingle().Subject;
        spending.IsCounted.Should().BeTrue();
        spending.WalletId.Should().Be(wallet.Id);
        spending.SpendingDate.Should().Be(FundsTestHelpers.Today);

        var operation = await (await Client.GetAsync($"/api/v1/operations/{spending.OperationId}")).ReadAsync<OperationProbe>();
        operation.OperationTypeId.Should().Be(expenseTypeId);
        operation.Amount.Value().Should().Be(200m);

        var overspend = await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 300.01m);
        overspend.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await overspend.Content.ReadFromJsonAsync<Problem>())!.Type.Should().Be("https://lupexwallet/errors/fund-conflict");

        var full = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 300m)).ReadAsync<FundResponse>();
        full.IsReached.Should().BeTrue();
        full.Remaining.Value().Should().Be(0m);
        full.Progress.Should().Be("1");
        full.Status.Should().Be("Active", "a reached fund is closed manually (open question 2, variant A)");
        full.Spendings.Should().HaveCount(2);

        var walletAfter = await (await Client.GetAsync($"/api/v1/wallets/{wallet.Id}")).ReadAsync<WalletResponse>();
        walletAfter.CurrentBalance.Value().Should().Be(500m, "both spendings are real expenses of the wallet");

        (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 1m)).StatusCode
            .Should().Be(HttpStatusCode.Conflict, "nothing is left to the target");
    }

    [Fact]
    public async Task Spending_ReleasesTheFundsReserveOnThePayingWallet_SoftDeleteRestoresIt_RestoreReleasesAgain()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync(balance: 1000m);
        var other = await Client.CreateWalletAsync(initialBalanceAmount: 1000m, name: "Другой", currencyId: wallet.CurrencyId);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m);
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 300m);
        await Client.ReserveFundAsync(fund.Id, other.Id, 100m);

        var afterSpending = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 200m)).ReadAsync<FundResponse>();

        afterSpending.Reserved.Value().Should().Be(200m, "300 − 200 on the paying wallet, 100 on the other one untouched");
        afterSpending.Allocations.Single(a => a.WalletId == wallet.Id).Amount.Value().Should().Be(100m);
        afterSpending.Allocations.Single(a => a.WalletId == other.Id).Amount.Value().Should().Be(100m);
        afterSpending.Spent.Value().Should().Be(200m);
        afterSpending.Remaining.Value().Should().Be(300m);
        afterSpending.ToReserve.Value().Should().Be(100m, "remaining 300 − reserved 200");
        afterSpending.Progress.Should().Be("0.8", "(spent 200 + reserved 200) / 500");
        var operationId = afterSpending.Spendings.Single().OperationId;

        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await Client.GetFundAsync(fund.Id);
        afterDelete.Spent.Value().Should().Be(0m, "a soft-deleted expense stops counting");
        afterDelete.Remaining.Value().Should().Be(500m);
        afterDelete.Spendings.Single().IsCounted.Should().BeFalse();
        afterDelete.Allocations.Single(a => a.WalletId == wallet.Id).Amount.Value().Should().Be(300m, "the released reserve comes back");

        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).EnsureSuccessStatusCode();
        var afterRestore = await Client.GetFundAsync(fund.Id);
        afterRestore.Spent.Value().Should().Be(200m, "a restored expense counts again");
        afterRestore.Spendings.Single().IsCounted.Should().BeTrue();
        afterRestore.Allocations.Single(a => a.WalletId == wallet.Id).Amount.Value().Should().Be(100m, "the restore releases the reserve again");
    }

    [Fact]
    public async Task Restore_OfAnEditedSpending_ReleasesTheOperationsCurrentAmount_NotTheRecordedOne()
    {
        // Review of stage 1: spending 150 edited to 100, deleted and restored — the restore releases 100 (what `spent`
        // counts), not the 150 recorded at linking.
        var (wallet, expenseTypeId) = await ArrangeAsync(balance: 1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m);
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 300m);
        var afterSpending = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 150m)).ReadAsync<FundResponse>();
        afterSpending.Allocations.Single().Amount.Value().Should().Be(150m);
        var operationId = afterSpending.Spendings.Single().OperationId;

        (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = wallet.Id,
            OperationTypeId = expenseTypeId,
            Amount = 100m,
            OperationDate = FundsTestHelpers.Today,
            AdjustmentMode = (string?)null,
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        var afterEdit = await Client.GetFundAsync(fund.Id);
        afterEdit.Spent.Value().Should().Be(100m, "spent follows the operation as it is now");
        var reservedAfterEdit = afterEdit.Allocations.Single().Amount.Value();

        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await Client.GetFundAsync(fund.Id);
        var reservedAfterDelete = afterDelete.Allocations.Single().Amount.Value();

        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).EnsureSuccessStatusCode();
        var afterRestore = await Client.GetFundAsync(fund.Id);
        afterRestore.Spent.Value().Should().Be(100m);
        afterRestore.Allocations.Single().Amount.Value()
            .Should().Be(reservedAfterDelete - 100m, "the restore releases the operation's current amount (100), not the recorded 150");
        // #159 (ADR-0032 §4 «редактирование отменяет старое распределение и применяет новое атомарно»): before it, an edit kept
        // the reserve released by the recorded 150.
        reservedAfterEdit.Should().Be(200m, "the edit replaces the release of 150 by the release of the current 100");
    }

    /// <summary>
    /// Review S7, R2 (issue #46 §4): a linked expense whose type is changed to an income or a delta adjustment stops
    /// being an expense — it is handled like a deleted one (the released reserve comes back); changed back to an expense —
    /// like a restored one (it releases again). A restore of a transaction that is not an expense releases nothing.
    /// </summary>
    [Theory]
    [InlineData("Income")]
    [InlineData("DeltaAdjustment")]
    public async Task Spending_TypeChangedToNonExpense_GivesTheReserveBack_ChangedBack_ReleasesAgain(string behavior)
    {
        var (wallet, expenseTypeId) = await ArrangeAsync(balance: 1000m);
        var otherTypeId = await Client.CreateOperationTypeIdAsync(behavior, $"Не расход {behavior}");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m);
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 300m);
        var afterSpending = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 200m)).ReadAsync<FundResponse>();
        afterSpending.Allocations.Single().Amount.Value().Should().Be(100m);
        var operationId = afterSpending.Spendings.Single().OperationId;

        async Task PatchTypeAsync(Guid typeId) =>
            (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
            {
                WalletId = wallet.Id,
                OperationTypeId = typeId,
                Amount = 200m,
                OperationDate = FundsTestHelpers.Today,
                AdjustmentMode = behavior == "DeltaAdjustment" && typeId == otherTypeId ? "Delta" : (string?)null,
                CurrencyId = wallet.CurrencyId,
            })).StatusCode.Should().Be(HttpStatusCode.OK);

        await PatchTypeAsync(otherTypeId);
        var afterChange = await Client.GetFundAsync(fund.Id);
        afterChange.Spent.Value().Should().Be(0m, "not an expense — not counted");
        afterChange.Spendings.Single().IsCounted.Should().BeFalse();
        afterChange.Allocations.Single().Amount.Value().Should().Be(300m, "the reserve comes back as on deletion");

        // Deleted and restored while not an expense: nothing is released (and nothing more comes back).
        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).EnsureSuccessStatusCode();
        (await Client.GetFundAsync(fund.Id)).Allocations.Single().Amount.Value().Should().Be(300m);

        await PatchTypeAsync(expenseTypeId);
        var afterBack = await Client.GetFundAsync(fund.Id);
        afterBack.Spent.Value().Should().Be(200m);
        afterBack.Spendings.Single().IsCounted.Should().BeTrue();
        afterBack.Allocations.Single().Amount.Value().Should().Be(100m, "an expense again — released as on restore");
    }

    /// <summary>
    /// Stage 2 (ADR-0012 М8): the spending follows its operation. Moved to another wallet in that wallet's currency
    /// (explicit currencyId — issue #46 Р3 removed the "single account" fallback), the operation still counts,
    /// converted at the current rate — without a rate it adds nothing. Moved back to the fund currency explicitly (an
    /// account of it is created in that wallet, К1; no spill — it goes negative), it counts in full again.
    /// </summary>
    [Fact]
    public async Task Spending_MovedToAnotherWalletAndCurrency_StaysCounted_AndIsShownInTheOperationsCurrency()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync(balance: 1000m);
        var otherCurrency = await Client.CreateCurrencyAsync("ZSQ", "Другая");
        var otherWallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m, currencyId: otherCurrency.Id, name: "Другой");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 500m);
        var created = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 120m)).ReadAsync<FundResponse>();
        var operationId = created.Spendings.Single().OperationId;
        created.Spendings.Single().Amount.CurrencyId.Should().Be(wallet.CurrencyId);

        (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = otherWallet.Id,
            OperationTypeId = expenseTypeId,
            Amount = 120m,
            OperationDate = FundsTestHelpers.Today,
            CurrencyId = otherCurrency.Id,
            AdjustmentMode = (string?)null,
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var moved = await Client.GetFundAsync(fund.Id);
        var spending = moved.Spendings.Single();
        spending.IsCounted.Should().BeTrue("ADR-0012 М8: an expense in another currency still counts towards the fund");
        spending.WalletId.Should().Be(otherWallet.Id);
        spending.Amount.CurrencyId.Should().Be(otherCurrency.Id, "the amount is labelled with the operation's currency, not the fund's");
        spending.ConvertedAmount.Should().BeNull("there is no rate between the two test currencies");
        moved.Spent.Value().Should().Be(0m, "without a rate the spending adds nothing to spent");

        (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = otherWallet.Id,
            OperationTypeId = expenseTypeId,
            Amount = 120m,
            OperationDate = FundsTestHelpers.Today,
            CurrencyId = wallet.CurrencyId,
            Parts = Array.Empty<object>(), // no spill: the other account has no rate to the fund currency (М6, М7)
            AdjustmentMode = (string?)null,
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var back = await Client.GetFundAsync(fund.Id);
        back.Spendings.Single().Amount.CurrencyId.Should().Be(wallet.CurrencyId);
        back.Spendings.Single().WalletId.Should().Be(otherWallet.Id);
        back.Spent.Value().Should().Be(120m);
    }

    [Fact]
    public async Task Spending_FromWalletWithoutReserve_IsAllowed()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync();
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 100m);

        var result = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 40m)).ReadAsync<FundResponse>();

        result.Spent.Value().Should().Be(40m);
        result.Reserved.Value().Should().Be(0m);
    }

    [Fact]
    public async Task Spending_Validation_ClosedIs409_NonExpenseTypeMissingFieldsAndNoRateAre400_UnknownFundIs404()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync();
        var otherCurrency = await Client.CreateCurrencyAsync("ZSP", "Другая");
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income", "Доход");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 100m);

        var noRate = await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/spendings", new
        {
            WalletId = wallet.Id, OperationTypeId = expenseTypeId, Amount = "10", CurrencyId = otherCurrency.Id, SpendingDate = FundsTestHelpers.Today,
        });
        noRate.StatusCode.Should().Be(HttpStatusCode.BadRequest, "ADR-0012 М8: no current rate and no manual rate");
        (await noRate.Content.ReadAsStringAsync()).Should().Contain("rate-required");
        (await Client.SpendAsync(fund.Id, wallet.Id, incomeTypeId, 10m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 0m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 10m, FundsTestHelpers.Today.AddDays(1))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/spendings", new { WalletId = wallet.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.SpendAsync(Guid.NewGuid(), wallet.Id, expenseTypeId, 10m)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await Client.PostAsync($"/api/v1/funds/{fund.Id}/close", null)).EnsureSuccessStatusCode();
        (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 10m)).StatusCode.Should().Be(HttpStatusCode.Conflict, "the fund is closed");

        var operations = await (await Client.GetAsync($"/api/v1/operations?walletId={wallet.Id}")).ReadAsync<OperationProbePage>();
        operations.Data.Should().BeEmpty("rejected spendings must not leave an expense behind");
    }

    [Fact]
    public async Task Delete_FundWithSpending_IsConflict_EvenIfTheOperationIsDeleted_CloseWorks()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync();
        var empty = await Client.CreateFundAsync(wallet.CurrencyId, 50m);
        (await Client.DeleteAsync($"/api/v1/funds/{empty.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var withSpending = await Client.CreateFundAsync(wallet.CurrencyId, 50m);
        var spent = await (await Client.SpendAsync(withSpending.Id, wallet.Id, expenseTypeId, 10m)).ReadAsync<FundResponse>();
        (await Client.DeleteAsync($"/api/v1/operations/{spent.Spendings.Single().OperationId}")).EnsureSuccessStatusCode();

        (await Client.DeleteAsync($"/api/v1/funds/{withSpending.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var closed = await (await Client.PostAsync($"/api/v1/funds/{withSpending.Id}/close", null)).ReadAsync<FundResponse>();
        closed.Status.Should().Be("Closed");
        closed.HasSpendings.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateCurrency_AfterSpending_IsConflict()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync();
        var otherCurrency = await Client.CreateCurrencyAsync("ZSC", "Другая");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 50m);
        (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 10m)).EnsureSuccessStatusCode();

        (await Client.PatchAsJsonAsync($"/api/v1/funds/{fund.Id}", new { Name = "Долг", TargetAmount = "50", CurrencyId = otherCurrency.Id }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Audit_RecordsTheSpendingInTheFundRecord()
    {
        var (wallet, expenseTypeId) = await ArrangeAsync();
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 100m, creditorName: "Иван");
        var spent = await (await Client.SpendAsync(fund.Id, wallet.Id, expenseTypeId, 30m)).ReadAsync<FundResponse>();

        var entries = await (await Client.GetAsync($"/api/v1/audit-entries?entityType=Fund&entityId={fund.Id}&limit=50")).ReadAsync<AuditEntryPageResponse>();
        entries.Data.Select(e => e.Action).Should().BeEquivalentTo(["Created", "SpendingRecorded"]);
        var entry = entries.Data.Single(e => e.Action == "SpendingRecorded");
        entry.Changes.Should().Contain(c => c.Field == "Spending.OperationId" && c.NewValue == spent.Spendings.Single().OperationId.ToString());
        entry.Changes.Should().Contain(c => c.Field == "Spending.Amount" && c.NewValue == "30");
    }
}

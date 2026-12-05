using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Review v0.4.0 through the HTTP API, for spendings of a fund (the former debt repayments, ADR-0010 B13): R3 — restoring
/// a spending of a fund whose target is already covered by another spending takes no reserve; R8 — deleting a spending
/// gives no reserve back to an archived wallet.
/// </summary>
public sealed class LinkedReserveReviewFixesApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<Guid> SpendOkAsync(Guid fundId, Guid walletId, Guid typeId, decimal amount)
    {
        var fund = await (await Client.SpendAsync(fundId, walletId, typeId, amount)).ReadAsync<FundResponse>();
        return fund.Spendings.Single(s => s.IsCounted).OperationId; // the other ones are deleted here
    }

    [Fact]
    public async Task RestoreSpending_TargetAlreadyCoveredByAnotherSpending_ReleasesNoReserve()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, name: "Основной");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 100m, creditorName: "Иван");
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");

        var first = await SpendOkAsync(fund.Id, wallet.Id, typeId, 100m);
        (await Client.DeleteAsync($"/api/v1/operations/{first}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await Client.ReserveFundAsync(fund.Id, wallet.Id, 100m);
        await SpendOkAsync(fund.Id, wallet.Id, typeId, 100m);
        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(0m, "the second spending released the reserve");

        // Money set aside again, e.g. before raising the target.
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 50m);

        (await Client.PostAsync($"/api/v1/operations/{first}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await Client.GetFundAsync(fund.Id);
        after.Reserved.Value().Should().Be(50m, "the target needed nothing more before the restore: no reserve is taken for it");
        after.IsReached.Should().BeTrue();
        after.Remaining.Value().Should().Be(0m);
        after.Spent.Value().Should().Be(200m, "both spendings count again");
    }

    [Fact]
    public async Task DeleteSpending_FromArchivedWallet_GivesNoReserveBack()
    {
        await AuthenticateAsync();
        await Client.CreateWalletAsync(0m, name: "Основной");
        var wallet = await Client.CreateWalletAsync(500m, name: "Накопления");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 200m);
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 200m);

        var spending = await SpendOkAsync(fund.Id, wallet.Id, typeId, 200m);
        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(0m);
        var archived = await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/archive", null);
        archived.StatusCode.Should().Be(HttpStatusCode.OK, await archived.Content.ReadAsStringAsync());

        (await Client.DeleteAsync($"/api/v1/operations/{spending}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(0m, "an archived wallet never holds a reserve (ADR-0010 §4)");
    }

    [Fact]
    public async Task RestoreLoanPayment_OfAnEditedPayment_IsWorthTheOperationsCurrentAmount()
    {
        // Issue #46, Р6 (ADR-0010 §3: an edited amount is picked up as is): loan 100 paid with 100, the expense edited to
        // 200, deleted and restored. The restore is worth 200 against the 100 the loan still needed, so half of each
        // account's part is released (100) — before, the loan used the amount recorded at linking (100) and released 200.
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, name: "Основной");
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "На кредит", linkedLoanId: loan.Id);
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж");
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 300m);

        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, typeId, 100m)).ReadAsync<LoanResponse>();
        var operationId = paid.Payments.Single().OperationId;
        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(200m);

        (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = wallet.Id,
            OperationTypeId = typeId,
            Amount = 200m,
            OperationDate = FundsTestHelpers.Today,
            AdjustmentMode = (string?)null,
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        var edited = await (await Client.GetAsync($"/api/v1/loans/{loan.Id}")).ReadAsync<LoanResponse>();
        edited.Payments.Single().Amount.Value().Should().Be(200m, "the payment amount is read from the transaction (Р5)");

        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(300m, "the 100 released by the payment comes back");

        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Client.GetFundAsync(fund.Id)).Reserved.Value().Should().Be(200m, "200 × (100 still needed / 200 worth) = 100 released");
    }
}

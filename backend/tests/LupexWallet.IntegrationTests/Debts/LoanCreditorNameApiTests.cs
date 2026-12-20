using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Issue #140 (ADR-0026 §11): the creditor is a name stored in the loan — a new name needs no extra step, suggestions are unique
/// names of all saved loans (cancelled included) without duplicates by case and edge spaces, renaming one loan leaves the others,
/// the filter, the debts summary and the upcoming payments show the name; empty and longer than 200 characters → 400; the old
/// dictionary API is gone.
/// </summary>
public sealed class LoanCreditorNameApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record CreditorNames(List<string> Data);

    private Task<HttpResponseMessage> PostLoanAsync(string? creditorName, Guid currencyId) =>
        Client.PostAsJsonAsync("/api/v1/loans", new
        {
            CreditorName = creditorName, Name = "Кредит", CurrencyId = currencyId, MonthlyPaymentAmount = 100m,
            FirstPaymentDate = DebtsTestHelpers.Today.AddDays(5), NumberOfPayments = 1,
        });

    private async Task<List<string>> NamesAsync() =>
        (await (await Client.GetAsync("/api/v1/loans/creditor-names")).ReadAsync<CreditorNames>()).Data;

    [Fact]
    public async Task NewName_IsSuggestedOnce_ReusedByAnotherLoan_AndRenamedInOneLoanOnly()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var currency = wallet.CurrencyId;
        (await NamesAsync()).Should().BeEmpty();

        var first = await (await PostLoanAsync("  Новый Банк ", currency)).ReadAsync<LoanResponse>();
        first.CreditorName.Should().Be("Новый Банк", "a new name is saved without any extra step, trimmed");
        var second = await (await PostLoanAsync("новый банк", currency)).ReadAsync<LoanResponse>();
        var cancelled = await (await PostLoanAsync("Магазин", currency)).ReadAsync<LoanResponse>();
        (await Client.PostAsync($"/api/v1/loans/{cancelled.Id}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await NamesAsync()).Should().HaveCount(2, "one name per case-insensitive value; a cancelled loan's name is suggested too")
            .And.Contain("Магазин").And.ContainSingle(x => x.Equals("новый банк", StringComparison.OrdinalIgnoreCase));

        var renamed = await (await Client.PatchAsJsonAsync($"/api/v1/loans/{second.Id}", new { CreditorName = "Другой банк", Name = "Кредит" }))
            .ReadAsync<LoanResponse>();
        renamed.CreditorName.Should().Be("Другой банк");
        (await Client.GetLoanAsync(first.Id)).CreditorName.Should().Be("Новый Банк", "renaming one loan never touches another");
        (await NamesAsync()).Should().BeEquivalentTo(["Другой банк", "Магазин", "Новый Банк"]);

        var filtered = await (await Client.GetAsync("/api/v1/loans?creditorName=%D0%BD%D0%BE%D0%B2%D1%8B%D0%B9%20%D0%B1%D0%B0%D0%BD%D0%BA")).ReadAsync<LoanPage>();
        filtered.Data.Select(x => x.Id).Should().Equal(first.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_WithoutCreditorName_Is400(string? creditorName)
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 0m);
        (await PostLoanAsync(creditorName, wallet.CurrencyId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreditorName_Of201Characters_Is400_OnCreateAndUpdate_200IsAccepted()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 0m);
        (await PostLoanAsync(new string('Б', 201), wallet.CurrencyId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var loan = await (await PostLoanAsync(new string('Б', 200), wallet.CurrencyId)).ReadAsync<LoanResponse>();

        (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}", new { CreditorName = new string('Б', 201), Name = "Кредит" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}", new { CreditorName = " ", Name = "Кредит" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.GetLoanAsync(loan.Id)).CreditorName.Should().HaveLength(200);
    }

    [Fact]
    public async Task Reports_ShowTheStoredCreditorName_AndTheDictionaryApiIsGone()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 0m);
        await PostLoanAsync("Банк Ромашка", wallet.CurrencyId);

        var summary = await (await Client.GetAsync("/api/v1/reporting/debts-summary")).ReadAsync<JsonElement>();
        var loan = summary.GetProperty("loans").EnumerateArray().Single();
        loan.GetProperty("creditorName").GetString().Should().Be("Банк Ромашка");
        loan.TryGetProperty("creditorId", out _).Should().BeFalse();

        var upcoming = await (await Client.GetAsync("/api/v1/reporting/upcoming-payments")).ReadAsync<JsonElement>();
        upcoming.GetProperty("items").EnumerateArray().Single().GetProperty("creditorName").GetString().Should().Be("Банк Ромашка");

        (await Client.GetAsync("/api/v1/creditors")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.PostAsJsonAsync("/api/v1/creditors", new { Name = "x" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

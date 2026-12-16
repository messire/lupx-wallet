using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Audit;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Review of issue #121 through the API: an overflow of Σ schedule is a 400 on PATCH amount, its preview and PUT schedule
/// (R1, never a 500); a total decimal cannot hold exactly is a 400 on create (R2, no silent rounding); an unchanged amount
/// writes nothing (R-121-3); a removed position is never reused (N4); the audit names the positions (N5).
/// </summary>
public sealed class LoanScheduleExactTotalApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Max = "79228162514264337593543950335";
    private const string TooPrecise = "7.922816251426433759354395033";
    private static readonly DateOnly Today = DebtsTestHelpers.Today;

    private async Task<(WalletResponse Wallet, CreditorResponse Creditor)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m);
        var creditor = await Client.CreateCreditorAsync("Банк");
        return (wallet, creditor);
    }

    [Theory]
    [InlineData("Single")]
    [InlineData("ThisAndFollowing")]
    public async Task AmountChange_AndItsPreview_Overflow_400_NothingWritten(string scope)
    {
        var (wallet, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(1), numberOfPayments: 12);

        var preview = await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/0/amount/preview", new { Amount = Max, Scope = scope });
        preview.StatusCode.Should().Be(HttpStatusCode.BadRequest, await preview.Content.ReadAsStringAsync());

        var patch = await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/0/amount", new
        {
            Amount = Max, Scope = scope, ExpectedRevision = loan.ScheduleRevision, AcceptLegacyReconciliation = false,
        });
        patch.StatusCode.Should().Be(HttpStatusCode.BadRequest, await patch.Content.ReadAsStringAsync());

        (await Client.GetLoanAsync(loan.Id)).ScheduleRevision.Should().Be(loan.ScheduleRevision);
    }

    [Fact]
    public async Task ReplaceSchedule_AndItsPreview_Overflow_400()
    {
        var (wallet, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(1), numberOfPayments: 2);
        var items = new[] { new { DueDate = Today.AddMonths(1), Amount = Max }, new { DueDate = Today.AddMonths(2), Amount = Max } };

        var preview = await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/preview", new { Items = items });
        preview.StatusCode.Should().Be(HttpStatusCode.BadRequest, await preview.Content.ReadAsStringAsync());

        var put = await Client.PutScheduleAsync(loan.Id, new { Items = items });
        put.StatusCode.Should().Be(HttpStatusCode.BadRequest, await put.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Create_TooPreciseMonthlyPayment_400_NoRoundedTotal()
    {
        var (wallet, creditor) = await ArrangeAsync();

        var response = await Client.PostAsJsonAsync("/api/v1/loans", new
        {
            CreditorId = creditor.Id, Name = "Кредит", CurrencyId = wallet.CurrencyId, MonthlyPaymentAmount = TooPrecise,
            FirstPaymentDate = Today.AddMonths(1), NumberOfPayments = 12,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SameAmount_WritesNothing_RemovedPosition_NeverReused_AuditNamesPositions()
    {
        var (wallet, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(1), numberOfPayments: 3);

        var preview = await (await Client.PostAsJsonAsync(
            $"/api/v1/loans/{loan.Id}/schedule/1/amount/preview", new { Amount = "100", Scope = "ThisAndFollowing" }))
            .ReadAsync<System.Text.Json.JsonElement>();
        preview.GetProperty("affectedCount").GetInt32().Should().Be(0);
        (await Client.ChangeAmountAsync(loan.Id, 1, 100m)).StatusCode.Should().Be(HttpStatusCode.OK);

        var d = loan.Schedule;
        (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = new object[] { new { Position = 0, d[0].DueDate, Amount = 100m }, new { Position = 1, d[1].DueDate, Amount = 100m } },
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = new object[]
            {
                new { Position = 0, d[0].DueDate, Amount = 100m }, new { Position = 1, d[1].DueDate, Amount = 100m },
                new { d[2].DueDate, Amount = 150m },
            },
        })).ReadAsync<LoanResponse>();
        after.Schedule.Select(x => x.Position).Should().Equal(0, 1, 3);

        var audit = (await Client.GetFromJsonAsync<AuditEntryPageResponse>($"/api/v1/audit-entries?entityType=Loan&entityId={loan.Id}&limit=50"))!.Data;
        audit.Count(e => e.Action == "ScheduleChanged").Should().Be(2, "the unchanged amount wrote no entry");
        audit.Where(e => e.Action == "ScheduleChanged").SelectMany(e => e.Changes).Where(c => c.Field == "Schedule")
            .Should().Contain(c => c.NewValue!.Contains("#3 ", StringComparison.Ordinal));
    }
}

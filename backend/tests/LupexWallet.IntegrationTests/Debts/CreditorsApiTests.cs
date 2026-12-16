using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Creditor dictionary (ADR-0010 §3, B15): used by loans only since debts were merged into funds (B13). A creditor still
/// referenced by a legacy row of debts.debts (kept until the owner approves dropping it) is "in use" too.
/// </summary>
public sealed class CreditorsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Creditor_CreateRenameList_DeleteUnused_ConflictWhenUsedByLoan_DeactivatedNotUsableForNewLoan()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var used = await Client.CreateCreditorAsync("Иван");
        var unused = await Client.CreateCreditorAsync("Лишний");

        var renamed = await (await Client.PatchAsJsonAsync($"/api/v1/creditors/{used.Id}", new { Name = "Пётр" })).ReadAsync<CreditorResponse>();
        renamed.Name.Should().Be("Пётр");

        await Client.CreateLoanAsync(used.Id, wallet.CurrencyId, 10m);

        (await Client.DeleteAsync($"/api/v1/creditors/{unused.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.DeleteAsync($"/api/v1/creditors/{used.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var deactivated = await (await Client.PostAsync($"/api/v1/creditors/{used.Id}/deactivate", null)).ReadAsync<CreditorResponse>();
        deactivated.IsActive.Should().BeFalse();

        var active = await (await Client.GetAsync("/api/v1/creditors")).ReadAsync<CreditorPage>();
        active.Data.Should().BeEmpty();
        var all = await (await Client.GetAsync("/api/v1/creditors?includeInactive=true")).ReadAsync<CreditorPage>();
        all.Data.Should().ContainSingle(c => c.Id == used.Id);

        var newLoan = await Client.PostAsJsonAsync("/api/v1/loans", new
        {
            CreditorId = used.Id, Name = "Ещё", CurrencyId = wallet.CurrencyId, MonthlyPaymentAmount = 5m, FirstPaymentDate = DebtsTestHelpers.Today, NumberOfPayments = 1,
        });
        newLoan.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Creditor_ReferencedByLegacyDebtRow_IsInUse_NotA500()
    {
        await AuthenticateAsync();
        var currency = await Client.CreateCurrencyAsync("USD");
        var creditor = await Client.CreateCreditorAsync("Старый долг");

        await using (var connection = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO debts.debts (id, creditor_id, name, currency_id, original_amount, start_date, cancelled_at, created_at, updated_at) " +
                "VALUES (@id, @creditor, 'Долг', @currency, 10, DATE '2026-01-01', NULL, now(), now())";
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("creditor", creditor.Id);
            command.Parameters.AddWithValue("currency", currency.Id);
            await command.ExecuteNonQueryAsync();
        }

        (await Client.DeleteAsync($"/api/v1/creditors/{creditor.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("GET", "/api/v1/debts")]
    [InlineData("GET", "/api/v1/debts/summary")]
    [InlineData("POST", "/api/v1/debts")]
    public async Task DebtsEndpoints_AreRemoved(string method, string url)
    {
        await AuthenticateAsync();

        var response = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url) { Content = JsonContent.Create(new { }) });

        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }
}

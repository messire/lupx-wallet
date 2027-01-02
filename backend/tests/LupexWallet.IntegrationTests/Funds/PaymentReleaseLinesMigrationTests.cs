using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.Funds.Infrastructure.Persistence.Migrations;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Migration PaymentReleaseLines (ADR-0032 §4; issue #159, contract I10; #174 clarification 4) on PostgreSQL. The replacement of
/// the key and the fill of the old lines change existing data, so Up/Down/Up is checked on the pre-#159 data: an active line, a
/// zero (cancelled) line and a partly restored one (the old R8 limit) keep their rows and amounts and get source_account_id =
/// account_id, source_amount = amount, rate_kind 'Same' (the totals per currency unchanged); a line without an account stops Up
/// before any write; Down refuses before any write (listing the ids) on a line of a general position — NULL account compared
/// with IS DISTINCT FROM, never skipped — on a line released through a rate and on two paying accounts of one position (U2).
/// A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class PaymentReleaseLinesMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Previous = "20270102043715_ReservePositions";

    private const string OldLines =
        "SELECT fund_id, operation_id, allocation_id, wallet_id, account_id, amount FROM funds.fund_linked_releases ORDER BY amount, operation_id";

    private const string NewColumns =
        "SELECT operation_id, source_account_id = account_id, source_amount = amount, rate IS NULL, rate_kind, rate_date IS NULL FROM funds.fund_linked_releases ORDER BY amount, operation_id";

    private async Task MigrateFundsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FundsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> RowsAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount)
                .Select(i => reader.IsDBNull(i) ? "null" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    private static async Task<bool> SourceColumnExistsAsync(NpgsqlConnection connection) =>
        await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'funds' AND table_name = 'fund_linked_releases' AND column_name = 'source_account_id'") == 1;

    private static async Task<bool> FactsTableExistsAsync(NpgsqlConnection connection) =>
        await connection.CountAsync(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'funds' AND table_name = 'payment_release_facts'") == 1;

    private async Task<Guid> SpendAsync(Guid fundId, Guid walletId, Guid typeId, decimal amount)
    {
        var response = await Client.SpendAsync(fundId, walletId, typeId, amount);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        await using var connection = await Fixture.OpenConnectionAsync();
        return Guid.Parse((await RowsAsync(connection,
            "SELECT operation_id FROM funds.fund_spendings WHERE fund_id = @f ORDER BY created_at DESC LIMIT 1", ("f", fundId))).Single());
    }

    [Fact]
    public async Task Up_Down_Up_keeps_active_zero_and_partly_restored_lines_and_fills_them_as_same_currency_lines_of_their_account()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var expense = await Client.CreateOperationTypeIdAsync("Expense");
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 10000m, name: "Отпуск");
        await (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = wallet.Accounts.Single().Id, Amount = "600" }))
            .EnsureSuccessWithBodyAsync();
        var active = await SpendAsync(fund.Id, wallet.Id, expense, 100m);
        var cancelled = await SpendAsync(fund.Id, wallet.Id, expense, 50m);
        var partial = await SpendAsync(fund.Id, wallet.Id, expense, 80m);
        (await Client.DeleteAsync($"/api/v1/operations/{cancelled}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        List<string> before, totalsBefore;
        try
        {
            (await SourceColumnExistsAsync(connection)).Should().BeFalse("Down drops the new columns");
            (await FactsTableExistsAsync(connection)).Should().BeFalse("Down drops funds.payment_release_facts");
            // The old R8 limit left part of a deleted payment released: 30 of 80 (v0.21.0 data).
            await ExecAsync(connection, "UPDATE funds.fund_linked_releases SET amount = 30 WHERE operation_id = @o", ("o", partial));
            before = await RowsAsync(connection, OldLines);
            totalsBefore = await RowsAsync(connection, PaymentReleaseLines.TotalsReportSql);
            (await RowsAsync(connection, PaymentReleaseLines.ProblemsReportSql)).Should().BeEmpty();
        }
        finally
        {
            await MigrateFundsAsync();
        }

        before.Select(r => r.Split('|')[^1]).Should().Equal("0", "30", "100");
        (await RowsAsync(connection, OldLines)).Should().Equal(before, "no row and no amount changes");
        (await RowsAsync(connection, PaymentReleaseLines.TotalsReportSql)).Should().Equal(totalsBefore);
        (await RowsAsync(connection, NewColumns)).Should().Equal(
            $"{cancelled}|True|True|True|Same|True",
            $"{partial}|True|True|True|Same|True",
            $"{active}|True|True|True|Same|True");
        (await RowsAsync(connection, PaymentReleaseLines.DownProblemsReportSql)).Should().BeEmpty();
        (await FactsTableExistsAsync(connection)).Should().BeTrue();
        (await connection.CountAsync("SELECT count(*) FROM funds.payment_release_facts"))
            .Should().Be(0, "created empty: the existing lines keep the former repeat rule until the payment is processed again");

        // Down and Up again: the same rows (zero and partly restored included).
        await MigrateFundsAsync(Previous);
        try
        {
            (await RowsAsync(connection, OldLines)).Should().Equal(before);
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await RowsAsync(connection, OldLines)).Should().Equal(before);
        (await RowsAsync(connection, PaymentReleaseLines.TotalsReportSql)).Should().Equal(totalsBefore);

        // The partly restored payment is still live: its deletion after the migration restores exactly the 30 it keeps released.
        const string nominal = "SELECT amount::numeric(20,2) FROM funds.fund_allocations WHERE fund_id = @f";
        var reservedBefore = decimal.Parse((await RowsAsync(connection, nominal, ("f", fund.Id))).Single(), CultureInfo.InvariantCulture);
        (await Client.DeleteAsync($"/api/v1/operations/{partial}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        decimal.Parse((await RowsAsync(connection, nominal, ("f", fund.Id))).Single(), CultureInfo.InvariantCulture).Should().Be(reservedBefore + 30m);
    }

    [Fact]
    public async Task Up_stops_before_any_write_on_a_line_without_an_account_and_lists_it()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var expense = await Client.CreateOperationTypeIdAsync("Expense");
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 10000m, name: "Отпуск");
        await (await Client.PostAsJsonAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = wallet.Accounts.Single().Id, Amount = "600" }))
            .EnsureSuccessWithBodyAsync();
        var operation = await SpendAsync(fund.Id, wallet.Id, expense, 100m);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        try
        {
            await ExecAsync(connection, "UPDATE funds.fund_linked_releases SET account_id = NULL WHERE operation_id = @o", ("o", operation));

            var act = () => MigrateFundsAsync();
            (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText
                .Should().Contain("without an account").And.Contain(operation.ToString());
            (await SourceColumnExistsAsync(connection)).Should().BeFalse("nothing was written");
        }
        finally
        {
            await ExecAsync(connection, "DELETE FROM funds.fund_linked_releases WHERE operation_id = @o", ("o", operation));
            await MigrateFundsAsync();
        }
    }

    [Fact]
    public async Task Down_refuses_before_any_write_on_a_general_line_a_rate_and_two_paying_accounts_of_one_position_U2()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 100m));
        var usdAccount = wallet.Account(world.Usd).Id;
        var fund = (await Client.CreateFundAsync(world.Eur, 100000m, name: "Отпуск")).Id;
        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ReserveFundCommand(fund, null, 300m, wallet.Id, world.Eur));
        }

        var response = await Client.PostAsJsonAsync($"/api/v1/funds/{fund}/spendings", new
        {
            WalletId = wallet.Id,
            OperationTypeId = world.ExpenseTypeId,
            Amount = "300",
            SpendingDate = MultiCurrencyWorld.Today,
            CurrencyId = world.Eur,
            Parts = new[] { MultiCurrencyWorld.Part(usdAccount, 220m, 200m) },
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        await using var connection = await Fixture.OpenConnectionAsync();
        var lines = await RowsAsync(connection,
            "SELECT allocation_id, source_account_id, account_id, rate_kind, amount FROM funds.fund_linked_releases ORDER BY rate_kind");
        lines.Should().HaveCount(2).And.OnlyContain(l => l.Split('|', StringSplitOptions.None)[2] == "null", "both lines of the general position");

        var problems = await RowsAsync(connection, PaymentReleaseLines.DownProblemsReportSql);
        problems.Select(p => p.Split('|')[0]).Distinct().Should().BeEquivalentTo(
            "several paying accounts of one position", "released through a rate", "paid by another account than the position's");
        problems.Count(p => p.StartsWith("paid by another account", StringComparison.Ordinal))
            .Should().Be(2, "a NULL account never passes the comparison (IS DISTINCT FROM)");

        var down = () => MigrateFundsAsync(Previous);
        (await down.Should().ThrowAsync<PostgresException>()).Which.MessageText
            .Should().Contain("cannot be reverted").And.Contain(fund.ToString());
        (await SourceColumnExistsAsync(connection)).Should().BeTrue("nothing was written");
        (await RowsAsync(connection,
            "SELECT allocation_id, source_account_id, account_id, rate_kind, amount FROM funds.fund_linked_releases ORDER BY rate_kind"))
            .Should().Equal(lines);
    }

    [Fact]
    public async Task Down_refuses_a_same_currency_line_of_a_general_position_the_null_account_is_not_skipped()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var expense = await Client.CreateOperationTypeIdAsync("Expense");
        var fund = (await Client.CreateFundAsync(wallet.DisplayCurrencyId, 10000m, name: "Отпуск")).Id;
        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new ReserveFundCommand(fund, null, 300m, wallet.Id, wallet.DisplayCurrencyId));
        }

        await SpendAsync(fund, wallet.Id, expense, 100m);
        await using var connection = await Fixture.OpenConnectionAsync();
        (await RowsAsync(connection, "SELECT rate_kind, account_id FROM funds.fund_linked_releases")).Should().Equal("Same|null");

        (await RowsAsync(connection, PaymentReleaseLines.DownProblemsReportSql))
            .Should().ContainSingle().Which.Should().StartWith("paid by another account than the position's|");
        var down = () => MigrateFundsAsync(Previous);
        await down.Should().ThrowAsync<PostgresException>();
        (await SourceColumnExistsAsync(connection)).Should().BeTrue("nothing was written");
    }
}

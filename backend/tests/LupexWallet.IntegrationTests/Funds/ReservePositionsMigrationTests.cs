using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.Funds.Infrastructure.Persistence.Migrations;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Migration ReservePositions (ADR-0032 §2, §5; issue #157) on PostgreSQL. The pre-#157 state is produced by the API (reserves,
/// a release to zero, a fund spending with its linked release), then the Funds schema is rolled back to
/// DropFundDeadlineTargetDateCheck (v0.20.0 … v0.21.0) and migrated again. Cases: positions kept with their amount, currency
/// and account (a legacy id kept, a missing one filled), the journal and the linked release bound to the position, the totals
/// per currency unchanged, the deletion of the old spending restoring exactly the released reserve; a journal line without a
/// position stops the migration before any write; uniqueness of general positions (also concurrent) and the refused Down once
/// one exists; a zero position with history and a linked release unchanged through Down and Up; the refused Down (before any
/// write, with the id) on an addressed position in another currency than its account; a general position through the
/// aggregate and EF. A test always leaves the database migrated to the latest version
/// and without general positions.
/// </summary>
public sealed class ReservePositionsMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Previous = "20261223004605_DropFundDeadlineTargetDateCheck";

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

    private static async Task<bool> ColumnExistsAsync(NpgsqlConnection connection, string table, string column) =>
        await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'funds' AND table_name = @t AND column_name = @c",
            ("t", table), ("c", column)) == 1;

    private async Task<(Guid Account, Guid Currency)> AddAccountAsync(Guid walletId, decimal balance)
    {
        var code = "R" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var currency = await Client.CreateCurrencyAsync(code, "Тест");
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/wallets/{walletId}/accounts",
            new { CurrencyCode = code, InitialBalanceAmount = balance.ToString(CultureInfo.InvariantCulture) });
        await response.EnsureSuccessWithBodyAsync();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), currency.Id);
    }

    private async Task PostAsync(string url, object body) => await (await Client.PostAsJsonAsync(url, body)).EnsureSuccessWithBodyAsync();

    [Fact]
    public async Task Up_keeps_positions_addressed_and_binds_the_journal_and_the_linked_releases_without_revaluation()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var main = wallet.Accounts.Single().Id;
        var (second, secondCurrency) = await AddAccountAsync(wallet.Id, 50m);
        var spendingFund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "Отпуск");
        var zeroFund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "Ноль с историей");
        await PostAsync($"/api/v1/funds/{spendingFund.Id}/reserve", new { AccountId = main, Amount = "300" });
        await PostAsync($"/api/v1/funds/{zeroFund.Id}/reserve", new { AccountId = second, Amount = "5" });
        await PostAsync($"/api/v1/funds/{zeroFund.Id}/release", new { AccountId = second, Amount = "5" });
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense");
        await (await Client.SpendAsync(spendingFund.Id, wallet.Id, expenseType, 100m)).EnsureSuccessWithBodyAsync();
        var operationId = (await Client.GetFundAsync(spendingFund.Id)).Spendings.Single().OperationId;
        var legacyId = Guid.NewGuid();
        var funds = new[] { spendingFund.Id, zeroFund.Id };
        const string positions = "SELECT fund_id, account_id, currency_id, amount FROM funds.fund_allocations WHERE fund_id = ANY(@f) ORDER BY fund_id";
        const string journal = "SELECT id, fund_id, account_id, currency_id, amount, reason FROM funds.fund_reserve_entries WHERE fund_id = ANY(@f) ORDER BY id";
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        List<string> positionsBefore, journalBefore, totalsBefore;
        try
        {
            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeFalse("Down drops the column");
            // v0.20.0 rows: a position written after issue #46 has no id, a pre-#46 one keeps its surrogate id.
            await ExecAsync(connection,
                """
                UPDATE funds.fund_allocations SET id = NULL WHERE fund_id = @spending;
                UPDATE funds.fund_allocations SET id = @legacy WHERE fund_id = @zero;
                """,
                ("spending", spendingFund.Id), ("zero", zeroFund.Id), ("legacy", legacyId));
            positionsBefore = await RowsAsync(connection, positions, ("f", funds));
            journalBefore = await RowsAsync(connection, journal, ("f", funds));
            totalsBefore = await RowsAsync(connection, ReservePositions.PositionTotalsReportSql);
            (await RowsAsync(connection, ReservePositions.ProblemsReportSql)).Should().BeEmpty();
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await RowsAsync(connection, positions, ("f", funds))).Should().Equal(positionsBefore, "amount, currency and account are kept");
        (await RowsAsync(connection, journal, ("f", funds))).Should().Equal(journalBefore, "the journal is not revalued");
        (await RowsAsync(connection, ReservePositions.PositionTotalsReportSql)).Should().Equal(totalsBefore);
        positionsBefore.Should().Contain(row => row.StartsWith($"{zeroFund.Id}|{second}|{secondCurrency}|0", StringComparison.Ordinal));

        var ids = await RowsAsync(connection, "SELECT fund_id, id FROM funds.fund_allocations WHERE fund_id = ANY(@f) ORDER BY fund_id", ("f", funds));
        ids.Should().Contain($"{zeroFund.Id}|{legacyId}", "a legacy id is kept");
        var spendingPosition = Guid.Parse(ids.Single(r => r.StartsWith(spendingFund.Id.ToString(), StringComparison.Ordinal)).Split('|')[1]);
        (await connection.CountAsync(
            """
            SELECT count(*) FROM funds.fund_reserve_entries e
            JOIN funds.fund_allocations a ON a.fund_id = e.fund_id AND a.account_id = e.account_id
            WHERE e.fund_id = ANY(@f) AND e.allocation_id <> a.id
            """, ("f", funds))).Should().Be(0);
        (await connection.CountAsync(
            "SELECT count(*) FROM funds.fund_reserve_entries WHERE fund_id = @f AND allocation_id = @l", ("f", zeroFund.Id), ("l", legacyId)))
            .Should().Be(2, "the zero position keeps its history: +5 and −5");
        (await RowsAsync(connection,
            "SELECT allocation_id, account_id, amount FROM funds.fund_linked_releases WHERE operation_id = @o", ("o", operationId)))
            .Should().Equal($"{spendingPosition}|{main}|100");

        var fund = await Client.GetFundAsync(spendingFund.Id);
        fund.Allocations.Should().ContainSingle().Which.Should().Match<FundAllocationResponse>(a =>
            a.Id == spendingPosition && a.AccountId == main && a.Amount.Amount == "200");

        // The old operation is deleted after the migration: exactly the released 100 comes back, once.
        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).EnsureSuccessStatusCode();
        (await Client.GetFundAsync(spendingFund.Id)).Allocations.Single().Amount.Amount.Should().Be("300");
        (await RowsAsync(connection, "SELECT amount FROM funds.fund_linked_releases WHERE operation_id = @o", ("o", operationId)))
            .Should().Equal("0");
    }

    /// <summary>
    /// GPT_FIX 0201 of #161: addressed positions written by SQL in the old schema (no position id, the account is the key) on
    /// isolated data — a fund with two addressed positions and their journal. After Up the account, currency, nominal and the
    /// history are kept; a release by the new allocation id through the API changes only the chosen position.
    /// </summary>
    [Fact]
    public async Task Old_schema_addressed_positions_survive_Up_and_a_release_by_allocation_id_changes_only_that_position()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var main = wallet.Accounts.Single().Id;
        var mainCurrency = wallet.DisplayCurrencyId;
        var (second, secondCurrency) = await AddAccountAsync(wallet.Id, 80m);
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 5000m, name: "Старая схема");
        var (reserveMain, releaseMain, reserveSecond) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const string positions = "SELECT account_id, currency_id, amount::numeric(20,2) FROM funds.fund_allocations WHERE fund_id = @f ORDER BY amount";
        const string journal =
            "SELECT id, account_id, currency_id, amount::numeric(20,2), reason, business_date FROM funds.fund_reserve_entries WHERE fund_id = @f ORDER BY id";
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        List<string> journalBefore;
        try
        {
            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeFalse("the old schema");
            await ExecAsync(connection,
                """
                INSERT INTO funds.fund_allocations (fund_id, wallet_id, account_id, currency_id, amount, initial_amount, created_at, updated_at)
                VALUES (@f, @w, @main, @mainCurrency, 250, 300, '2026-12-01T10:00:00Z', '2026-12-05T10:00:00Z'),
                       (@f, @w, @second, @secondCurrency, 40, 40, '2026-12-02T10:00:00Z', '2026-12-02T10:00:00Z');
                INSERT INTO funds.fund_reserve_entries (id, fund_id, wallet_id, account_id, currency_id, amount, business_date, reason, recorded_at)
                VALUES (@r1, @f, @w, @main, @mainCurrency, 300, '2026-12-01', 'Reserve:Manual', '2026-12-01T10:00:00Z'),
                       (@r2, @f, @w, @main, @mainCurrency, -50, '2026-12-05', 'Release:Manual', '2026-12-05T10:00:00Z'),
                       (@r3, @f, @w, @second, @secondCurrency, 40, '2026-12-02', 'Reserve:Manual', '2026-12-02T10:00:00Z');
                """,
                ("f", fund.Id), ("w", wallet.Id), ("main", main), ("mainCurrency", mainCurrency), ("second", second),
                ("secondCurrency", secondCurrency), ("r1", reserveMain), ("r2", releaseMain), ("r3", reserveSecond));
            journalBefore = await RowsAsync(connection, journal, ("f", fund.Id));
            journalBefore.Should().HaveCount(3);
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await RowsAsync(connection, positions, ("f", fund.Id))).Should().Equal(
            [$"{second}|{secondCurrency}|40.00", $"{main}|{mainCurrency}|250.00"], "account, currency and nominal are kept");
        (await RowsAsync(connection, journal, ("f", fund.Id))).Should().Equal(journalBefore, "the history is kept");
        var ids = await RowsAsync(connection, "SELECT account_id, id FROM funds.fund_allocations WHERE fund_id = @f", ("f", fund.Id));
        var mainPosition = Guid.Parse(ids.Single(r => r.StartsWith(main.ToString(), StringComparison.Ordinal)).Split('|')[1]);
        var secondPosition = Guid.Parse(ids.Single(r => r.StartsWith(second.ToString(), StringComparison.Ordinal)).Split('|')[1]);
        (await RowsAsync(connection, "SELECT id, allocation_id FROM funds.fund_reserve_entries WHERE fund_id = @f ORDER BY id", ("f", fund.Id)))
            .Should().BeEquivalentTo($"{reserveMain}|{mainPosition}", $"{releaseMain}|{mainPosition}", $"{reserveSecond}|{secondPosition}");

        var before = await Client.GetFundAsync(fund.Id);
        before.HasAllocationHistory.Should().BeTrue();
        before.Allocations.Should().HaveCount(2);
        before.Allocations.Should().ContainSingle(a => a.Id == mainPosition && a.AccountId == main && a.Amount.Amount == "250");
        before.Allocations.Should().ContainSingle(a => a.Id == secondPosition && a.AccountId == second && a.Amount.Amount == "40");

        await PostAsync($"/api/v1/funds/{fund.Id}/release", new { AllocationId = secondPosition, Amount = "15" });

        var after = await Client.GetFundAsync(fund.Id);
        after.Allocations.Should().ContainSingle(a => a.Id == secondPosition && a.AccountId == second && a.Amount.Amount == "25");
        after.Allocations.Should().ContainSingle(a => a.Id == mainPosition && a.AccountId == main && a.Amount.Amount == "250", "the other position is untouched");
        (await RowsAsync(connection, positions, ("f", fund.Id))).Should().Equal(
            [$"{second}|{secondCurrency}|25.00", $"{main}|{mainCurrency}|250.00"]);
        var journalAfter = await RowsAsync(connection, journal, ("f", fund.Id));
        journalAfter.Should().HaveCount(4).And.Contain(journalBefore, "the old history stays as it was");
        (await RowsAsync(connection,
            "SELECT allocation_id, account_id, amount::numeric(20,2) FROM funds.fund_reserve_entries WHERE fund_id = @f AND id <> ALL(@old)",
            ("f", fund.Id), ("old", new[] { reserveMain, releaseMain, reserveSecond })))
            .Should().Equal($"{secondPosition}|{second}|-15.00");
    }

    [Fact]
    public async Task Up_stops_before_any_write_on_a_journal_line_without_a_position_and_lists_it()
    {
        await AuthenticateAsync();
        var orphan = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        try
        {
            await ExecAsync(connection,
                """
                INSERT INTO funds.fund_reserve_entries (id, fund_id, wallet_id, account_id, currency_id, amount, business_date, reason, recorded_at)
                VALUES (@id, gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 10, '2026-12-01', 'Reserve:Manual', now());
                """,
                ("id", orphan));

            var act = () => MigrateFundsAsync();
            (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain(orphan.ToString());
            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeFalse("nothing was written");
        }
        finally
        {
            await ExecAsync(connection, "DELETE FROM funds.fund_reserve_entries WHERE id = @id", ("id", orphan));
            await MigrateFundsAsync();
        }
    }

    [Fact]
    public async Task General_positions_are_unique_also_concurrently_coexist_with_other_scopes_and_block_Down()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(100m);
        var account = wallet.Accounts.Single().Id;
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "Общий");
        var (c1, c2, c3) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const string insert = """
            INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
            VALUES (gen_random_uuid(), @f, @w, @a, @c, 1, now(), now())
            """;
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            // Different currencies and scopes of one fund coexist.
            await ExecAsync(connection, insert, ("f", fund.Id), ("w", wallet.Id), ("a", DBNull.Value), ("c", c1));
            await ExecAsync(connection, insert, ("f", fund.Id), ("w", wallet.Id), ("a", DBNull.Value), ("c", c2));
            await ExecAsync(connection, insert, ("f", fund.Id), ("w", wallet.Id), ("a", account), ("c", c1));

            var duplicate = () => ExecAsync(connection, insert, ("f", fund.Id), ("w", wallet.Id), ("a", DBNull.Value), ("c", c1));
            (await duplicate.Should().ThrowAsync<PostgresException>()).Which.ConstraintName
                .Should().Be(FundAllocationConfiguration.WalletPositionIndexName, "NULL account_id is not a distinct scope");
            var addressedDuplicate = () => ExecAsync(connection, insert, ("f", fund.Id), ("w", wallet.Id), ("a", account), ("c", c1));
            (await addressedDuplicate.Should().ThrowAsync<PostgresException>()).Which.ConstraintName
                .Should().Be(FundAllocationConfiguration.AccountPositionIndexName);

            // Two concurrent first general reserves: the second insert waits for the first and then fails.
            await using var first = await Fixture.OpenConnectionAsync();
            await using var second = await Fixture.OpenConnectionAsync();
            await using var firstTx = await first.BeginTransactionAsync();
            await using var secondTx = await second.BeginTransactionAsync();
            await ExecAsync(first, insert, ("f", fund.Id), ("w", wallet.Id), ("a", DBNull.Value), ("c", c3));
            var racing = ExecAsync(second, insert, ("f", fund.Id), ("w", wallet.Id), ("a", DBNull.Value), ("c", c3));
            await Task.Delay(200);
            racing.IsCompleted.Should().BeFalse("the second insert waits for the first transaction");
            await firstTx.CommitAsync();
            (await racing.Invoking(r => r).Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);

            // Down refuses once a general position exists (ADR-0032 §5: only from an agreed copy).
            var down = () => MigrateFundsAsync(Previous);
            (await down.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("cannot be reverted");
            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeTrue("the rollback was refused");
        }
        finally
        {
            await ExecAsync(connection, "DELETE FROM funds.fund_allocations WHERE fund_id = @f", ("f", fund.Id));
            await MigrateFundsAsync();
        }
    }

    private const string PositionRows =
        "SELECT id, fund_id, wallet_id, account_id, currency_id, amount FROM funds.fund_allocations WHERE fund_id = @f ORDER BY id";

    private const string JournalRows =
        "SELECT id, fund_id, wallet_id, account_id, currency_id, amount, reason, operation_id FROM funds.fund_reserve_entries WHERE fund_id = @f ORDER BY id";

    private const string LinkedReleaseRows =
        "SELECT fund_id, operation_id, wallet_id, account_id, amount FROM funds.fund_linked_releases WHERE fund_id = @f ORDER BY operation_id";

    [Fact]
    public async Task A_zero_position_with_history_and_a_linked_release_survives_Down_and_Up_unchanged()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var main = wallet.Accounts.Single().Id;
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "Ноль туда и обратно");
        await PostAsync($"/api/v1/funds/{fund.Id}/reserve", new { AccountId = main, Amount = "40" });
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense");
        await (await Client.SpendAsync(fund.Id, wallet.Id, expenseType, 15m)).EnsureSuccessWithBodyAsync();
        await PostAsync($"/api/v1/funds/{fund.Id}/release", new { AccountId = main, Amount = "25" });
        await using var connection = await Fixture.OpenConnectionAsync();
        var positions = await RowsAsync(connection, PositionRows, ("f", fund.Id));
        var journal = await RowsAsync(connection, JournalRows, ("f", fund.Id));
        var releases = await RowsAsync(connection, LinkedReleaseRows, ("f", fund.Id));
        positions.Should().ContainSingle().Which.Should().EndWith("|0", "the position is zero");
        journal.Should().HaveCount(3, "reserve, linked release, release");
        releases.Should().ContainSingle();
        (await RowsAsync(connection, ReservePositions.DownProblemsReportSql)).Should().BeEmpty();

        await MigrateFundsAsync(Previous);
        try
        {
            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeFalse();
            (await RowsAsync(connection, PositionRows, ("f", fund.Id))).Should().Equal(positions, "Down keeps the zero position and its id");
            (await RowsAsync(connection, JournalRows, ("f", fund.Id))).Should().Equal(journal, "Down keeps the history");
            (await RowsAsync(connection, LinkedReleaseRows, ("f", fund.Id))).Should().Equal(releases);
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await RowsAsync(connection, PositionRows, ("f", fund.Id))).Should().Equal(positions, "Up again keeps the same position id");
        (await RowsAsync(connection, JournalRows, ("f", fund.Id))).Should().Equal(journal);
        (await RowsAsync(connection, LinkedReleaseRows, ("f", fund.Id))).Should().Equal(releases);
        var positionId = positions.Single().Split('|')[0];
        (await RowsAsync(connection,
            "SELECT DISTINCT allocation_id FROM funds.fund_reserve_entries WHERE fund_id = @f UNION SELECT allocation_id FROM funds.fund_linked_releases WHERE fund_id = @f",
            ("f", fund.Id))).Should().Equal(positionId);
    }

    [Fact]
    public async Task Down_refuses_before_any_write_on_an_addressed_position_in_another_currency_than_its_account_and_lists_it()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(100m);
        var account = wallet.Accounts.Single().Id;
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "EUR на USD-счёте");
        var otherCurrency = (await Client.CreateCurrencyAsync("X" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Тест")).Id;
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            Guid positionId;
            using (var scope = Fixture.Factory.Services.CreateScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IFundRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IFundsUnitOfWork>();
                var aggregate = (await repository.GetByIdAsync(new FundId(fund.Id), CancellationToken.None))!;
                positionId = aggregate.Reserve(new WalletId(wallet.Id), new AccountId(account), new CurrencyId(otherCurrency), 9m).Id;
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }

            // A linked release of that position (a payment released 4 of it): the old key would read it in the account currency.
            await ExecAsync(connection,
                """
                INSERT INTO funds.fund_linked_releases (fund_id, operation_id, allocation_id, wallet_id, account_id, amount, created_at, updated_at,
                                                        source_account_id, source_amount, rate_kind)
                VALUES (@f, gen_random_uuid(), @p, @w, @a, 4, now(), now(), @a, 4, 'Same');
                """,
                ("f", fund.Id), ("p", positionId), ("w", wallet.Id), ("a", account));
            var positions = await RowsAsync(connection, PositionRows, ("f", fund.Id));
            var journal = await RowsAsync(connection, JournalRows, ("f", fund.Id));
            var releases = await RowsAsync(connection, LinkedReleaseRows, ("f", fund.Id));
            (await RowsAsync(connection, ReservePositions.DownProblemsReportSql))
                .Should().Equal($"position in another currency than its account|{positionId}|{fund.Id}|{account}");

            var down = () => MigrateFundsAsync(Previous);
            (await down.Should().ThrowAsync<PostgresException>()).Which.MessageText
                .Should().Contain("cannot be reverted").And.Contain(positionId.ToString());

            (await ColumnExistsAsync(connection, "fund_reserve_entries", "allocation_id")).Should().BeTrue("nothing was written");
            (await ColumnExistsAsync(connection, "fund_linked_releases", "allocation_id")).Should().BeTrue("nothing was written");
            (await connection.CountAsync(
                "SELECT count(*) FROM pg_indexes WHERE schemaname = 'funds' AND indexname = @i", ("i", FundAllocationConfiguration.WalletPositionIndexName)))
                .Should().Be(1);
            (await RowsAsync(connection, PositionRows, ("f", fund.Id))).Should().Equal(positions);
            (await RowsAsync(connection, JournalRows, ("f", fund.Id))).Should().Equal(journal);
            (await RowsAsync(connection, LinkedReleaseRows, ("f", fund.Id))).Should().Equal(releases);
        }
        finally
        {
            await ExecAsync(connection,
                """
                DELETE FROM funds.fund_linked_releases WHERE fund_id = @f;
                DELETE FROM funds.fund_reserve_entries WHERE fund_id = @f;
                DELETE FROM funds.fund_allocations WHERE fund_id = @f;
                """, ("f", fund.Id));
            await MigrateFundsAsync();
        }
    }

    [Fact]
    public async Task A_general_position_in_another_currency_round_trips_through_the_aggregate_and_the_journal_without_an_account()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(100m);
        var fund = await Client.CreateFundAsync(wallet.DisplayCurrencyId, 1000m, name: "Весь кошелёк");
        var otherCurrency = (await Client.CreateCurrencyAsync("G" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Тест")).Id;
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            Guid positionId;
            using (var scope = Fixture.Factory.Services.CreateScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IFundRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IFundsUnitOfWork>();
                var aggregate = (await repository.GetByIdAsync(new FundId(fund.Id), CancellationToken.None))!;
                positionId = aggregate.Reserve(new WalletId(wallet.Id), null, new CurrencyId(otherCurrency), 7m).Id;
                aggregate.Reserve(new WalletId(wallet.Id), null, new CurrencyId(otherCurrency), 3m).Id.Should().Be(positionId, "the same scope adds up");
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }

            (await RowsAsync(connection, "SELECT account_id, currency_id, amount FROM funds.fund_allocations WHERE id = @id", ("id", positionId)))
                .Should().Equal($"null|{otherCurrency}|10");
            (await RowsAsync(connection,
                "SELECT account_id, currency_id, amount FROM funds.fund_reserve_entries WHERE allocation_id = @id ORDER BY amount", ("id", positionId)))
                .Should().Equal($"null|{otherCurrency}|3", $"null|{otherCurrency}|7");
            (await connection.CountAsync("SELECT count(*) FROM wallets.accounts WHERE wallet_id = @w", ("w", wallet.Id)))
                .Should().Be(1, "a reserve never creates an account");

            using var json = JsonDocument.Parse(await Client.GetStringAsync($"/api/v1/funds/{fund.Id}"));
            var allocation = json.RootElement.GetProperty("allocations").EnumerateArray().Single();
            allocation.GetProperty("id").GetGuid().Should().Be(positionId);
            allocation.GetProperty("accountId").ValueKind.Should().Be(JsonValueKind.Null);
            allocation.GetProperty("amount").GetProperty("currencyId").GetGuid().Should().Be(otherCurrency);
        }
        finally
        {
            await ExecAsync(connection,
                "DELETE FROM funds.fund_reserve_entries WHERE fund_id = @f; DELETE FROM funds.fund_allocations WHERE fund_id = @f;", ("f", fund.Id));
        }
    }
}

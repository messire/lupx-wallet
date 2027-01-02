using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Debts.Infrastructure;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Issue #46 (docs/PROGRESS.md, П46.2 Р5, Р7–Р9; П46.4 items 3–4): the migrations NaturalKeysAndFactsOnly (Funds) and
/// LoanValuesAndFactsOnly (Debts) on rows of the previous shape — natural keys, the manual rate keeps its currency, the
/// copies of the operation stay in the tables (nullable, unmapped), duplicate schedule positions are renumbered (V9) —
/// and their Down: it restores the surrogate ids and fails, changing nothing, while a link has no copy of its operation.
/// A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class NaturalKeysAndFactsOnlyMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string FundsPrevious = "20261202142840_AllocationsPerAccount";
    private const string DebtsPrevious = "20261202122036_RemoveDebtMapping";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    private async Task MigrateFundsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FundsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private async Task MigrateDebtsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DebtsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is DBNull ? null : result;
    }

    /// <summary>The columns of a primary key, in key order.</summary>
    private static async Task<string?> PrimaryKeyAsync(NpgsqlConnection connection, string table) =>
        (string?)await ScalarAsync(connection,
            """
            SELECT string_agg(a.attname, ',' ORDER BY k.ord)
            FROM pg_constraint c
            CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord)
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum
            WHERE c.contype = 'p' AND c.conrelid = @table::regclass
            """,
            ("table", table));

    private static Task InsertFundAsync(NpgsqlConnection connection, Guid id, Guid currencyId) =>
        ExecAsync(connection,
            """
            INSERT INTO funds.funds (id, name, target_amount, currency_id, status, created_at, updated_at)
            VALUES (@id, 'Фонд', 1000, @currency, 'Active', @t, @t)
            """,
            ("id", id), ("currency", currencyId), ("t", T0));

    private static Task InsertLoanAsync(NpgsqlConnection connection, Guid loanId, Guid currencyId) =>
        ExecAsync(connection,
            """
            INSERT INTO debts.creditors (id, name, is_active, created_at, updated_at) VALUES (@creditor, 'Банк', true, @t, @t);
            INSERT INTO debts.loans (id, creditor_id, name, currency_id, amount_to_repay, start_date, created_at, updated_at)
            VALUES (@loan, @creditor, 'Кредит', @currency, 900, '2026-01-01', @t, @t);
            """,
            ("creditor", Guid.NewGuid()), ("loan", loanId), ("currency", currencyId), ("t", T0));

    /// <summary>A loan in the current shape (issue #140: the creditor name is stored in the loan, no dictionary).</summary>
    private static Task InsertCurrentLoanAsync(NpgsqlConnection connection, Guid loanId, Guid currencyId) =>
        ExecAsync(connection,
            """
            INSERT INTO debts.loans (id, creditor_name, name, currency_id, amount_to_repay, start_date, created_at, updated_at)
            VALUES (@loan, 'Банк', 'Кредит', @currency, 900, '2026-01-01', @t, @t);
            """,
            ("loan", loanId), ("currency", currencyId), ("t", T0));

    [Fact]
    public async Task FundsUp_OnThePreviousShape_MovesToNaturalKeys_KeepsTheCopies_AndTheManualRateGetsItsCurrency()
    {
        await AuthenticateAsync();
        var fundId = Guid.NewGuid();
        var fundCurrency = Guid.NewGuid();
        var eur = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var account = Guid.NewGuid();
        var manualOperation = Guid.NewGuid();
        var plainOperation = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(FundsPrevious);
        try
        {
            await InsertFundAsync(connection, fundId, fundCurrency);
            await ExecAsync(connection,
                """
                INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
                VALUES (gen_random_uuid(), @fund, @wallet, @account, @fundCurrency, 70, @t, @t);
                INSERT INTO funds.fund_linked_releases (id, fund_id, wallet_id, account_id, operation_id, amount, created_at, updated_at)
                VALUES (gen_random_uuid(), @fund, @wallet, @account, @manual, 30, @t, @t);
                INSERT INTO funds.fund_spendings (id, fund_id, operation_id, wallet_id, account_id, amount, currency_id, manual_rate, spending_date, created_at)
                VALUES (gen_random_uuid(), @fund, @manual, @wallet, @account, 100, @eur, 1.2, '2026-11-01', @t),
                       (gen_random_uuid(), @fund, @plain, @wallet, @account, 50, @fundCurrency, NULL, '2026-11-02', @t);
                """,
                ("fund", fundId), ("wallet", walletId), ("account", account), ("fundCurrency", fundCurrency), ("eur", eur),
                ("manual", manualOperation), ("plain", plainOperation), ("t", T0));
        }
        finally
        {
            await MigrateFundsAsync();
        }

        // #157 (ReservePositions, applied after this migration): positions are keyed by their stable id.
        (await PrimaryKeyAsync(connection, "funds.fund_allocations")).Should().Be("id");
        // #159 (PaymentReleaseLines): a release line is also keyed by its paying account.
        (await PrimaryKeyAsync(connection, "funds.fund_linked_releases")).Should().Be("fund_id,operation_id,allocation_id,source_account_id");
        (await PrimaryKeyAsync(connection, "funds.fund_spendings")).Should().Be("operation_id");
        (await ScalarAsync(connection, "SELECT manual_rate_currency_id FROM funds.fund_spendings WHERE operation_id = @id", ("id", manualOperation)))
            .Should().Be(eur, "the manual rate belongs to the currency the spending was recorded in");
        (await ScalarAsync(connection, "SELECT manual_rate_currency_id FROM funds.fund_spendings WHERE operation_id = @id", ("id", plainOperation)))
            .Should().BeNull();
        (await connection.CountAsync(
            "SELECT count(*) FROM funds.fund_spendings WHERE id IS NOT NULL AND wallet_id = @w AND amount IS NOT NULL AND spending_date IS NOT NULL",
            ("w", walletId))).Should().Be(2, "the copies are not dropped by this migration (expand only, ADR-0014 §8)");

        // New rows need neither the surrogate ids nor the copies.
        await ExecAsync(connection,
            "INSERT INTO funds.fund_spendings (fund_id, operation_id, created_at) VALUES (@fund, @op, @t)",
            ("fund", fundId), ("op", Guid.NewGuid()), ("t", T0));
        var duplicate = () => ExecAsync(connection,
            "INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at) VALUES (gen_random_uuid(), @fund, @w, @a, @c, 1, @t, @t)",
            ("fund", fundId), ("w", walletId), ("a", account), ("c", fundCurrency), ("t", T0));
        await duplicate.Should().ThrowAsync<PostgresException>().Where(e => e.ConstraintName == "ux_fund_allocations_account_position");

        var fund = await Client.GetFundAsync(fundId);
        fund.Allocations.Should().ContainSingle().Which.Amount.Amount.Should().Be("70");
    }

    [Fact]
    public async Task DebtsUp_OnThePreviousShape_RenumbersDuplicatePositions_AndKeysPaymentsByOperation()
    {
        await AuthenticateAsync();
        var loanId = Guid.NewGuid();
        var currency = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            await InsertLoanAsync(connection, loanId, currency);
            await ExecAsync(connection,
                """
                INSERT INTO debts.loan_schedule_items (id, loan_id, due_date, amount, position) VALUES
                    (gen_random_uuid(), @loan, '2026-03-01', 300, 0),
                    (gen_random_uuid(), @loan, '2026-02-01', 300, 0),
                    (gen_random_uuid(), @loan, '2026-04-01', 300, 1);
                INSERT INTO debts.loan_payments (id, loan_id, operation_id, wallet_id, amount, payment_date, created_at)
                VALUES (gen_random_uuid(), @loan, @op, gen_random_uuid(), 100, '2026-02-01', @t);
                """,
                ("loan", loanId), ("op", operationId), ("t", T0));
        }
        finally
        {
            await MigrateDebtsAsync();
        }

        (await PrimaryKeyAsync(connection, "debts.loan_schedule_items")).Should().Be("loan_id,position");
        (await PrimaryKeyAsync(connection, "debts.loan_payments")).Should().Be("operation_id");
        (await ScalarAsync(connection,
            "SELECT string_agg(due_date::text || ':' || position, ',' ORDER BY position) FROM debts.loan_schedule_items WHERE loan_id = @l",
            ("l", loanId))).Should().Be("2026-02-01:0,2026-03-01:1,2026-04-01:2", "duplicates are renumbered by (due_date, position, id) — V9");
        (await connection.CountAsync("SELECT count(*) FROM debts.loan_payments WHERE amount = 100 AND wallet_id IS NOT NULL"))
            .Should().Be(1, "the copies stay in the table");

        var loan = await (await Client.GetAsync($"/api/v1/loans/{loanId}")).ReadAsync<LoanResponse>();
        loan.Schedule.Select(x => x.DueDate).Should().Equal(new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1));
    }

    [Fact]
    public async Task Down_WithoutLinksOfTheNewVersion_RestoresTheSurrogateIds()
    {
        await AuthenticateAsync();
        var fundId = Guid.NewGuid();
        var loanId = Guid.NewGuid();
        var currency = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();
        await InsertFundAsync(connection, fundId, currency);
        await ExecAsync(connection,
            """
            INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
            VALUES (@position, @fund, @wallet, @account, @c, 40, @t, @t);
            INSERT INTO funds.fund_linked_releases (fund_id, allocation_id, wallet_id, account_id, operation_id, amount, created_at, updated_at,
                                                    source_account_id, source_amount, rate_kind)
            VALUES (@fund, @position, @wallet, @account, gen_random_uuid(), 10, @t, @t, @account, 10, 'Same');
            """,
            ("fund", fundId), ("c", currency), ("t", T0), ("position", Guid.NewGuid()), ("wallet", Guid.NewGuid()), ("account", Guid.NewGuid()));
        await InsertCurrentLoanAsync(connection, loanId, currency);
        await ExecAsync(connection,
            "INSERT INTO debts.loan_schedule_items (loan_id, due_date, amount, position) VALUES (@loan, '2026-02-01', 300, 0), (@loan, '2026-03-01', 600, 1)",
            ("loan", loanId));

        await MigrateFundsAsync(FundsPrevious);
        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            (await PrimaryKeyAsync(connection, "funds.fund_allocations")).Should().Be("id");
            (await PrimaryKeyAsync(connection, "funds.fund_linked_releases")).Should().Be("id");
            (await PrimaryKeyAsync(connection, "funds.fund_spendings")).Should().Be("id");
            (await PrimaryKeyAsync(connection, "debts.loan_schedule_items")).Should().Be("id");
            (await PrimaryKeyAsync(connection, "debts.loan_payments")).Should().Be("id");
            (await connection.CountAsync("SELECT count(*) FROM funds.fund_allocations WHERE id IS NOT NULL AND amount = 40")).Should().Be(1);
            (await connection.CountAsync("SELECT count(*) FROM funds.fund_linked_releases WHERE id IS NOT NULL")).Should().Be(1);
            (await connection.CountAsync("SELECT count(*) FROM debts.loan_schedule_items WHERE id IS NOT NULL")).Should().Be(2);
        }
        finally
        {
            await MigrateFundsAsync();
            await MigrateDebtsAsync();
        }

        (await Client.GetFundAsync(fundId)).Reserved.Amount.Should().Be("40");
    }

    [Fact]
    public async Task Down_WithLinksOfTheNewVersion_RefillsTheCopiesFromTheTransactions()
    {
        // S6 (ADR-0014 §8): after UnifiedTransactions the new version writes operations only to operations.transactions /
        // postings. Down takes the copies from there (Main posting: wallet and account C; the transaction: current amount,
        // currency and date) instead of failing on every link written since the deployment.
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m, name: "Основной");
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Расход");
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "Отпуск");
        var spent = await (await Client.SpendAsync(fund.Id, wallet.Id, typeId, 120m)).ReadAsync<FundResponse>();
        var spendingOperationId = spent.Spendings.Single().OperationId;
        (await Client.PatchAsJsonAsync($"/api/v1/operations/{spendingOperationId}", new
        {
            WalletId = wallet.Id, OperationTypeId = typeId, Amount = 130m, OperationDate = FundsTestHelpers.Today,
            CurrencyId = wallet.CurrencyId,
        })).StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        var loan = await Client.CreateLoanAsync("Банк", wallet.CurrencyId, 500m);
        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, typeId, 100m)).ReadAsync<LoanResponse>();
        var paymentOperationId = paid.Payments.Single().OperationId;
        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.operations WHERE id = ANY(@ids)", ("ids", new[] { spendingOperationId, paymentOperationId })))
            .Should().Be(0, "the new version does not write the old table");

        await MigrateFundsAsync(FundsPrevious);
        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            (await connection.CountAsync(
                """
                SELECT count(*) FROM funds.fund_spendings
                WHERE operation_id = @op AND id IS NOT NULL AND wallet_id = @w AND account_id = @w AND amount = 130
                  AND currency_id = @c AND spending_date = @d
                """,
                ("op", spendingOperationId), ("w", wallet.Id), ("c", wallet.CurrencyId), ("d", FundsTestHelpers.Today)))
                .Should().Be(1, "the copies are the transaction's current values (account C = the first account, id = wallet id)");
            (await connection.CountAsync(
                """
                SELECT count(*) FROM debts.loan_payments
                WHERE operation_id = @op AND id IS NOT NULL AND wallet_id = @w AND amount = 100 AND payment_date = @d
                """,
                ("op", paymentOperationId), ("w", wallet.Id), ("d", DebtsTestHelpers.Today)))
                .Should().Be(1);
        }
        finally
        {
            await MigrateFundsAsync();
            await MigrateDebtsAsync();
        }

        (await Client.GetFundAsync(fund.Id)).Spendings.Single().Amount.Value().Should().Be(130m);
    }

    [Fact]
    public async Task Down_WithALinkWithoutACopyOfItsOperation_FailsAndChangesNothing()
    {
        await AuthenticateAsync();
        var fundId = Guid.NewGuid();
        var loanId = Guid.NewGuid();
        var currency = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();
        await InsertFundAsync(connection, fundId, currency);
        await InsertCurrentLoanAsync(connection, loanId, currency);
        // Links written by the new version whose transactions the old operations table does not have.
        await ExecAsync(connection,
            """
            INSERT INTO funds.fund_spendings (fund_id, operation_id, created_at) VALUES (@fund, gen_random_uuid(), @t);
            INSERT INTO debts.loan_payments (loan_id, operation_id, created_at) VALUES (@loan, gen_random_uuid(), @t);
            """,
            ("fund", fundId), ("loan", loanId), ("t", T0));

        try
        {
            (await FluentActions.Awaiting(() => MigrateFundsAsync(FundsPrevious)).Should().ThrowAsync<Exception>())
                .Which.ToString().Should().Contain("NaturalKeysAndFactsOnly cannot be reverted");
            (await FluentActions.Awaiting(() => MigrateDebtsAsync(DebtsPrevious)).Should().ThrowAsync<Exception>())
                .Which.ToString().Should().Contain("LoanValuesAndFactsOnly cannot be reverted");
        }
        finally
        {
            await MigrateFundsAsync();
            await MigrateDebtsAsync();
        }

        (await PrimaryKeyAsync(connection, "funds.fund_spendings")).Should().Be("operation_id", "the failed Down changed nothing");
        (await PrimaryKeyAsync(connection, "debts.loan_payments")).Should().Be("operation_id");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_spendings")).Should().Be(1);
        (await connection.CountAsync("SELECT count(*) FROM debts.loan_payments")).Should().Be(1);
    }
}

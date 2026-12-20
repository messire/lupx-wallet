using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Debts.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Issue #140 (ADR-0026 §11): the migration LoanCreditorName on rows of the previous shape — two loans of one bank, a cancelled
/// loan and a repaid loan of a deactivated creditor, a legacy debt — keeps the names, amounts, schedules, payments and remaining
/// amounts; a creditor name that does not pass the check makes the migration fail and roll back; Down rebuilds a dictionary from
/// the names. A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class LoanCreditorNameMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string DebtsPrevious = "20261216190536_LoanNextSchedulePosition";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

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

    private static async Task<string?> TextAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        var result = await command.ExecuteScalarAsync();
        return result is DBNull ? null : (string?)result;
    }

    private static Task<bool> ColumnExistsAsync(NpgsqlConnection connection, string table, string column) =>
        ScalarBoolAsync(connection,
            $"SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'debts' AND table_name = '{table}' AND column_name = '{column}')");

    private static async Task<bool> ScalarBoolAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Everything the migration must not change: loans (without the creditor), schedules and payments as text.</summary>
    private static async Task<string> LoanDataAsync(NpgsqlConnection connection) =>
        string.Join("\n",
            await TextAsync(connection,
                """
                SELECT string_agg(concat_ws('|', id, name, currency_id, amount_to_repay, start_date, cancelled_at, created_at, updated_at,
                                            default_wallet_id, expense_operation_type_id, next_schedule_position), E'\n' ORDER BY id)
                FROM debts.loans
                """),
            await TextAsync(connection,
                """
                SELECT string_agg(concat_ws('|', loan_id, position, due_date, amount, is_executed), E'\n' ORDER BY loan_id, position)
                FROM debts.loan_schedule_items
                """),
            await TextAsync(connection,
                "SELECT string_agg(concat_ws('|', loan_id, operation_id, created_at), E'\n' ORDER BY operation_id) FROM debts.loan_payments"));

    private async Task<Guid> CreateExpenseAsync(Guid walletId, Guid currencyId, Guid typeId, decimal amount)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId, CurrencyId = currencyId, OperationTypeId = typeId, Amount = amount, OperationDate = DebtsTestHelpers.Today,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task InsertCreditorAsync(NpgsqlConnection connection, Guid id, string name, bool isActive) =>
        ExecAsync(connection,
            "INSERT INTO debts.creditors (id, name, is_active, created_at, updated_at) VALUES (@id, @name, @active, @t, @t)",
            ("id", id), ("name", name), ("active", isActive), ("t", T0));

    /// <summary>A loan of the previous shape with a monthly schedule of equal items (amount to repay = Σ) and linked payments.</summary>
    private static async Task InsertLoanAsync(
        NpgsqlConnection connection, Guid loanId, Guid creditorId, string name, Guid currencyId, decimal monthly, int count,
        DateTimeOffset? cancelledAt, int minutes, params Guid[] paymentOperationIds)
    {
        await ExecAsync(connection,
            """
            INSERT INTO debts.loans (id, creditor_id, name, currency_id, amount_to_repay, start_date, cancelled_at, created_at, updated_at, next_schedule_position)
            VALUES (@id, @creditor, @name, @currency, @total, '2026-10-15', @cancelled, @created, @created, @count);
            INSERT INTO debts.loan_schedule_items (loan_id, position, due_date, amount, is_executed)
            SELECT @id, p, (DATE '2026-10-15' + make_interval(months => p))::date, @monthly, false FROM generate_series(0, @count - 1) AS p;
            """,
            ("id", loanId), ("creditor", creditorId), ("name", name), ("currency", currencyId), ("total", monthly * count),
            ("cancelled", cancelledAt), ("created", T0.AddMinutes(minutes)), ("count", count), ("monthly", monthly));
        foreach (var operationId in paymentOperationIds)
        {
            await ExecAsync(connection,
                "INSERT INTO debts.loan_payments (loan_id, operation_id, created_at) VALUES (@loan, @op, @t)",
                ("loan", loanId), ("op", operationId), ("t", T0));
        }
    }

    [Fact]
    public async Task Up_OnOldData_KeepsNamesAmountsSchedulesPaymentsAndRemaining_ForClosedLoansAndADeactivatedCreditor()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m, name: "Основной");
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");
        var currency = wallet.CurrencyId;
        var paidA = await CreateExpenseAsync(wallet.Id, currency, typeId, 300m);
        var paidC = await CreateExpenseAsync(wallet.Id, currency, typeId, 50m);
        var paidD = await CreateExpenseAsync(wallet.Id, currency, typeId, 100m);
        var bank = Guid.NewGuid();
        var deactivated = Guid.NewGuid();
        var (loanA, loanB, loanC, loanD, debtId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await Fixture.OpenConnectionAsync();

        string before;
        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            await InsertCreditorAsync(connection, bank, "Сбербанк", isActive: true);
            await InsertCreditorAsync(connection, deactivated, "Альфа-Банк", isActive: false);
            await InsertLoanAsync(connection, loanA, bank, "Ипотека", currency, 300m, 3, null, 1, paidA);
            await InsertLoanAsync(connection, loanB, bank, "Автокредит", currency, 500m, 2, null, 2);
            await InsertLoanAsync(connection, loanC, deactivated, "Рассрочка", currency, 200m, 1, T0.AddDays(1), 3, paidC);
            await InsertLoanAsync(connection, loanD, deactivated, "Карта", currency, 100m, 1, null, 4, paidD);
            await ExecAsync(connection,
                """
                INSERT INTO debts.debts (id, creditor_id, name, currency_id, original_amount, start_date, created_at, updated_at)
                VALUES (@id, @creditor, 'Старый долг', @currency, 700, '2026-01-01', @t, @t)
                """,
                ("id", debtId), ("creditor", deactivated), ("currency", currency), ("t", T0));
            before = await LoanDataAsync(connection);
        }
        finally
        {
            await MigrateDebtsAsync();
        }

        (await LoanDataAsync(connection)).Should().Be(before, "amounts, schedules and payments are not touched");
        (await TextAsync(connection, "SELECT string_agg(id || ':' || creditor_name, ',' ORDER BY created_at) FROM debts.loans"))
            .Should().Be($"{loanA}:Сбербанк,{loanB}:Сбербанк,{loanC}:Альфа-Банк,{loanD}:Альфа-Банк",
                "every loan gets its creditor's name, cancelled ones and those of a deactivated creditor included");
        (await TextAsync(connection, "SELECT to_regclass('debts.creditors')::text")).Should().BeNull("the dictionary is dropped");
        (await ColumnExistsAsync(connection, "loans", "creditor_id")).Should().BeFalse();
        (await TextAsync(connection, "SELECT creditor_id || ':' || creditor_name FROM debts.debts"))
            .Should().Be($"{deactivated}:Альфа-Банк", "the legacy debt keeps its row, its old id and a copy of the name");
        (await ScalarBoolAsync(connection,
            "SELECT EXISTS (SELECT 1 FROM pg_constraint WHERE conname IN ('fk_debts_creditor', 'fk_loans_creditor'))")).Should().BeFalse();

        var a = await Client.GetLoanAsync(loanA);
        (a.CreditorName, a.Status, a.AmountToRepay.Amount, a.PaidAmount.Amount, a.RemainingAmount.Amount)
            .Should().Be(("Сбербанк", "Active", "900", "300", "600"));
        a.Schedule.Select(x => (x.Amount.Amount, x.PaidAmount.Amount)).Should().Equal(("300", "300"), ("300", "0"), ("300", "0"));
        var c = await Client.GetLoanAsync(loanC);
        (c.CreditorName, c.Status, c.PaidAmount.Amount).Should().Be(("Альфа-Банк", "Cancelled", "50"));
        var d = await Client.GetLoanAsync(loanD);
        (d.CreditorName, d.Status, d.RemainingAmount.Amount).Should().Be(("Альфа-Банк", "Repaid", "0"));

        var names = await (await Client.GetAsync("/api/v1/loans/creditor-names")).ReadAsync<CreditorNames>();
        names.Data.Should().Equal("Альфа-Банк", "Сбербанк");
        var filtered = await (await Client.GetAsync("/api/v1/loans?creditorName=%20%D1%81%D0%B1%D0%B5%D1%80%D0%B1%D0%B0%D0%BD%D0%BA%20")).ReadAsync<LoanPage>();
        filtered.Data.Select(x => x.Id).Should().BeEquivalentTo([loanA, loanB], "the filter ignores case and edge spaces");
    }

    [Fact]
    public async Task Up_WithACreditorNameThatFailsTheCheck_FailsAndRollsBack_ChangingNothing()
    {
        await AuthenticateAsync();
        var currency = Guid.NewGuid();
        var blank = Guid.NewGuid();
        var good = Guid.NewGuid();
        var (loanBlank, loanGood) = (Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            await InsertCreditorAsync(connection, blank, "   ", isActive: true);
            await InsertCreditorAsync(connection, good, "Банк", isActive: true);
            await InsertLoanAsync(connection, loanBlank, blank, "Кредит", currency, 100m, 1, null, 1);
            await InsertLoanAsync(connection, loanGood, good, "Кредит 2", currency, 100m, 1, null, 2);

            (await FluentActions.Awaiting(() => MigrateDebtsAsync()).Should().ThrowAsync<Exception>())
                .Which.ToString().Should().Contain("LoanCreditorName: 1 loan(s) without a valid creditor name");

            (await TextAsync(connection, "SELECT to_regclass('debts.creditors')::text")).Should().Be("debts.creditors");
            (await ColumnExistsAsync(connection, "loans", "creditor_id")).Should().BeTrue("the failed migration is rolled back");
            (await ColumnExistsAsync(connection, "loans", "creditor_name")).Should().BeFalse();
            (await ScalarBoolAsync(connection,
                "SELECT EXISTS (SELECT 1 FROM debts.__ef_migrations_history WHERE migration_id LIKE '%_LoanCreditorName')")).Should().BeFalse();

            await ExecAsync(connection, "UPDATE debts.creditors SET name = 'Исправлено' WHERE id = @id", ("id", blank));
        }
        finally
        {
            await MigrateDebtsAsync();
        }

        (await Client.GetLoanAsync(loanBlank)).CreditorName.Should().Be("Исправлено", "after the data is fixed the migration passes");
        (await Client.GetLoanAsync(loanGood)).CreditorName.Should().Be("Банк");
    }

    [Fact]
    public async Task Down_RebuildsTheDictionaryFromTheNames_AndUpRestoresThem()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 0m, name: "Основной");
        var first = await Client.CreateLoanAsync("Банк", wallet.CurrencyId, 100m);
        var second = await Client.CreateLoanAsync("Банк", wallet.CurrencyId, 200m);
        var other = await Client.CreateLoanAsync("Магазин", wallet.CurrencyId, 300m);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            (await TextAsync(connection,
                """
                SELECT string_agg(l.name || ':' || c.name || ':' || c.is_active, ',' ORDER BY l.created_at)
                FROM debts.loans l JOIN debts.creditors c ON c.id = l.creditor_id
                """)).Should().Be("Кредит:Банк:true,Кредит:Банк:true,Кредит:Магазин:true");
            (await TextAsync(connection, "SELECT count(*)::text FROM debts.creditors")).Should().Be("2", "one creditor per name");
        }
        finally
        {
            await MigrateDebtsAsync();
        }

        (await Client.GetLoanAsync(first.Id)).CreditorName.Should().Be("Банк");
        (await Client.GetLoanAsync(second.Id)).CreditorName.Should().Be("Банк");
        (await Client.GetLoanAsync(other.Id)).CreditorName.Should().Be("Магазин");
    }

    /// <summary>
    /// Review of #140: Down with a legacy debt — its creditor comes back with the old id and the copied name, a loan of the same
    /// name reuses it, fk_debts_creditor is restored and the copy column is removed; the next Up keeps every name.
    /// </summary>
    [Fact]
    public async Task Down_WithALegacyDebt_RestoresItsCreditorWithTheOldId_AndTheLoanReusesIt()
    {
        await AuthenticateAsync();
        var currency = Guid.NewGuid();
        var (legacyCreditor, bank) = (Guid.NewGuid(), Guid.NewGuid());
        var (loanOfLegacy, loanOfBank, debtId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateDebtsAsync(DebtsPrevious);
        try
        {
            await InsertCreditorAsync(connection, legacyCreditor, "Альфа-Банк", isActive: false);
            await InsertCreditorAsync(connection, bank, "Сбербанк", isActive: true);
            await InsertLoanAsync(connection, loanOfLegacy, legacyCreditor, "Рассрочка", currency, 200m, 1, null, 1);
            await InsertLoanAsync(connection, loanOfBank, bank, "Ипотека", currency, 300m, 2, null, 2);
            await ExecAsync(connection,
                """
                INSERT INTO debts.debts (id, creditor_id, name, currency_id, original_amount, start_date, created_at, updated_at)
                VALUES (@id, @creditor, 'Старый долг', @currency, 700, '2026-01-01', @t, @t)
                """,
                ("id", debtId), ("creditor", legacyCreditor), ("currency", currency), ("t", T0));
            var before = await LoanDataAsync(connection);

            await MigrateDebtsAsync();
            await MigrateDebtsAsync(DebtsPrevious);

            (await LoanDataAsync(connection)).Should().Be(before, "Up and Down touch only the creditor of a loan");
            (await TextAsync(connection, "SELECT name FROM debts.creditors WHERE id = @id".Replace("@id", $"'{legacyCreditor}'")))
                .Should().Be("Альфа-Банк", "the creditor of the legacy debt keeps its id");
            (await TextAsync(connection,
                """
                SELECT string_agg(l.name || ':' || c.name || ':' || (c.id = l.creditor_id), ',' ORDER BY l.created_at)
                FROM debts.loans l JOIN debts.creditors c ON c.id = l.creditor_id
                """)).Should().Be("Рассрочка:Альфа-Банк:true,Ипотека:Сбербанк:true");
            (await TextAsync(connection, $"SELECT creditor_id::text FROM debts.loans WHERE id = '{loanOfLegacy}'"))
                .Should().Be(legacyCreditor.ToString(), "a loan with the name of the legacy debt's creditor reuses that creditor");
            (await TextAsync(connection, "SELECT count(*)::text FROM debts.creditors")).Should().Be("2");
            (await TextAsync(connection, $"SELECT creditor_id::text FROM debts.debts WHERE id = '{debtId}'")).Should().Be(legacyCreditor.ToString());
            (await ColumnExistsAsync(connection, "debts", "creditor_name")).Should().BeFalse();
            (await ColumnExistsAsync(connection, "loans", "creditor_name")).Should().BeFalse();
            (await TextAsync(connection,
                "SELECT string_agg(conname, ',' ORDER BY conname) FROM pg_constraint WHERE conname IN ('fk_debts_creditor', 'fk_loans_creditor')"))
                .Should().Be("fk_debts_creditor,fk_loans_creditor");
        }
        finally
        {
            await MigrateDebtsAsync();
        }

        (await TextAsync(connection, "SELECT string_agg(name || ':' || creditor_name, ',' ORDER BY created_at) FROM debts.loans"))
            .Should().Be("Рассрочка:Альфа-Банк,Ипотека:Сбербанк");
        (await TextAsync(connection, $"SELECT creditor_name FROM debts.debts WHERE id = '{debtId}'")).Should().Be("Альфа-Банк");
    }

    private sealed record CreditorNames(List<string> Data);
}

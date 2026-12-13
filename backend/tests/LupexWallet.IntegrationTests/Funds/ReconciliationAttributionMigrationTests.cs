using FluentAssertions;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Release blocker #97: the add-only migration ReconciliationAttribution on rows of the R3 shape — the initial reserve of an
/// account of a fund with legacy plans is its allocation minus what executions reserved since the cutoff; a fund without
/// legacy plans keeps 0; an existing reconciliation keeps its id and executed amount, which becomes its reconciled part.
/// A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class ReconciliationAttributionMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Previous = "20261212234258_FundStrategiesAndContributions";
    private const string BeforeR3 = "20261206192340_AddFundReservePlans";
    private static readonly DateTimeOffset T0 = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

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

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task Up_sets_the_initial_reserve_and_the_reconciled_part_without_touching_existing_rows()
    {
        await AuthenticateAsync();
        var legacyFund = Guid.NewGuid();
        var newFund = Guid.NewGuid();
        var currency = Guid.NewGuid();
        var wallet = Guid.NewGuid();
        var account = Guid.NewGuid();
        var plan = Guid.NewGuid();
        var reconciliation = Guid.NewGuid();
        var execution = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(Previous);
        try
        {
            await ExecAsync(connection,
                """
                INSERT INTO funds.funds (id, name, target_amount, currency_id, status, created_at, updated_at)
                VALUES (@legacy, 'Отпуск', 1000, @currency, 'Active', @t, @t), (@new, 'Новый', 1000, @currency, 'Active', @t, @t);
                INSERT INTO funds.fund_allocations (fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
                VALUES (@legacy, @wallet, @account, @currency, 150, @t, @t), (@new, @wallet, @account, @currency, 80, @t, @t);
                INSERT INTO funds.fund_reserve_plans (id, fund_id, account_id, currency_id, amount, frequency, start_date, revision,
                    effective_from, tracking_start, reconcile_on_tracking_start, created_at, updated_at)
                VALUES (@plan, @legacy, @account, @currency, 100, 'Monthly', '2026-11-13', 1, '2026-12-13', '2026-12-13', true, @t, @t);
                INSERT INTO funds.fund_contribution_executions (id, fund_id, schedule_id, schedule_kind, revision, original_date,
                    account_id, currency_id, planned_amount, executed_amount, is_reconciliation, remainder_cancelled, created_at, updated_at)
                VALUES (@reconciliation, @legacy, @plan, 'ReservePlan', 1, '2026-12-13', @account, @currency, 100, 30, true, false, @t, @t),
                       (@execution, @legacy, @plan, 'ReservePlan', 1, '2027-01-13', @account, @currency, 100, 50, false, false, @t, @t);
                """,
                ("legacy", legacyFund), ("new", newFund), ("currency", currency), ("wallet", wallet), ("account", account),
                ("plan", plan), ("reconciliation", reconciliation), ("execution", execution), ("t", T0));
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await ScalarAsync(connection, "SELECT initial_amount FROM funds.fund_allocations WHERE fund_id = @f", ("f", legacyFund)))
            .Should().Be(100m, "150 now − 50 reserved by an execution after the cutoff");
        (await ScalarAsync(connection, "SELECT initial_amount FROM funds.fund_allocations WHERE fund_id = @f", ("f", newFund)))
            .Should().Be(0m, "a fund without legacy plans has nothing to reconcile");
        (await ScalarAsync(connection, "SELECT amount FROM funds.fund_allocations WHERE fund_id = @f", ("f", legacyFund)))
            .Should().Be(150m, "allocations are not changed");
        (await ScalarAsync(connection, "SELECT reconciled_amount FROM funds.fund_contribution_executions WHERE id = @id", ("id", reconciliation)))
            .Should().Be(30m);
        (await ScalarAsync(connection, "SELECT executed_amount FROM funds.fund_contribution_executions WHERE id = @id", ("id", reconciliation)))
            .Should().Be(30m);
        (await ScalarAsync(connection, "SELECT reconciled_amount FROM funds.fund_contribution_executions WHERE id = @id", ("id", execution)))
            .Should().Be(0m);
    }

    /// <summary>
    /// Release blocker #103: production goes from a schema before R3 straight to the latest one — R3
    /// (FundStrategiesAndContributions) and the fixing migrations of #97 run in one go, with no reserve, release or execution
    /// in between. Then the initial reserve is exactly the allocation on the cutoff, on every account of a fund with legacy
    /// plans; nothing is approximated (no execution exists yet to subtract).
    /// </summary>
    [Fact]
    public async Task R3_and_the_fixing_migrations_in_one_go_set_the_initial_reserve_exactly_to_the_allocation_at_the_cutoff()
    {
        await AuthenticateAsync();
        var legacyFund = Guid.NewGuid();
        var planlessFund = Guid.NewGuid();
        var currency = Guid.NewGuid();
        var otherCurrency = Guid.NewGuid();
        var wallet = Guid.NewGuid();
        var account = Guid.NewGuid();
        var otherAccount = Guid.NewGuid();
        var plan = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(BeforeR3);
        try
        {
            await ExecAsync(connection,
                """
                INSERT INTO funds.funds (id, name, target_amount, currency_id, status, created_at, updated_at)
                VALUES (@legacy, 'Отпуск', 1000, @currency, 'Active', @t, @t), (@planless, 'Без плана', 1000, @currency, 'Active', @t, @t);
                INSERT INTO funds.fund_allocations (fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
                VALUES (@legacy, @wallet, @account, @currency, 150.25, @t, @t),
                       (@legacy, @wallet, @other_account, @other_currency, 70, @t, @t),
                       (@planless, @wallet, @account, @currency, 80, @t, @t);
                INSERT INTO funds.fund_reserve_plans (id, fund_id, account_id, currency_id, amount, frequency, start_date, created_at, updated_at)
                VALUES (@plan, @legacy, @account, @currency, 100, 'Monthly', '2026-11-13', @t, @t);
                """,
                ("legacy", legacyFund), ("planless", planlessFund), ("currency", currency), ("other_currency", otherCurrency),
                ("wallet", wallet), ("account", account), ("other_account", otherAccount), ("plan", plan), ("t", T0));
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await ScalarAsync(connection, "SELECT initial_amount FROM funds.fund_allocations WHERE fund_id = @f AND account_id = @a",
                ("f", legacyFund), ("a", account)))
            .Should().Be(150.25m, "the allocation at the cutoff, exactly");
        (await ScalarAsync(connection, "SELECT initial_amount FROM funds.fund_allocations WHERE fund_id = @f AND account_id = @a",
                ("f", legacyFund), ("a", otherAccount)))
            .Should().Be(70m, "every account of the fund keeps its own initial fact");
        (await ScalarAsync(connection, "SELECT initial_amount FROM funds.fund_allocations WHERE fund_id = @f", ("f", planlessFund)))
            .Should().Be(0m, "a fund without legacy plans has nothing to reconcile");
        (await ScalarAsync(connection, "SELECT reconcile_on_tracking_start FROM funds.fund_reserve_plans WHERE id = @p", ("p", plan)))
            .Should().Be(true);
        (await ScalarAsync(connection, "SELECT count(*) FROM funds.fund_contribution_executions WHERE fund_id = @f", ("f", legacyFund)))
            .Should().Be(0L, "no execution exists before the release — nothing is subtracted");
        (await ScalarAsync(connection, "SELECT amount FROM funds.fund_allocations WHERE fund_id = @f AND account_id = @a",
                ("f", legacyFund), ("a", account)))
            .Should().Be(150.25m, "allocations are not changed");
    }
}

using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Wallets.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// Migration "wallet → one account" (Wallets migration AddAccounts, SQL in <see cref="WalletsToAccountsTransfer"/>;
/// ADR-0012 М5, ADR-0013 §2; docs/PROGRESS.md, stage 2, section 3). Wallets are seeded in the pre-stage-2 shape
/// (legacy columns filled, no account; the NOT NULL of display_currency_id is lifted for the seed and restored),
/// the SQL runs twice, and the tables are checked: one account per wallet with id = wallet id, the same
/// currency, balances and start date, display currency = wallet currency, no duplicates on a repeated run.
/// </summary>
public sealed class WalletsToAccountsTransferTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static async Task ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    // ADR-0032 (#156): the legacy shapes predate the primary account — its NOT NULL and FK are lifted for the seed and restored.
    private const string LiftPrimaryAccount =
        "ALTER TABLE wallets.wallets DROP CONSTRAINT fk_wallets_primary_account; " +
        "ALTER TABLE wallets.wallets ALTER COLUMN primary_account_id DROP NOT NULL";

    private const string RestorePrimaryAccount =
        "UPDATE wallets.wallets SET primary_account_id = id WHERE primary_account_id IS NULL; " +
        "ALTER TABLE wallets.wallets ALTER COLUMN primary_account_id SET NOT NULL; " +
        "ALTER TABLE wallets.wallets ADD CONSTRAINT fk_wallets_primary_account FOREIGN KEY (id, primary_account_id, display_currency_id) " +
        "REFERENCES wallets.accounts (wallet_id, id, currency_id) DEFERRABLE INITIALLY DEFERRED";

    private static async Task InsertLegacyWalletAsync(
        NpgsqlConnection connection, Guid id, Guid currencyId, decimal initial, decimal current, DateOnly start, bool isArchived,
        bool isPrimary, DateTimeOffset createdAt, Guid? displayCurrencyId = null)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO wallets.wallets
                (id, name, wallet_type_id, purpose_description, currency_id, initial_balance_amount, current_balance_amount,
                 accounting_start_date, include_in_total, is_primary, is_archived, display_order, color, icon, created_at,
                 updated_at, display_currency_id)
            VALUES (@id, 'Legacy', @type, NULL, @currency, @initial, @current, @start, TRUE, @primary, @archived, 0, NULL, NULL,
                    @created, @created, @display)
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("type", Guid.NewGuid());
        command.Parameters.AddWithValue("currency", currencyId);
        command.Parameters.AddWithValue("initial", initial);
        command.Parameters.AddWithValue("current", current);
        command.Parameters.AddWithValue("start", start);
        command.Parameters.AddWithValue("primary", isPrimary);
        command.Parameters.AddWithValue("archived", isArchived);
        command.Parameters.AddWithValue("created", createdAt);
        command.Parameters.AddWithValue("display", (object?)displayCurrencyId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record AccountRow(
        Guid Id, Guid WalletId, Guid CurrencyId, decimal Initial, decimal Current, DateOnly Start, bool IsArchived, DateTimeOffset CreatedAt);

    private static async Task<List<AccountRow>> ReadAccountsAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, wallet_id, currency_id, initial_balance_amount, current_balance_amount, accounting_start_date, is_archived, created_at
            FROM wallets.accounts ORDER BY created_at
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<AccountRow>();
        while (await reader.ReadAsync())
        {
            rows.Add(new AccountRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetDecimal(3), reader.GetDecimal(4),
                reader.GetFieldValue<DateOnly>(5), reader.GetBoolean(6), reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return rows;
    }

    [Fact]
    public async Task Transfer_CreatesOneAccountPerLegacyWalletWithTheWalletId_AndIsIdempotent()
    {
        var eur = Guid.NewGuid();
        var usd = Guid.NewGuid();
        var primaryId = Guid.NewGuid();
        var archivedId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 1, 10, 9, 0, 0, TimeSpan.Zero);

        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();

        // Pre-stage-2 shape: display_currency_id did not exist — lift NOT NULL for the seed, restore it below.
        await ExecAsync(connection, "ALTER TABLE wallets.wallets ALTER COLUMN display_currency_id DROP NOT NULL");
        await ExecAsync(connection, LiftPrimaryAccount);
        try
        {
            await InsertLegacyWalletAsync(connection, primaryId, eur, 1000m, 1234.56789012m, new DateOnly(2025, 1, 1), false, true, t0);
            await InsertLegacyWalletAsync(connection, archivedId, usd, -5m, 0m, new DateOnly(2025, 6, 1), true, false, t0.AddMinutes(1));

            await ExecAsync(connection, WalletsToAccountsTransfer.Sql);
            await ExecAsync(connection, WalletsToAccountsTransfer.Sql);
        }
        finally
        {
            await ExecAsync(connection, "UPDATE wallets.wallets SET display_currency_id = currency_id WHERE display_currency_id IS NULL");
            await ExecAsync(connection, "ALTER TABLE wallets.wallets ALTER COLUMN display_currency_id SET NOT NULL");
            await ExecAsync(connection, RestorePrimaryAccount);
        }

        var accounts = await ReadAccountsAsync(connection);
        accounts.Should().BeEquivalentTo(
        [
            new AccountRow(primaryId, primaryId, eur, 1000m, 1234.56789012m, new DateOnly(2025, 1, 1), false, t0),
            new AccountRow(archivedId, archivedId, usd, -5m, 0m, new DateOnly(2025, 6, 1), false, t0.AddMinutes(1)),
        ], options => options.WithStrictOrdering(), "a repeated run adds nothing; the archive flag stays on the wallet");

        await using var check = new NpgsqlCommand(
            "SELECT count(*) FROM wallets.wallets WHERE display_currency_id IS DISTINCT FROM currency_id", connection);
        ((long)(await check.ExecuteScalarAsync())!).Should().Be(0, "display currency = the legacy wallet currency");

        await using var legacy = new NpgsqlCommand(
            "SELECT current_balance_amount FROM wallets.wallets WHERE id = @id", connection);
        legacy.Parameters.AddWithValue("id", primaryId);
        ((decimal)(await legacy.ExecuteScalarAsync())!).Should().Be(1234.56789012m, "legacy columns are kept, nothing is deleted");
    }

    [Fact]
    public async Task Transfer_SkipsWalletsThatAlreadyHaveAccountsOrNoLegacyCurrency()
    {
        var walletWithAccount = Guid.NewGuid();
        var newStyleWallet = Guid.NewGuid();
        var eur = Guid.NewGuid();
        var gbp = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 2, 1, 9, 0, 0, TimeSpan.Zero);

        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();

        await ExecAsync(connection, LiftPrimaryAccount);
        List<AccountRow> accounts;
        try
        {
            await InsertLegacyWalletAsync(connection, walletWithAccount, eur, 10m, 10m, new DateOnly(2025, 1, 1), false, false, t0, displayCurrencyId: eur);
            // The account of the legacy wallet changed its currency later (deprecated PUT /currency) — a re-run must not add a second one.
            await ExecAsync(
                connection,
                """
                INSERT INTO wallets.accounts (id, wallet_id, currency_id, initial_balance_amount, current_balance_amount, accounting_start_date, is_archived, created_at)
                VALUES (@id, @id, @gbp, 10, 10, '2025-01-01', FALSE, @created)
                """,
                ("id", walletWithAccount), ("gbp", gbp), ("created", t0));

            // A wallet created after the migration: legacy columns are empty.
            await ExecAsync(
                connection,
                """
                INSERT INTO wallets.wallets (id, name, wallet_type_id, accounting_start_date, include_in_total, is_primary, is_archived,
                                             display_order, created_at, updated_at, display_currency_id)
                VALUES (@id, 'New', @type, '2026-01-01', TRUE, FALSE, FALSE, 0, @created, @created, @eur)
                """,
                ("id", newStyleWallet), ("type", Guid.NewGuid()), ("created", t0), ("eur", eur));

            await ExecAsync(connection, WalletsToAccountsTransfer.Sql);
            accounts = await ReadAccountsAsync(connection);
        }
        finally
        {
            // These legacy shapes cannot hold a primary account (a display currency without an account, a wallet without one).
            await ExecAsync(connection, "DELETE FROM wallets.accounts; DELETE FROM wallets.wallets;");
            await ExecAsync(connection, RestorePrimaryAccount);
        }

        accounts.Should().ContainSingle().Which.CurrencyId.Should().Be(gbp);
    }
}

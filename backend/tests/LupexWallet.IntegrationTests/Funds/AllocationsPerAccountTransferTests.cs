using FluentAssertions;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Migration AllocationsPerAccount (stage 2; ADR-0012 М3, М8; ADR-0013 §2): the data transfer
/// <see cref="AllocationsPerAccountTransfer"/> on rows in the pre-stage-2 shape (account_id/currency_id empty) — account
/// = the wallet's id, currency = the fund currency, rows already filled are left as they are, a second run changes
/// nothing. The old shape is recreated inside a transaction that is rolled back, so the schema stays as migrated.
/// Also the account-level ports Funds implements for Wallets and Operations (К8, К2 = Б).
/// </summary>
public sealed class AllocationsPerAccountTransferTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    private static async Task ExecAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<(Guid? AccountId, Guid? CurrencyId)>> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, Guid id)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(Guid?, Guid?)>();
        while (await reader.ReadAsync())
        {
            rows.Add((
                reader.IsDBNull(0) ? null : reader.GetGuid(0),
                reader.FieldCount > 1 && !reader.IsDBNull(1) ? reader.GetGuid(1) : null));
        }

        return rows;
    }

    private static Task InsertFundAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid id, Guid currencyId, string status = "Active") =>
        ExecAsync(
            connection, transaction,
            """
            INSERT INTO funds.funds (id, name, target_amount, currency_id, status, created_at, updated_at, closed_at)
            VALUES (@id, 'Фонд', 1000, @currency, @status, @t, @t, CASE WHEN @status = 'Closed' THEN @t END)
            """,
            ("id", id), ("currency", currencyId), ("status", status), ("t", T0));

    [Fact]
    public async Task Transfer_FillsAccountAndCurrencyFromTheWalletAndTheFund_KeepsFilledRows_AndIsIdempotent()
    {
        var currencyId = Guid.NewGuid();
        var otherCurrencyId = Guid.NewGuid();
        var fundId = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        var allocationId = Guid.NewGuid();
        var filledAllocationId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var spendingId = Guid.NewGuid();

        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        // The pre-stage-2 shape: the new columns empty (and the keys of issue #46, which include account_id, not there yet).
        await ExecAsync(connection, transaction,
            """
            ALTER TABLE funds.fund_linked_releases DROP CONSTRAINT fk_fund_linked_releases_allocation;
            ALTER TABLE funds.fund_allocations DROP CONSTRAINT pk_fund_allocations;
            ALTER TABLE funds.fund_linked_releases DROP CONSTRAINT pk_fund_linked_releases;
            ALTER TABLE funds.fund_allocations ALTER COLUMN account_id DROP NOT NULL, ALTER COLUMN currency_id DROP NOT NULL;
            ALTER TABLE funds.fund_linked_releases ALTER COLUMN account_id DROP NOT NULL, ALTER COLUMN allocation_id DROP NOT NULL,
                ALTER COLUMN source_account_id DROP NOT NULL, ALTER COLUMN source_amount DROP NOT NULL, ALTER COLUMN rate_kind DROP NOT NULL;
            ALTER TABLE funds.fund_spendings ALTER COLUMN account_id DROP NOT NULL, ALTER COLUMN currency_id DROP NOT NULL;
            """);
        await InsertFundAsync(connection, transaction, fundId, currencyId);
        await ExecAsync(connection, transaction,
            """
            INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, amount, created_at, updated_at)
            VALUES (@id, @fund, @wallet, 400, @t, @t);
            INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
            VALUES (@filled, @fund, @wallet, @otherAccount, @otherCurrency, 50, @t, @t);
            INSERT INTO funds.fund_linked_releases (id, fund_id, wallet_id, operation_id, amount, created_at, updated_at)
            VALUES (@release, @fund, @wallet, @operation, 100, @t, @t);
            INSERT INTO funds.fund_spendings (id, fund_id, operation_id, wallet_id, amount, spending_date, created_at)
            VALUES (@spending, @fund, @operation, @wallet, 100, '2026-11-01', @t);
            """,
            ("id", allocationId), ("filled", filledAllocationId), ("fund", fundId), ("wallet", walletId),
            ("otherAccount", otherAccountId), ("otherCurrency", otherCurrencyId), ("release", releaseId),
            ("spending", spendingId), ("operation", Guid.NewGuid()), ("t", T0));

        await ExecAsync(connection, transaction, AllocationsPerAccountTransfer.Sql);
        await ExecAsync(connection, transaction, AllocationsPerAccountTransfer.Sql);

        (await ReadAsync(connection, transaction, "SELECT account_id, currency_id FROM funds.fund_allocations WHERE id = @id", allocationId))
            .Should().Equal((walletId, currencyId));
        (await ReadAsync(connection, transaction, "SELECT account_id, currency_id FROM funds.fund_allocations WHERE id = @id", filledAllocationId))
            .Should().Equal((otherAccountId, otherCurrencyId));
        (await ReadAsync(connection, transaction, "SELECT account_id FROM funds.fund_linked_releases WHERE id = @id", releaseId))
            .Should().Equal(((Guid?)walletId, (Guid?)null));
        (await ReadAsync(connection, transaction, "SELECT account_id, currency_id FROM funds.fund_spendings WHERE id = @id", spendingId))
            .Should().Equal((walletId, currencyId));
        // wallet_id is kept.
        (await ReadAsync(connection, transaction, "SELECT wallet_id, NULL::uuid FROM funds.fund_allocations WHERE id = @id", allocationId))
            .Should().Equal(((Guid?)walletId, (Guid?)null));

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task AccountPorts_SeeOnlyNonZeroAllocationsOfActiveFunds()
    {
        var currencyId = Guid.NewGuid();
        var activeFund = Guid.NewGuid();
        var closedFund = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var reservedAccount = Guid.NewGuid();
        var releasedAccount = Guid.NewGuid();
        var closedFundAccount = Guid.NewGuid();

        await using (var connection = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await InsertFundAsync(connection, null, activeFund, currencyId);
            await InsertFundAsync(connection, null, closedFund, currencyId, status: "Closed");
            await ExecAsync(connection, null,
                """
                INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at) VALUES
                    (gen_random_uuid(), @active, @wallet, @reserved, @currency, 70, @t, @t),
                    (gen_random_uuid(), @active, @wallet, @released, @currency, 0, @t, @t),
                    (gen_random_uuid(), @closed, @wallet, @closedAccount, @currency, 30, @t, @t);
                """,
                ("active", activeFund), ("closed", closedFund), ("wallet", walletId), ("reserved", reservedAccount),
                ("released", releasedAccount), ("closedAccount", closedFundAccount), ("currency", currencyId), ("t", T0));
        }

        using var scope = Fixture.Factory.Services.CreateScope();
        var probe = scope.ServiceProvider.GetRequiredService<IAccountReservationProbe>();
        (await probe.HasActiveReservationsAsync(new AccountId(reservedAccount), CancellationToken.None)).Should().BeTrue();
        (await probe.HasActiveReservationsAsync(new AccountId(releasedAccount), CancellationToken.None)).Should().BeFalse();
        (await probe.HasActiveReservationsAsync(new AccountId(closedFundAccount), CancellationToken.None)).Should().BeFalse();

        var source = scope.ServiceProvider.GetRequiredService<IAccountReservedAmountSource>();
        var currency = new CurrencyId(currencyId);
        var free = await source.GetFreeAsync(
            new WalletId(walletId),
            [
                new ReserveCoverageAccount(new AccountId(reservedAccount), currency, 100m, true),
                new ReserveCoverageAccount(new AccountId(releasedAccount), currency, 100m, true),
                new ReserveCoverageAccount(new AccountId(closedFundAccount), currency, 100m, true),
            ],
            CancellationToken.None);
        free.Free[new AccountId(reservedAccount)].Should().Be(30m);
        free.Free[new AccountId(releasedAccount)].Should().Be(100m);
        free.Free[new AccountId(closedFundAccount)].Should().Be(100m, "a closed fund holds no reserve");
    }
}

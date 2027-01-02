using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Wallets.Infrastructure;
using LupexWallet.Wallets.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// Migration PrimaryAccount (ADR-0032 §5, issue #156) on PostgreSQL. Wallets and accounts are created over HTTP, the Wallets
/// schema is rolled back to AddAccounts, the old state (an independent display currency, archived accounts) is produced with
/// SQL and the migration is applied again. Cases: the active account in the former display currency, no account in it (the
/// original account with the wallet id first, then created_at and id), an archived original account, a wallet without an
/// active account (stops before writing and lists the wallet ids), the currency-change report and Down. A test always leaves
/// the database migrated to the latest version.
/// </summary>
public sealed class PrimaryAccountMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Previous = "20261202142434_AddAccounts";

    private async Task MigrateWalletsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WalletsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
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

    private static async Task<(Guid? PrimaryAccountId, Guid DisplayCurrencyId)> ReadWalletAsync(NpgsqlConnection connection, Guid walletId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT primary_account_id, display_currency_id FROM wallets.wallets WHERE id = @w", connection);
        command.Parameters.AddWithValue("w", walletId);
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        return (reader.IsDBNull(0) ? null : reader.GetGuid(0), reader.GetGuid(1));
    }

    private static async Task<Guid> ReadDisplayCurrencyAsync(NpgsqlConnection connection, Guid walletId)
    {
        await using var command = new NpgsqlCommand("SELECT display_currency_id FROM wallets.wallets WHERE id = @w", connection);
        command.Parameters.AddWithValue("w", walletId);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<bool> PrimaryColumnExistsAsync(NpgsqlConnection connection) =>
        await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'wallets' AND table_name = 'wallets' AND column_name = 'primary_account_id'") == 1;

    private async Task<Guid> NewCurrencyAsync() =>
        (await Client.CreateCurrencyAsync("P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Тест")).Id;

    private async Task<(Guid Account, Guid Currency)> AddAccountAsync(Guid walletId)
    {
        var code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var currency = await Client.CreateCurrencyAsync(code, "Тест");
        var response = await Client.PostAsJsonAsync($"/api/v1/wallets/{walletId}/accounts", new { CurrencyCode = code, InitialBalanceAmount = "5" });
        await response.EnsureSuccessWithBodyAsync();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), currency.Id);
    }

    private static async Task<List<(Guid Wallet, Guid Old, Guid New, Guid Account)>> ReportAsync(NpgsqlConnection connection)
    {
        var rows = new List<(Guid, Guid, Guid, Guid)>();
        await using var command = new NpgsqlCommand(PrimaryAccount.CurrencyChangeReportSql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetGuid(0), reader.GetGuid(2), reader.GetGuid(3), reader.GetGuid(4)));
        }

        return rows;
    }

    [Fact]
    public async Task Up_chooses_the_account_of_the_former_currency_else_the_first_active_one_and_reports_currency_changes()
    {
        await AuthenticateAsync();
        // 1. The former display currency has an active account (an independent choice of the old М14).
        var match = await Client.CreateWalletAsync();
        var (matchUsd, matchUsdCurrency) = await AddAccountAsync(match.Id);
        // 2. No account in the former currency: the original account (wallet id) wins, even against an older one.
        var noMatch = await Client.CreateWalletAsync();
        var (noMatchOther, _) = await AddAccountAsync(noMatch.Id);
        var unusedCurrency = await NewCurrencyAsync();
        // 3. The original account in the former currency is archived: the first created active one (created_at, then id).
        var archived = await Client.CreateWalletAsync();
        var (archivedFirst, archivedFirstCurrency) = await AddAccountAsync(archived.Id);
        var (archivedSecond, _) = await AddAccountAsync(archived.Id);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateWalletsAsync(Previous);
        List<(Guid Wallet, Guid Old, Guid New, Guid Account)> report;
        try
        {
            (await PrimaryColumnExistsAsync(connection)).Should().BeFalse("Down drops the column");
            await ExecAsync(connection,
                """
                UPDATE wallets.wallets SET display_currency_id = @usd WHERE id = @match;
                UPDATE wallets.wallets SET display_currency_id = @unused WHERE id = @noMatch;
                UPDATE wallets.accounts SET created_at = created_at - interval '10 days' WHERE id = @noMatchOther;
                UPDATE wallets.accounts SET is_archived = true WHERE id = @archivedWallet;
                UPDATE wallets.accounts SET created_at = '2026-01-01T00:00:00Z' WHERE id IN (@archivedFirst, @archivedSecond);
                """,
                ("usd", matchUsdCurrency), ("match", match.Id), ("unused", unusedCurrency), ("noMatch", noMatch.Id),
                ("noMatchOther", noMatchOther), ("archivedWallet", archived.Id),
                ("archivedFirst", archivedFirst), ("archivedSecond", archivedSecond));

            report = await ReportAsync(connection);
        }
        finally
        {
            await MigrateWalletsAsync();
        }

        var tieWinner = archivedFirst.CompareTo(archivedSecond) < 0 ? archivedFirst : archivedSecond;
        (await ReadWalletAsync(connection, match.Id)).Should().Be((matchUsd, matchUsdCurrency));
        (await ReadWalletAsync(connection, noMatch.Id)).Should().Be(((Guid?)noMatch.Id, noMatch.CurrencyId));
        (await ReadWalletAsync(connection, archived.Id)).PrimaryAccountId.Should().Be(tieWinner, "same created_at — then by id");

        report.Should().NotContain(r => r.Wallet == match.Id);
        report.Should().ContainSingle(r => r.Wallet == noMatch.Id).Which.Should().Be((noMatch.Id, unusedCurrency, noMatch.CurrencyId, noMatch.Id));
        report.Should().ContainSingle(r => r.Wallet == archived.Id).Which.Account.Should().Be(tieWinner);
        _ = archivedFirstCurrency;

        (await connection.CountAsync(
            "SELECT count(*) FROM pg_constraint WHERE conname = 'fk_wallets_primary_account' AND condeferrable AND condeferred")).Should().Be(1);
        (await connection.CountAsync(
            """
            SELECT count(*) FROM wallets.wallets w
            WHERE NOT EXISTS (SELECT 1 FROM wallets.accounts a
                              WHERE a.id = w.primary_account_id AND a.wallet_id = w.id AND NOT a.is_archived AND a.currency_id = w.display_currency_id)
            """)).Should().Be(0, "every wallet has exactly one active primary account of its currency");
    }

    [Fact]
    public async Task Up_stops_before_writing_when_a_wallet_has_no_active_account_and_lists_its_id()
    {
        await AuthenticateAsync();
        var broken = await Client.CreateWalletAsync();
        var fine = await Client.CreateWalletAsync();
        var unusedCurrency = await NewCurrencyAsync();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateWalletsAsync(Previous);
        try
        {
            await ExecAsync(connection,
                """
                UPDATE wallets.accounts SET is_archived = true WHERE wallet_id = @broken;
                UPDATE wallets.wallets SET display_currency_id = @unused WHERE id = @fine;
                """,
                ("broken", broken.Id), ("fine", fine.Id), ("unused", unusedCurrency));

            var act = () => MigrateWalletsAsync();

            var thrown = (await act.Should().ThrowAsync<Exception>()).Which;
            thrown.ToString().Should().Contain(broken.Id.ToString()).And.Contain("without an active account");
            (await PrimaryColumnExistsAsync(connection)).Should().BeFalse("nothing is written");
            (await ReadDisplayCurrencyAsync(connection, fine.Id)).Should().Be(unusedCurrency, "nothing is written");
            (await connection.CountAsync("SELECT count(*) FROM wallets.accounts WHERE wallet_id = @w", ("w", broken.Id)))
                .Should().Be(1, "no fictitious account is created");
        }
        finally
        {
            await ExecAsync(connection, "UPDATE wallets.accounts SET is_archived = false WHERE wallet_id = @broken", ("broken", broken.Id));
            await MigrateWalletsAsync();
        }

        (await ReadWalletAsync(connection, broken.Id)).PrimaryAccountId.Should().Be(broken.Id);
        (await ReadWalletAsync(connection, fine.Id)).Should().Be(((Guid?)fine.Id, fine.CurrencyId));
    }

    [Fact]
    public async Task Down_keeps_the_wallet_currency_and_Up_again_restores_the_same_primary_account()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var (other, otherCurrency) = await AddAccountAsync(wallet.Id);
        var patch = await Client.PatchAsJsonAsync($"/api/v1/wallets/{wallet.Id}", new
        {
            Name = "Кошелёк", wallet.WalletTypeId, IncludeInTotal = true, DisplayOrder = 0, PrimaryAccountId = other,
        });
        await patch.EnsureSuccessWithBodyAsync();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateWalletsAsync(Previous);
        try
        {
            (await PrimaryColumnExistsAsync(connection)).Should().BeFalse();
            (await connection.CountAsync("SELECT count(*) FROM pg_constraint WHERE conname = 'fk_wallets_primary_account'")).Should().Be(0);
            (await ReadDisplayCurrencyAsync(connection, wallet.Id)).Should().Be(otherCurrency, "the old schema keeps the wallet currency");
            (await connection.CountAsync("SELECT count(*) FROM wallets.accounts WHERE wallet_id = @w", ("w", wallet.Id))).Should().Be(2);
        }
        finally
        {
            await MigrateWalletsAsync();
        }

        (await ReadWalletAsync(connection, wallet.Id)).Should().Be(((Guid?)other, otherCurrency));
    }
}

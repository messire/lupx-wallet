using System.Net;
using System.Text;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Operations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Issue #120: migration AddTransferFee is additive. Transfers written before it (one currency, a conversion at a manual
/// rate, a deleted one) keep every amount, posting, rate, manual-rate flag, id and balance through Down and Up; the new
/// columns are NULL; backend/scripts/issue120-transfer-fee-verify.sql finds no violation before and after. The CHECKs
/// refuse a fee on another kind and an inconsistent fee; Down refuses to drop an existing fee.
/// </summary>
public sealed class TransferFeeMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20261204192349_UnifiedTransactions";

    private async Task MigrateAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static string Script(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "scripts", name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException($"backend/scripts/{name} not found above the test output directory.");
    }

    /// <summary>The violations (first result set) and the summary row (second) of issue120-transfer-fee-verify.sql.</summary>
    private async Task<(List<string> Violations, string Summary)> VerifyAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(Script("issue120-transfer-fee-verify.sql"), connection);
        await using var reader = await command.ExecuteReaderAsync();
        var violations = new List<string>();
        while (await reader.ReadAsync())
        {
            violations.Add($"{reader.GetString(0)} {(reader.IsDBNull(1) ? "" : reader.GetGuid(1).ToString())} {reader.GetString(2)}");
        }

        await reader.NextResultAsync();
        await reader.ReadAsync();
        var summary = new StringBuilder();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            summary.Append(reader.GetName(i)).Append('=').Append(reader.GetValue(i)).Append(';');
        }

        return (violations, summary.ToString());
    }

    /// <summary>Everything the migration must not change, as text: transactions, postings and account balances.</summary>
    private async Task<string> SnapshotAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT string_agg(line, E'\\n' ORDER BY line) FROM (" +
            "SELECT format('T %s %s %s %s %s %s %s %s', id, kind, amount, currency_id, operation_date, created_at, updated_at, deleted_at) AS line " +
            "FROM operations.transactions UNION ALL " +
            "SELECT format('P %s %s %s %s %s %s %s %s %s %s', id, transaction_id, role, wallet_id, account_id, currency_id, amount, rate, " +
            "is_manual_rate, position) FROM operations.postings UNION ALL " +
            "SELECT format('A %s %s %s', id, current_balance_amount, is_archived) FROM wallets.accounts) lines",
            connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<bool> FeeColumnsExistAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        return await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'operations' AND table_name = 'transactions' " +
            "AND column_name IN ('fee_mode', 'fee_value', 'fee_amount')") == 3;
    }

    private async Task<(MultiCurrencyWorld World, McTransfer SameCurrency, McTransfer Conversion, McTransfer Deleted)> SeedTransfersAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var bank = await world.CreateWalletAsync("Банк", (world.Eur, 500m), (world.Usd, 100m));
        var box = await world.CreateWalletAsync("Копилка", (world.Eur, 0m));
        var sameCurrency = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(bank.Account(world.Eur).Id, 100m, targetAccountId: box.Account(world.Eur).Id), HttpStatusCode.Created);
        var conversion = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(bank.Account(world.Eur).Id, 50m, targetAccountId: bank.Account(world.Usd).Id, targetAmount: 70m),
            HttpStatusCode.Created);
        var deleted = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(bank.Account(world.Usd).Id, 10m, targetWalletId: box.Id, targetCurrencyId: world.Usd), HttpStatusCode.Created);
        (await Client.DeleteAsync($"/api/v1/transfers/{deleted.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        return (world, sameCurrency, conversion, deleted);
    }

    [Fact]
    public async Task DownAndUp_OnTransfersWithoutFee_ChangeNothing_AndVerifyFindsNoViolation()
    {
        var (_, sameCurrency, conversion, deleted) = await SeedTransfersAsync();
        var before = await SnapshotAsync();
        var (violationsBefore, summaryBefore) = await VerifyAsync();
        violationsBefore.Should().BeEmpty();

        try
        {
            await MigrateAsync(PreviousMigration);
            (await FeeColumnsExistAsync()).Should().BeFalse("Down drops the columns when no fee exists");
            (await SnapshotAsync()).Should().Be(before);
            var (violationsDown, summaryDown) = await VerifyAsync();
            violationsDown.Should().BeEmpty("the script runs before the migration too");
            summaryDown.Should().Be(summaryBefore);
        }
        finally
        {
            await MigrateAsync();
        }

        (await FeeColumnsExistAsync()).Should().BeTrue();
        (await SnapshotAsync()).Should().Be(before, "the migration adds columns only: no amount, posting, rate, id or balance changes");
        var (violationsAfter, summaryAfter) = await VerifyAsync();
        violationsAfter.Should().BeEmpty();
        summaryAfter.Should().Be(summaryBefore);
        summaryAfter.Should().Contain("transfers_with_fee=0;");

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.transactions WHERE fee_mode IS NOT NULL OR fee_value IS NOT NULL OR fee_amount IS NOT NULL"))
            .Should().Be(0);

        // Read back through the API: no fee, transferAmount = amount, the stored rate and manual flag unchanged.
        foreach (var transfer in new[] { sameCurrency, conversion, deleted })
        {
            var reread = await ReadAsync<McTransfer>(await Client.GetAsync($"/api/v1/transfers/{transfer.Id}"), HttpStatusCode.OK);
            reread.Fee.Should().BeNull();
            reread.TransferAmount!.Value.Should().Be(transfer.Amount.Value);
            reread.Rate.Should().Be(transfer.Rate);
            reread.ConversionRate.Should().Be(transfer.Rate);
            reread.IsManualRate.Should().Be(transfer.IsManualRate);
            reread.TargetAmount.Should().Be(transfer.TargetAmount);
        }

        conversion.IsManualRate.Should().BeTrue();
    }

    [Fact]
    public async Task Checks_RefuseAFeeOnAnotherKindAndAnInconsistentFee()
    {
        var (world, sameCurrency, _, _) = await SeedTransfersAsync();
        var wallet = await world.CreateWalletAsync("Расходы", (world.Eur, 100m));
        var expense = await world.ExpenseAsync(wallet.Id, world.Eur, 10m);
        await using var connection = await Fixture.OpenConnectionAsync();

        async Task<string> RefusedAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var act = () => command.ExecuteNonQueryAsync();
            return (await act.Should().ThrowAsync<PostgresException>()).Which.ConstraintName!;
        }

        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Fixed', fee_value = 1, fee_amount = 1 WHERE id = '{expense.Id}'"))
            .Should().Be("ck_transactions_fee_transfer_only");
        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Fixed', fee_value = 1 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_shape");
        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Bank', fee_value = 1, fee_amount = 1 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_mode");
        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Fixed', fee_value = 100, fee_amount = 100 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_amount");
        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Fixed', fee_value = 2, fee_amount = 3 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_fixed");
        (await RefusedAsync($"UPDATE operations.transactions SET fee_mode = 'Percent', fee_value = 2, fee_amount = 2.5 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_percent");

        // The percent is of the transfer amount N = amount − fee_amount (owner's decision of 2026-12-16): G = 102, F = 2,
        // 2 % of N = 100 is consistent; 2 % of G is not.
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var consistent = new NpgsqlCommand(
                $"UPDATE operations.transactions SET amount = 102, fee_mode = 'Percent', fee_value = 2, fee_amount = 2 WHERE id = '{sameCurrency.Id}'",
                connection, transaction);
            (await consistent.ExecuteNonQueryAsync()).Should().Be(1);
            await transaction.RollbackAsync();
        }

        (await RefusedAsync($"UPDATE operations.transactions SET amount = 100, fee_mode = 'Percent', fee_value = 2, fee_amount = 2 WHERE id = '{sameCurrency.Id}'"))
            .Should().Be("ck_transactions_fee_percent");
    }

    [Fact]
    public async Task Down_WithATransferFee_IsRefusedAndKeepsTheFee_AndVerifyFindsAPerturbation()
    {
        var (world, _, _, _) = await SeedTransfersAsync();
        var source = await world.CreateWalletAsync("Источник", (world.Eur, 300m));
        var target = await world.CreateWalletAsync("Получатель", (world.Eur, 0m));
        var withFee = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 99.99m, targetAccountId: target.Id, fee: new { Mode = "Percent", Value = "2.5" }),
            HttpStatusCode.Created);
        (await VerifyAsync()).Violations.Should().BeEmpty();

        try
        {
            var act = () => MigrateAsync(PreviousMigration);
            (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("transfers with a fee exist");
        }
        finally
        {
            await MigrateAsync();
        }

        (await FeeColumnsExistAsync()).Should().BeTrue();
        var reread = await ReadAsync<McTransfer>(await Client.GetAsync($"/api/v1/transfers/{withFee.Id}"), HttpStatusCode.OK);
        reread.Fee!.Amount.Amount.Should().Be("2.49975");

        // A same-currency transfer whose credit no longer equals N = G − F is reported (C3).
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            $"UPDATE operations.postings SET amount = amount + 1 WHERE transaction_id = '{withFee.Id}' AND role = 'TransferTarget'", connection);
        await command.ExecuteNonQueryAsync();
        (await VerifyAsync()).Violations.Should().Contain(v => v.StartsWith("C3 "));
    }
}

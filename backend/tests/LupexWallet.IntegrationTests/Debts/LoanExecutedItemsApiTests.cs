using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Audit;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// ADR-0026 §10 (owner, 2026-12-16, issue #121): items of a new loan due strictly before the business date of creation are stored
/// executed — settled without payments, expenses or operations. Fixed business date (UTC 2027-01-15); first payment 3 months
/// earlier, 12 × 500 → 3 executed items, total 6000, remaining 4500. The migration adds the flag false to existing rows.
/// </summary>
public sealed class LoanExecutedItemsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = new(2027, 1, 15);
    private static readonly DateOnly First = Today.AddMonths(-3);

    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId, CreditorResponse Creditor)> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(Today.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(10_000m, new DateOnly(2026, 1, 1));
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        return (wallet, expenseTypeId, await Client.CreateCreditorAsync("Банк"));
    }

    [Fact]
    public async Task Preview_ShowsExecutedCountAndRemaining_Create_StoresThemExecuted_WithoutOperations()
    {
        var (wallet, _, creditor) = await ArrangeAsync();

        var preview = await (await Client.PostAsJsonAsync("/api/v1/loans/schedule-preview",
            new { MonthlyPaymentAmount = 500m, FirstPaymentDate = First, NumberOfPayments = 12 })).ReadAsync<JsonElement>();
        preview.GetProperty("executedCount").GetInt32().Should().Be(3);
        (preview.GetProperty("totalAmount").GetString(), preview.GetProperty("executedAmount").GetString(), preview.GetProperty("remainingAmount").GetString())
            .Should().Be(("6000", "1500", "4500"));
        preview.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("isExecuted").GetBoolean())
            .Should().Equal(true, true, true, false, false, false, false, false, false, false, false, false);

        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, First, numberOfPayments: 12);

        loan.Schedule.Select(x => x.IsExecuted).Take(4).Should().Equal(true, true, true, false);
        loan.Schedule.Take(3).Should().OnlyContain(x => x.Status == "Paid" && x.PaidAmount.Value() == 0m && x.OutstandingAmount.Value() == 0m
            && !x.CanChangeAmount && x.ChangeAmountUnavailableReason == "ItemExecuted");
        (loan.AmountToRepay.Value(), loan.ScheduledAmount.Value(), loan.PaidAmount.Value(), loan.ExecutedAmount!.Value(), loan.RemainingAmount.Value())
            .Should().Be((6000m, 6000m, 0m, 1500m, 4500m));
        (loan.Status, loan.Payments.Count, loan.NextPayment!.Position).Should().Be(("Active", 0, 3));
        (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/operations?walletId={wallet.Id}")).ToString().Should().NotContain("\"Expense\"",
            "no fictitious operation is created");

        var reread = await Client.GetLoanAsync(loan.Id);
        reread.Schedule.Count(x => x.IsExecuted).Should().Be(3);
        reread.ScheduleRevision.Should().Be(loan.ScheduleRevision);

        var audit = (await Client.GetFromJsonAsync<AuditEntryPageResponse>($"/api/v1/audit-entries?entityType=Loan&entityId={loan.Id}"))!.Data;
        audit.Single(e => e.Action == "Created").Changes.Single(c => c.Field == "Schedule").NewValue!
            .Split("; ").Count(x => x.EndsWith(":executed", StringComparison.Ordinal)).Should().Be(3);
    }

    [Fact]
    public async Task ExecutedItems_CannotChangeAmount_BulkFrom4th_KeepsThem_RealPaymentGoesFifoTo4th()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, First, numberOfPayments: 12);

        var single = await Client.ChangeAmountAsync(loan.Id, 0, 300m);
        single.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await single.Content.ReadAsStringAsync()).Should().Contain("исполнен");
        (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/1/amount/preview", new { Amount = 300m, Scope = "ThisAndFollowing" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 200m)).ReadAsync<LoanResponse>();
        (paid.Schedule[3].PaidAmount.Value(), paid.Schedule[3].Status).Should().Be((200m, "Partial"));
        paid.Schedule.Take(3).Should().OnlyContain(x => x.PaidAmount.Value() == 0m && x.IsExecuted);
        paid.RemainingAmount.Value().Should().Be(4300m);

        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/3/amount/preview",
            new { Amount = 300m, Scope = "ThisAndFollowing" })).ReadAsync<LoanScheduleChangePreviewResponse>();
        (preview.AffectedCount, preview.ExcludedPaidCount).Should().Be((9, 0));
        (preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value(), preview.After.ExecutedAmount!.Value()).Should().Be((4200m, 2500m, 1500m));
        preview.Rows.Where(r => r.IsExecuted).Should().HaveCount(3).And.OnlyContain(r => !r.Affected);

        var changed = await (await Client.ChangeAmountAsync(loan.Id, 3, 300m, "ThisAndFollowing", revision: preview.ScheduleRevision))
            .ReadAsync<LoanResponse>();
        changed.Schedule.Select(x => x.Amount.Value()).Should().Equal(500m, 500m, 500m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m);
        changed.Schedule.Take(3).Should().OnlyContain(x => x.IsExecuted);
        (changed.AmountToRepay.Value(), changed.RemainingAmount.Value()).Should().Be((4200m, 2500m));
    }

    [Fact]
    public async Task PutSchedule_PreservesExecutedItems_AndProtectsThem()
    {
        var (wallet, _, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, First, numberOfPayments: 4);
        var keep = loan.Schedule.Select(x => new { x.Position, x.DueDate, Amount = x.Amount.Value() }).ToList();

        var withNew = await (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = keep.Cast<object>().Append(new { DueDate = Today.AddMonths(2), Amount = 100m }).ToArray(),
        })).ReadAsync<LoanResponse>();
        withNew.Schedule.Select(x => x.IsExecuted).Should().Equal(true, true, true, false, false);
        (withNew.AmountToRepay.Value(), withNew.RemainingAmount.Value()).Should().Be((2100m, 600m));

        var removed = await Client.PutScheduleAsync(loan.Id, new { Items = keep.Skip(1).ToArray() });
        removed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var moved = await Client.PutScheduleAsync(loan.Id, new
        {
            Items = keep.Select(x => x.Position == 0 ? new { x.Position, DueDate = x.DueDate.AddDays(1), x.Amount } : x).ToArray(),
        });
        moved.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.GetLoanAsync(loan.Id)).Schedule.Count(x => x.IsExecuted).Should().Be(3);
    }

    [Fact]
    public async Task Migration_AddsTheFlag_FalseForExistingRows_DataKept()
    {
        var database = "i121_executed_" + Guid.NewGuid().ToString("N");
        var admin = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = "postgres", Pooling = false };
        await ExecuteAsync(admin.ConnectionString, $"CREATE DATABASE \"{database}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = database, Pooling = false }.ConnectionString;

        await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:LupexWallet", connectionString));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        (await client.GetAsync("/api/v1/wallets")).EnsureSuccessStatusCode();
        await ExecuteAsync(connectionString,
            "INSERT INTO reference_data.available_currencies (code, name, refreshed_at) VALUES ('MGT', 'Тестовая', now()) ON CONFLICT (code) DO NOTHING");
        var wallet = await client.CreateWalletAsync(100m, accountingStartDate: DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-1), currencyCode: "MGT");
        var creditor = await client.CreateCreditorAsync();
        await client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-2), numberOfPayments: 4);
        (await CountAsync(connectionString, "debts.loan_schedule_items WHERE is_executed")).Should().BeGreaterThan(0);

        using (var scope = host.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LupexWallet.Debts.Infrastructure.DebtsDbContext>();
            var previous = context.Database.GetMigrations().TakeWhile(id => !id.EndsWith("_LoanScheduleItemExecuted", StringComparison.Ordinal)).Last();
            await context.GetService<IMigrator>().MigrateAsync(previous);
        }

        (await CountAsync(connectionString, "debts.loan_schedule_items")).Should().Be(4, "Down drops only the column");

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LupexWallet.Debts.Infrastructure.DebtsDbContext>().Database.MigrateAsync();
        }

        (await CountAsync(connectionString, "debts.loan_schedule_items WHERE is_executed = false")).Should().Be(4, "existing rows get false");
        (await CountAsync(connectionString, "debts.loans WHERE amount_to_repay = 400")).Should().Be(1);
    }

    private static async Task<long> CountAsync(string connectionString, string from)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {from}", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

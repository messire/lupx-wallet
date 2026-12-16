using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Existing loans under ADR-0026 §7 (issue #121): no schema migration and no data change — a consistent loan is the new model
/// as is; a legacy record (stored total ≠ Σ schedule, or an empty schedule) keeps its old total, remaining and statuses until
/// an explicit, confirmed reconciliation; a refused/cancelled reconciliation writes nothing; a repaid or cancelled legacy
/// record is never reopened. The dry-run script classifies the same rows. Legacy rows are seeded by SQL (the API can no longer
/// create them), the way the earlier migration tests do.
/// </summary>
public sealed class LoanLegacyDataTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DebtsTestHelpers.Today;

    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId, CreditorResponse Creditor)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        return (wallet, expenseTypeId, await Client.CreateCreditorAsync("Банк"));
    }

    /// <summary>Legacy: total 1000, schedule 3 × 300, paid 300.</summary>
    private async Task<LoanResponse> Legacy1000_3x300_Paid300Async(WalletResponse wallet, Guid expenseTypeId, Guid creditorId)
    {
        var loan = await Client.CreateLoanAsync(creditorId, wallet.CurrencyId, 300m, Today.AddMonths(-1), numberOfPayments: 3);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, loan.Id, 1000m);
        return await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 300m)).ReadAsync<LoanResponse>();
    }

    [Fact]
    public async Task Legacy_1000_3x300_Paid300_KeepsOldValues_Preview700_400_Refused_Then_Confirmed()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Legacy1000_3x300_Paid300Async(wallet, expenseTypeId, creditor.Id);

        (loan.IsLegacy, loan.LegacyKind).Should().Be((true, "Mismatch"));
        (loan.AmountToRepay.Value(), loan.ScheduledAmount.Value(), loan.RemainingAmount.Value()).Should().Be((1000m, 900m, 700m));
        var listed = (await (await Client.GetAsync("/api/v1/loans")).ReadAsync<LoanPage>()).Data.Single();
        (listed.AmountToRepay.Value(), listed.RemainingAmount.Value(), listed.IsLegacy).Should().Be((1000m, 700m, true));

        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/1/amount/preview",
            new { Amount = 200m, Scope = "ThisAndFollowing" })).ReadAsync<LoanScheduleChangePreviewResponse>();
        preview.RequiresLegacyReconciliation.Should().BeTrue();
        (preview.Before.AmountToRepay.Value(), preview.Before.PaidAmount.Value(), preview.Before.RemainingAmount.Value())
            .Should().Be((1000m, 300m, 700m));
        (preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value()).Should().Be((700m, 400m));

        var refused = await Client.ChangeAmountAsync(loan.Id, 1, 200m, "ThisAndFollowing", revision: preview.ScheduleRevision);
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("debts-legacy-reconciliation-required");
        var unchanged = await Client.GetLoanAsync(loan.Id);
        (unchanged.AmountToRepay.Value(), unchanged.RemainingAmount.Value(), unchanged.IsLegacy).Should().Be((1000m, 700m, true));

        var reconciled = await (await Client.ChangeAmountAsync(
            loan.Id, 1, 200m, "ThisAndFollowing", acceptLegacy: true, revision: preview.ScheduleRevision)).ReadAsync<LoanResponse>();
        reconciled.Schedule.Select(x => x.Amount.Value()).Should().Equal(300m, 200m, 200m);
        (reconciled.AmountToRepay.Value(), reconciled.RemainingAmount.Value(), reconciled.IsLegacy).Should().Be((700m, 400m, false));

        var reread = await Client.GetLoanAsync(loan.Id);
        (reread.AmountToRepay.Value(), reread.RemainingAmount.Value(), reread.IsLegacy).Should().Be((700m, 400m, false));
        reread.Payments.Select(p => p.OperationId).Should().Equal(loan.Payments.Select(p => p.OperationId));
    }

    [Fact]
    public async Task Legacy_ScheduleAboveTotal_ReconciliationShowsTheRemainingChange_NoFictitiousRow()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 300m, Today.AddMonths(-1), numberOfPayments: 3);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, loan.Id, 500m);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 300m)).ReadAsync<LoanResponse>();
        (loan.AmountToRepay.Value(), loan.RemainingAmount.Value()).Should().Be((500m, 200m));

        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/2/amount/preview",
            new { Amount = 250m, Scope = "Single" })).ReadAsync<LoanScheduleChangePreviewResponse>();
        (preview.Before.RemainingAmount.Value(), preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value())
            .Should().Be((200m, 850m, 550m));

        var reconciled = await (await Client.ChangeAmountAsync(loan.Id, 2, 250m, acceptLegacy: true)).ReadAsync<LoanResponse>();
        reconciled.Schedule.Should().HaveCount(3);
        (reconciled.AmountToRepay.Value(), reconciled.RemainingAmount.Value()).Should().Be((850m, 550m));
    }

    [Fact]
    public async Task Legacy_EmptySchedule_WithFact200_Fill3x300_Preview900_Fifo_Remaining700()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 200m)).ReadAsync<LoanResponse>();
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, loan.Id, 1000m, clearSchedule: true);
        var legacy = await Client.GetLoanAsync(loan.Id);
        (legacy.LegacyKind, legacy.AmountToRepay.Value(), legacy.RemainingAmount.Value(), legacy.Schedule.Count).Should().Be(("EmptySchedule", 1000m, 800m, 0));

        var terms = new { MonthlyPaymentAmount = 300m, FirstPaymentDate = Today.AddMonths(-1), NumberOfPayments = 3 };
        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate/preview", terms))
            .ReadAsync<LoanScheduleChangePreviewResponse>();
        (preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value()).Should().Be((900m, 700m));
        preview.Rows.Select(r => r.PaidAmount.Value()).Should().Equal(200m, 0m, 0m);
        (await Client.GetLoanAsync(loan.Id)).AmountToRepay.Value().Should().Be(1000m, "nothing changes before the confirmation");

        (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate", new
        {
            MonthlyPaymentAmount = 100m, terms.FirstPaymentDate, NumberOfPayments = 1, ExpectedRevision = preview.ScheduleRevision, AcceptLegacyReconciliation = true,
        })).StatusCode.Should().Be(HttpStatusCode.Conflict, "the schedule may not be below the counted payments (100 < 200)");
        (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate", new
        {
            terms.MonthlyPaymentAmount, terms.FirstPaymentDate, terms.NumberOfPayments, ExpectedRevision = preview.ScheduleRevision,
        })).StatusCode.Should().Be(HttpStatusCode.Conflict, "the reconciliation is not confirmed");

        var filled = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate", new
        {
            terms.MonthlyPaymentAmount, terms.FirstPaymentDate, terms.NumberOfPayments, ExpectedRevision = preview.ScheduleRevision, AcceptLegacyReconciliation = true,
        })).ReadAsync<LoanResponse>();
        (filled.AmountToRepay.Value(), filled.RemainingAmount.Value(), filled.IsLegacy).Should().Be((900m, 700m, false));
        filled.Schedule.Select(x => x.PaidAmount.Value()).Should().Equal(200m, 0m, 0m);
        filled.Payments.Select(p => p.OperationId).Should().Equal(loan.Payments.Select(p => p.OperationId), "no fictitious payments");
    }

    [Fact]
    public async Task RepaidOrCancelledLegacy_IsNeverReopened()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var repaid = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 300m, Today.AddMonths(1), numberOfPayments: 2);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, repaid.Id, 500m);
        repaid = await (await Client.PayAsync($"/api/v1/loans/{repaid.Id}/payments", wallet.Id, expenseTypeId, 500m)).ReadAsync<LoanResponse>();
        repaid.Status.Should().Be("Repaid");
        (await Client.ChangeAmountAsync(repaid.Id, 1, 200m, acceptLegacy: true)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PutScheduleAsync(repaid.Id, new
        {
            Items = repaid.Schedule.Select(x => new { x.Position, x.DueDate, Amount = x.Amount.Value() }).Cast<object>()
                .Append(new { DueDate = Today.AddMonths(5), Amount = 100m }).ToArray(),
        }, acceptLegacy: true)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var cancelled = await Legacy1000_3x300_Paid300Async(wallet, expenseTypeId, creditor.Id);
        await (await Client.PostAsync($"/api/v1/loans/{cancelled.Id}/cancel", null)).ReadAsync<LoanResponse>();
        (await Client.ChangeAmountAsync(cancelled.Id, 1, 200m, "ThisAndFollowing", acceptLegacy: true)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var after = await Client.GetLoanAsync(cancelled.Id);
        (after.Status, after.AmountToRepay.Value(), after.IsLegacy).Should().Be(("Cancelled", 1000m, true));
    }

    /// <summary>Q1: an active legacy loan whose items are all paid while 400 remains — reconciled by a confirmed structure edit.</summary>
    [Fact]
    public async Task Legacy_AllItemsPaid_RemainingAboveZero_ReconciledByStructureEdit()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 300m, Today.AddMonths(-2), numberOfPayments: 2);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, loan.Id, 1000m);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 600m)).ReadAsync<LoanResponse>();
        (loan.Status, loan.RemainingAmount.Value()).Should().Be(("Active", 400m));
        loan.Schedule.Should().OnlyContain(x => x.Status == "Paid");

        var items = loan.Schedule.Select(x => new { Position = (int?)x.Position, x.DueDate, Amount = x.Amount.Value() })
            .Append(new { Position = (int?)null, DueDate = Today.AddMonths(1), Amount = 400m }).ToArray();
        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/preview", new { Items = items }))
            .ReadAsync<LoanScheduleChangePreviewResponse>();
        (preview.RequiresLegacyReconciliation, preview.Before.RemainingAmount.Value(), preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value())
            .Should().Be((true, 400m, 1000m, 400m));

        (await Client.PutScheduleAsync(loan.Id, new { Items = items })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var reconciled = await (await Client.PutScheduleAsync(loan.Id, new { Items = items }, acceptLegacy: true)).ReadAsync<LoanResponse>();
        (reconciled.IsLegacy, reconciled.AmountToRepay.Value(), reconciled.RemainingAmount.Value()).Should().Be((false, 1000m, 400m));
    }

    /// <summary>The read-only dry-run script runs on the database and classifies the same rows (consistent / Σ&lt; / Σ&gt; / empty).</summary>
    [Fact]
    public async Task DryRunScript_ClassifiesLoans_WithoutChangingData()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, numberOfPayments: 2);
        var below = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, numberOfPayments: 2);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, below.Id, 500m);
        var above = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, numberOfPayments: 2);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, above.Id, 150m);
        await (await Client.PayAsync($"/api/v1/loans/{above.Id}/payments", wallet.Id, expenseTypeId, 150m)).ReadAsync<LoanResponse>();
        var empty = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m);
        await DebtsTestHelpers.MakeLegacyAsync(Fixture.ConnectionString, empty.Id, 100m, clearSchedule: true);
        var before = await (await Client.GetAsync("/api/v1/loans")).Content.ReadAsStringAsync();

        var script = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "backend", "scripts", "issue121-loans-dry-run.sql"));
        var counts = new Dictionary<(string, string), long>();
        (bool HasColumn, long Executed)? flag = null;
        await using (var connection = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(script, connection);
            await using var reader = await command.ExecuteReaderAsync();
            do
            {
                if (reader.FieldCount == 4 && reader.GetName(1) == "loan_class")
                {
                    while (await reader.ReadAsync())
                    {
                        counts[(reader.GetString(1), reader.GetString(2))] = reader.GetInt64(3);
                    }
                }
                else if (reader.FieldCount == 4 && reader.GetName(1) == "has_column" && await reader.ReadAsync())
                {
                    flag = (reader.GetBoolean(1), reader.GetInt64(2));
                }
            }
            while (await reader.NextResultAsync());
        }

        counts.Should().BeEquivalentTo(new Dictionary<(string, string), long>
        {
            [("Consistent", "Active")] = 1,
            [("LegacyScheduleBelow", "Active")] = 1,
            [("LegacyScheduleAbove", "Repaid")] = 1,
            [("LegacyEmptySchedule", "Active")] = 1,
        });
        flag.Should().Be((true, 0L), "ADR-0026 §10: the column exists, no item of these loans is executed");
        (await (await Client.GetAsync("/api/v1/loans")).Content.ReadAsStringAsync()).Should().Be(before, "the script changes nothing");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "backend", "scripts")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Корень репозитория не найден.");
    }
}

using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// The one-off transfer of debts into funds (migration MergeDebtsIntoFunds, SQL in <see cref="DebtsToFundsTransfer"/>;
/// ADR-0010 B13, B16; docs/PROGRESS.md, stage 1). Rows are seeded in the legacy shape (debts.debts, debts.debt_repayments,
/// funds.funds.linked_debt_id — still present in the database after the migrations), the SQL runs twice, and the result
/// is checked both in the tables and through GET /funds/{id}.
/// </summary>
public sealed class DebtsToFundsTransferTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private sealed record Seed(
        Guid CurrencyId,
        Guid WalletId,
        string CreditorName,
        Guid PlainFundId,
        Guid LoanFundId,
        Guid LoanId,
        Guid StandaloneDebtId,
        Guid StandaloneRepaymentId,
        Guid StandaloneOperationId,
        Guid LinkedDebtId,
        Guid MergedFundId,
        Guid SecondLinkedFundId,
        Guid LinkedRepaymentOperationId,
        Guid CancelledDebtId,
        Guid CancelledLinkedFundId,
        Guid CancelledRepaymentOperationId);

    private async Task<Guid> CreateExpenseAsync(Guid walletId, Guid typeId, decimal amount)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId, CurrencyId = await Client.GetWalletCurrencyIdAsync(walletId), OperationTypeId = typeId,
            Amount = amount, OperationDate = FundsTestHelpers.Today,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task ExecAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    private Task InsertFundAsync(Guid id, string name, decimal target, Guid currencyId, Guid? linkedDebtId, Guid? linkedLoanId, DateTimeOffset createdAt) =>
        ExecAsync(
            """
            INSERT INTO funds.funds (id, name, target_amount, currency_id, linked_debt_id, linked_loan_id, status, created_at, updated_at)
            VALUES (@id, @name, @target, @currency, @debt, @loan, 'Active', @created, @created)
            """,
            ("id", id), ("name", name), ("target", target), ("currency", currencyId), ("debt", linkedDebtId), ("loan", linkedLoanId),
            ("created", createdAt));

    /// <summary>
    /// A legacy debt in the current shape (issue #140, migration LoanCreditorName): the dictionary is gone, the debt keeps its old
    /// creditor_id as a plain value and a copy of the creditor name.
    /// </summary>
    private Task InsertDebtAsync(Guid id, string creditorName, string name, Guid currencyId, decimal amount, DateOnly start, DateTimeOffset? cancelledAt, DateTimeOffset createdAt) =>
        ExecAsync(
            """
            INSERT INTO debts.debts (id, creditor_id, creditor_name, name, currency_id, original_amount, start_date, cancelled_at, created_at, updated_at)
            VALUES (@id, gen_random_uuid(), @creditor, @name, @currency, @amount, @start, @cancelled, @created, @created)
            """,
            ("id", id), ("creditor", creditorName), ("name", name), ("currency", currencyId), ("amount", amount), ("start", start),
            ("cancelled", cancelledAt), ("created", createdAt));

    private Task InsertRepaymentAsync(Guid id, Guid debtId, Guid operationId, Guid walletId, decimal amount, DateOnly date) =>
        ExecAsync(
            """
            INSERT INTO debts.debt_repayments (id, debt_id, operation_id, wallet_id, amount, repayment_date, created_at)
            VALUES (@id, @debt, @operation, @wallet, @amount, @date, @created)
            """,
            ("id", id), ("debt", debtId), ("operation", operationId), ("wallet", walletId), ("amount", amount), ("date", date),
            ("created", T0));

    private async Task<Seed> SeedLegacyDataAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m, name: "Основной");
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Погашение");
        const string creditor = "Иван";
        var loan = await Client.CreateLoanAsync(creditor, wallet.CurrencyId, 5000m);
        var start = new DateOnly(2026, 1, 5);

        // Standalone fund (no link) and a fund linked to a loan: not touched by the transfer.
        var plainFundId = Guid.NewGuid();
        await InsertFundAsync(plainFundId, "Отпуск", 900m, wallet.CurrencyId, null, null, T0);
        var loanFundId = Guid.NewGuid();
        await InsertFundAsync(loanFundId, "На кредит", 5000m, wallet.CurrencyId, null, loan.Id, T0);

        // Standalone debt with a repayment.
        var standaloneDebtId = Guid.NewGuid();
        await InsertDebtAsync(standaloneDebtId, creditor, "Долг Ивану", wallet.CurrencyId, 1000m, start, null, T0.AddMinutes(1));
        var standaloneOperationId = await CreateExpenseAsync(wallet.Id, expenseTypeId, 300m);
        var standaloneRepaymentId = Guid.NewGuid();
        await InsertRepaymentAsync(standaloneRepaymentId, standaloneDebtId, standaloneOperationId, wallet.Id, 300m, FundsTestHelpers.Today);

        // Debt with two linked funds: the earlier one gets merged (keeps its id, reserve and release), the later one stays separate.
        var linkedDebtId = Guid.NewGuid();
        await InsertDebtAsync(linkedDebtId, creditor, "Долг Петру", wallet.CurrencyId, 2000m, start, null, T0.AddMinutes(2));
        var mergedFundId = Guid.NewGuid();
        await InsertFundAsync(mergedFundId, "Копилка на долг", 1500m, wallet.CurrencyId, linkedDebtId, null, T0.AddMinutes(3));
        var secondLinkedFundId = Guid.NewGuid();
        var mergedPositionId = Guid.NewGuid();
        await InsertFundAsync(secondLinkedFundId, "Ещё фонд на долг", 100m, wallet.CurrencyId, linkedDebtId, null, T0.AddMinutes(4));
        await ExecAsync(
            // Stage 2 shape (AllocationsPerAccount): the account of a migrated wallet has the wallet's id.
            """
            INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, account_id, currency_id, amount, created_at, updated_at)
            VALUES (@id, @fund, @wallet, @wallet, @currency, 400, @t, @t)
            """,
            ("id", mergedPositionId), ("fund", mergedFundId), ("wallet", wallet.Id), ("currency", wallet.CurrencyId), ("t", T0));
        var linkedRepaymentOperationId = await CreateExpenseAsync(wallet.Id, expenseTypeId, 250m);
        await InsertRepaymentAsync(Guid.NewGuid(), linkedDebtId, linkedRepaymentOperationId, wallet.Id, 250m, FundsTestHelpers.Today);
        await ExecAsync(
            """
            INSERT INTO funds.fund_linked_releases (id, fund_id, allocation_id, wallet_id, account_id, operation_id, amount, created_at, updated_at,
                                                    source_account_id, source_amount, rate_kind)
            VALUES (@id, @fund, @position, @wallet, @wallet, @operation, 250, @t, @t, @wallet, 250, 'Same')
            """,
            ("id", Guid.NewGuid()), ("position", mergedPositionId), ("fund", mergedFundId), ("wallet", wallet.Id), ("operation", linkedRepaymentOperationId), ("t", T0));

        // Cancelled debt with a repayment and an active linked fund: becomes a separate closed fund; the active fund stays as is.
        var cancelledDebtId = Guid.NewGuid();
        await InsertDebtAsync(cancelledDebtId, creditor, "Отменённый долг", wallet.CurrencyId, 700m, start, T0.AddDays(3), T0.AddMinutes(5));
        var cancelledLinkedFundId = Guid.NewGuid();
        await InsertFundAsync(cancelledLinkedFundId, "Фонд на отменённый долг", 700m, wallet.CurrencyId, cancelledDebtId, null, T0.AddMinutes(6));
        var cancelledRepaymentOperationId = await CreateExpenseAsync(wallet.Id, expenseTypeId, 100m);
        await InsertRepaymentAsync(Guid.NewGuid(), cancelledDebtId, cancelledRepaymentOperationId, wallet.Id, 100m, FundsTestHelpers.Today);

        return new Seed(
            wallet.CurrencyId, wallet.Id, creditor, plainFundId, loanFundId, loan.Id, standaloneDebtId, standaloneRepaymentId,
            standaloneOperationId, linkedDebtId, mergedFundId, secondLinkedFundId, linkedRepaymentOperationId, cancelledDebtId,
            cancelledLinkedFundId, cancelledRepaymentOperationId);
    }

    private Task<long> CountAsync(string table) => ScalarAsync<long>($"SELECT count(*) FROM {table}");

    [Fact]
    public async Task Transfer_MovesDebtsIntoFunds_AndIsIdempotent()
    {
        var seed = await SeedLegacyDataAsync();

        await ExecAsync(DebtsToFundsTransfer.Sql);

        // Standalone fund and loan-linked fund: unchanged.
        var plain = await Client.GetFundAsync(seed.PlainFundId);
        plain.Name.Should().Be("Отпуск");
        plain.TargetAmount.Value().Should().Be(900m);
        plain.CreditorName.Should().BeNull();
        plain.Spendings.Should().BeEmpty();
        var loanFund = await Client.GetFundAsync(seed.LoanFundId);
        loanFund.LinkedLoanId.Should().Be(seed.LoanId);
        loanFund.Name.Should().Be("На кредит");
        loanFund.Spendings.Should().BeEmpty();

        // Standalone debt: a new fund with the debt's id.
        var standalone = await Client.GetFundAsync(seed.StandaloneDebtId);
        standalone.Name.Should().Be("Долг Ивану");
        standalone.Status.Should().Be("Active");
        standalone.TargetAmount.Value().Should().Be(1000m);
        standalone.CreditorName.Should().Be("Иван");
        standalone.StartDate.Should().Be(new DateOnly(2026, 1, 5));
        standalone.LinkedLoanId.Should().BeNull();
        standalone.Allocations.Should().BeEmpty();
        standalone.Spendings.Should().ContainSingle().Which.OperationId.Should().Be(seed.StandaloneOperationId);
        standalone.Spent.Value().Should().Be(300m);
        standalone.Remaining.Value().Should().Be(700m);
        standalone.HasSpendings.Should().BeTrue();
        (await ScalarAsync<Guid>(
                "SELECT id FROM funds.fund_spendings WHERE operation_id = @op", ("op", seed.StandaloneOperationId)))
            .Should().Be(seed.StandaloneRepaymentId, "the spending keeps the repayment id");

        // Debt with linked funds: merged into the earliest active fund, which keeps its id, reserve and release history.
        var merged = await Client.GetFundAsync(seed.MergedFundId);
        merged.Name.Should().Be("Долг Петру");
        merged.TargetAmount.Value().Should().Be(2000m);
        merged.CreditorName.Should().Be("Иван");
        merged.StartDate.Should().Be(new DateOnly(2026, 1, 5));
        merged.Reserved.Value().Should().Be(400m);
        merged.Spendings.Should().ContainSingle().Which.OperationId.Should().Be(seed.LinkedRepaymentOperationId);
        merged.Spent.Value().Should().Be(250m);
        merged.Remaining.Value().Should().Be(1750m);
        (await ScalarAsync<long>("SELECT count(*) FROM funds.fund_linked_releases WHERE fund_id = @f", ("f", seed.MergedFundId)))
            .Should().Be(1);
        (await ScalarAsync<long>("SELECT count(*) FROM funds.funds WHERE id = @d", ("d", seed.LinkedDebtId)))
            .Should().Be(0, "a merged debt does not produce a second fund");
        var second = await Client.GetFundAsync(seed.SecondLinkedFundId);
        second.Name.Should().Be("Ещё фонд на долг");
        second.TargetAmount.Value().Should().Be(100m);
        second.Spendings.Should().BeEmpty();

        // Cancelled debt: a separate closed fund; the active fund that pointed at it is left as it was.
        var cancelled = await Client.GetFundAsync(seed.CancelledDebtId);
        cancelled.Status.Should().Be("Closed");
        cancelled.ClosedAt.Should().Be(T0.AddDays(3));
        cancelled.TargetAmount.Value().Should().Be(700m);
        cancelled.Spendings.Should().ContainSingle().Which.OperationId.Should().Be(seed.CancelledRepaymentOperationId);
        var cancelledLinked = await Client.GetFundAsync(seed.CancelledLinkedFundId);
        cancelledLinked.Status.Should().Be("Active");
        cancelledLinked.Name.Should().Be("Фонд на отменённый долг");
        cancelledLinked.Spendings.Should().BeEmpty();

        // Legacy tables are left in place.
        (await CountAsync("debts.debts")).Should().Be(3);
        (await CountAsync("debts.debt_repayments")).Should().Be(3);

        // Idempotency: a second run changes nothing.
        var funds = await CountAsync("funds.funds");
        var spendings = await CountAsync("funds.fund_spendings");
        var allocations = await CountAsync("funds.fund_allocations");
        var releases = await CountAsync("funds.fund_linked_releases");
        funds.Should().Be(7);
        spendings.Should().Be(3);

        await ExecAsync(DebtsToFundsTransfer.Sql);

        (await CountAsync("funds.funds")).Should().Be(funds);
        (await CountAsync("funds.fund_spendings")).Should().Be(spendings);
        (await CountAsync("funds.fund_allocations")).Should().Be(allocations);
        (await CountAsync("funds.fund_linked_releases")).Should().Be(releases);
        (await Client.GetFundAsync(seed.MergedFundId)).Should().BeEquivalentTo(merged);
        (await Client.GetFundAsync(seed.StandaloneDebtId)).Should().BeEquivalentTo(standalone);
    }

    [Fact]
    public async Task TransferredSpending_DeleteAndRestore_WorkLikeANativeSpending()
    {
        var seed = await SeedLegacyDataAsync();
        await ExecAsync(DebtsToFundsTransfer.Sql);

        (await Client.DeleteAsync($"/api/v1/operations/{seed.LinkedRepaymentOperationId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterDelete = await Client.GetFundAsync(seed.MergedFundId);
        afterDelete.Spent.Value().Should().Be(0m, "a soft-deleted operation stops counting");
        afterDelete.Spendings.Single().IsCounted.Should().BeFalse();
        afterDelete.Reserved.Value().Should().Be(650m, "the reserve released by the legacy repayment comes back");

        (await Client.PostAsync($"/api/v1/operations/{seed.LinkedRepaymentOperationId}/restore", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var afterRestore = await Client.GetFundAsync(seed.MergedFundId);
        afterRestore.Spent.Value().Should().Be(250m);
        afterRestore.Reserved.Value().Should().Be(400m, "a restored spending releases the reserve again");

        var deleteFund = await Client.DeleteAsync($"/api/v1/funds/{seed.StandaloneDebtId}");
        deleteFund.StatusCode.Should().Be(HttpStatusCode.Conflict, "a fund with spendings cannot be deleted");
    }

    [Fact]
    public async Task Transfer_OnDatabaseWithoutLegacyTables_DoesNothing()
    {
        await AuthenticateAsync();
        await ExecAsync("ALTER TABLE debts.debt_repayments RENAME TO debt_repayments_hidden");
        try
        {
            await ExecAsync(DebtsToFundsTransfer.Sql);
            (await CountAsync("funds.funds")).Should().Be(0);
        }
        finally
        {
            await ExecAsync("ALTER TABLE debts.debt_repayments_hidden RENAME TO debt_repayments");
        }
    }
}

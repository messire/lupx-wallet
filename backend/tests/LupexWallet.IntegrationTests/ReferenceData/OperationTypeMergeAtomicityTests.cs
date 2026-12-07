using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ReferenceData;

/// <summary>
/// ADR-0018 §5 п. 3 (issue #65, review W3 R4/M1) on a real database:
/// <list type="bullet">
/// <item>Atomicity of a merge: a failure after Operations were already re-pointed (the Planning step, or the audit insert
/// after every write) rolls everything back — operations (soft-deleted included), plans, the children, the source stays
/// active, no «Merged» audit entry. Technique as in <see cref="CurrencyDeletionAtomicityTests"/> (a test-induced trigger).</item>
/// <item>A merge vs. concurrent writes that start referencing the source (operation, plan, budget category member): they
/// read the type under the shared tree lock and wait for the merge, then see the source archived and are refused, so no
/// reference stays on the archived source.</item>
/// </list>
/// </summary>
public sealed class OperationTypeMergeAtomicityTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Url = "/api/v1/operation-types";

    private DateOnly Today => DateOnly.FromDateTime(Fixture.Factory.Clock.GetUtcNow().UtcDateTime);

    private async Task<Guid> CreateTypeAsync(string name, Guid? parentId = null)
    {
        var response = await Client.PostAsJsonAsync(Url, new { Name = name, BehaviorKind = "Expense", ParentId = parentId });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PostOperationAsync(Guid walletId, Guid currencyId, Guid typeId, decimal amount) =>
        Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            CurrencyId = currencyId,
            OperationTypeId = typeId,
            Amount = amount,
            OperationDate = Today,
        });

    private Task<HttpResponseMessage> PostPlanAsync(Guid typeId, Guid currencyId, string description) =>
        Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = "100",
            CurrencyId = currencyId,
            Description = description,
            StartDate = Today.AddDays(10),
        });

    private static async Task<Guid> IdOf(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private sealed record MergeFixture(Guid Source, Guid Child, Guid Target, Guid Operation, Guid DeletedOperation, Guid Plan);

    private async Task<MergeFixture> ArrangeMergeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var source = await CreateTypeAsync("Продукты " + Guid.NewGuid().ToString("N")[..6]);
        var child = await CreateTypeAsync("Молоко", source);
        var target = await CreateTypeAsync("Еда " + Guid.NewGuid().ToString("N")[..6]);
        var operation = await IdOf(await PostOperationAsync(wallet.Id, wallet.CurrencyId, source, 30m));
        var deleted = await IdOf(await PostOperationAsync(wallet.Id, wallet.CurrencyId, source, 20m));
        (await Client.DeleteAsync($"/api/v1/operations/{deleted}")).EnsureSuccessStatusCode();
        var plan = await IdOf(await PostPlanAsync(source, wallet.CurrencyId, "Закупка"));
        return new MergeFixture(source, child, target, operation, deleted, plan);
    }

    private async Task AssertNothingChangedAsync(NpgsqlConnection connection, MergeFixture f)
    {
        var source = new (string, object)[] { ("source", f.Source) };
        (await connection.CountAsync(
                "SELECT count(*) FROM operations.transactions WHERE operation_type_id = @source AND deleted_at IS NULL", source))
            .Should().Be(1, "the re-pointing of the operations was rolled back");
        (await connection.CountAsync(
                "SELECT count(*) FROM operations.transactions WHERE operation_type_id = @source AND deleted_at IS NOT NULL", source))
            .Should().Be(1, "the soft-deleted operation was rolled back too");
        (await connection.CountAsync("SELECT count(*) FROM planning.planned_transactions WHERE operation_type_id = @source", source))
            .Should().Be(1, "the plan still references the source");
        (await connection.CountAsync("SELECT count(*) FROM reference_data.operation_types WHERE id = @source AND is_active", source))
            .Should().Be(1, "the source is not archived");
        (await connection.CountAsync(
                "SELECT count(*) FROM reference_data.operation_types WHERE id = @child AND parent_id = @source", ("child", f.Child), ("source", f.Source)))
            .Should().Be(1, "the child stays under the source");
        (await connection.CountAsync(
                "SELECT count(*) FROM audit.audit_entries WHERE entity_type = 'OperationType' AND action = 'Merged' AND entity_id = @source", source))
            .Should().Be(0, "no audit entry of a merge that did not happen");
    }

    [Fact]
    public async Task Merge_WhenPlanningStepFailsAfterOperationsWereRewritten_RollsBackEverything()
    {
        var f = await ArrangeMergeAsync();
        await using var connection = await Fixture.OpenConnectionAsync();

        await connection.ExecuteAsync(
            "CREATE FUNCTION planning.fail_test_merge() RETURNS trigger AS $$ " +
            "BEGIN RAISE EXCEPTION 'test-induced planning failure'; END; $$ LANGUAGE plpgsql");
        await connection.ExecuteAsync(
            "CREATE TRIGGER fail_test_merge BEFORE UPDATE ON planning.planned_transactions FOR EACH ROW " +
            $"WHEN (OLD.operation_type_id = '{f.Source}') EXECUTE FUNCTION planning.fail_test_merge()");
        HttpStatusCode status;
        try
        {
            status = (await Client.PostAsJsonAsync($"{Url}/{f.Source}/merge", new { TargetId = f.Target })).StatusCode;
        }
        finally
        {
            await connection.ExecuteAsync("DROP TRIGGER IF EXISTS fail_test_merge ON planning.planned_transactions");
            await connection.ExecuteAsync("DROP FUNCTION IF EXISTS planning.fail_test_merge()");
        }

        status.Should().Be(HttpStatusCode.InternalServerError);
        await AssertNothingChangedAsync(connection, f);
    }

    [Fact]
    public async Task Merge_WhenAuditInsertFailsAfterAllWrites_RollsBackEverything()
    {
        var f = await ArrangeMergeAsync();
        await using var connection = await Fixture.OpenConnectionAsync();

        await connection.ExecuteAsync(
            "CREATE FUNCTION audit.fail_test_merge() RETURNS trigger AS $$ " +
            "BEGIN RAISE EXCEPTION 'test-induced audit failure'; END; $$ LANGUAGE plpgsql");
        await connection.ExecuteAsync(
            "CREATE TRIGGER fail_test_merge BEFORE INSERT ON audit.audit_entries FOR EACH ROW " +
            "WHEN (NEW.entity_type = 'OperationType' AND NEW.action = 'Merged') EXECUTE FUNCTION audit.fail_test_merge()");
        HttpStatusCode status;
        try
        {
            status = (await Client.PostAsJsonAsync($"{Url}/{f.Source}/merge", new { TargetId = f.Target })).StatusCode;
        }
        finally
        {
            await connection.ExecuteAsync("DROP TRIGGER IF EXISTS fail_test_merge ON audit.audit_entries");
            await connection.ExecuteAsync("DROP FUNCTION IF EXISTS audit.fail_test_merge()");
        }

        status.Should().Be(HttpStatusCode.InternalServerError);
        await AssertNothingChangedAsync(connection, f);

        // Without the induced failure the same merge succeeds (the fixture itself is valid).
        var merge = await Client.PostAsJsonAsync($"{Url}/{f.Source}/merge", new { TargetId = f.Target });
        merge.StatusCode.Should().Be(HttpStatusCode.OK, await merge.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReferencingWrites_DuringMerge_WaitForTheTree_ThenRefuseTheArchivedSource()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var source = await CreateTypeAsync("Источник " + Guid.NewGuid().ToString("N")[..6]);

        // A «merge» holding the Expense tree: the exclusive tree lock, then archiving the source before commit.
        await using var merge = await Fixture.OpenConnectionAsync();
        await using var transaction = await merge.BeginTransactionAsync();
        await using (var lockCommand = new NpgsqlCommand(
                         "SELECT pg_advisory_xact_lock(hashtextextended('operation-type-tree:Expense', 0))", merge, transaction))
        {
            await lockCommand.ExecuteNonQueryAsync();
        }

        var writes = new[]
        {
            PostOperationAsync(wallet.Id, wallet.CurrencyId, source, 15m),
            PostPlanAsync(source, wallet.CurrencyId, "Во время слияния"),
            Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Бюджет " + Guid.NewGuid().ToString("N")[..6], OperationTypeIds = new[] { source } }),
        };

        await Task.Delay(TimeSpan.FromMilliseconds(800));
        writes.Should().OnlyContain(w => !w.IsCompleted, "a write referencing a type waits for the merge holding its tree");

        await using (var archive = new NpgsqlCommand(
                         "UPDATE reference_data.operation_types SET is_active = false WHERE id = @id", merge, transaction))
        {
            archive.Parameters.AddWithValue("id", source);
            await archive.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        var responses = await Task.WhenAll(writes);

        foreach (var response in responses)
        {
            ((int)response.StatusCode).Should().BeInRange(400, 499, await response.Content.ReadAsStringAsync());
        }

        await using var check = await Fixture.OpenConnectionAsync();
        var bySource = new (string, object)[] { ("source", source) };
        (await check.CountAsync("SELECT count(*) FROM operations.transactions WHERE operation_type_id = @source", bySource)).Should().Be(0);
        (await check.CountAsync("SELECT count(*) FROM planning.planned_transactions WHERE operation_type_id = @source", bySource)).Should().Be(0);
        (await check.CountAsync("SELECT count(*) FROM budgeting.expense_category_operation_types WHERE operation_type_id = @source", bySource))
            .Should().Be(0);
    }
}

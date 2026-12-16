using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Api.Maintenance;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Maintenance;

/// <summary>
/// ADR-0016: копирование прод-БД на staging. Роль «прода» играет общая БД коллекции (данные создаются через
/// обычный API), доступ к ней — отдельным пользователем только с SELECT, как на стенде. «Staging» — отдельная БД
/// на том же сервере, хост для неё поднимается с ProdCopy:Enabled. Общий хост коллекции (как прод) функции не имеет.
/// </summary>
public sealed class ProdCopyApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string ReaderRole = "prod_copy_reader";
    private const string ReaderPassword = "reader-pwd";
    private const string TargetDatabasePrefix = "prod_copy_target_";
    private const string Endpoint = "/api/v1/maintenance/prod-copy";

    private sealed record CopyTable(string Schema, string Table, long Rows);

    private sealed record CopyResult(IReadOnlyList<CopyTable> Tables, IReadOnlyList<string> AppliedMigrations);

    private sealed record Problem(string Type, int Status, string? Detail);

    private sealed record WalletPageResponse(IReadOnlyList<WalletResponse> Data);

    [Fact]
    public async Task WithoutProdCopySettings_EndpointsDoNotExist()
    {
        await AuthenticateAsync();

        (await Client.GetAsync(Endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.PostAsync(Endpoint, null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OnRailwayProductionEnvironment_EndpointsDoNotExistEvenWhenEnabled()
    {
        var sourceConnectionString = await PrepareReaderAsync();
        await using var host = TargetHost(sourceConnectionString, await RecreateTargetDatabaseAsync(), railwayEnvironment: "production");
        using var client = AuthenticatedClient(host);

        (await client.GetAsync(Endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Copy_ReplacesStandDataWithProductionData()
    {
        await AuthenticateAsync();
        var prodWallet = await Client.CreateWalletAsync(initialBalanceAmount: 150m, name: "Кошелек из прода");

        var sourceConnectionString = await PrepareReaderAsync();
        var targetConnectionString = await RecreateTargetDatabaseAsync();
        await using var host = TargetHost(sourceConnectionString, targetConnectionString);
        using var client = AuthenticatedClient(host);

        // Данные стенда до копирования — должны исчезнуть.
        await client.CreateWalletTypeAsync("Тип стенда");

        (await client.GetAsync(Endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
        var response = await client.PostAsync(Endpoint, null);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<CopyResult>())!;
        result.Tables.Should().Contain(t => t.Schema == "wallets" && t.Table == "wallets" && t.Rows == 1);
        result.AppliedMigrations.Should().BeEmpty("прод и стенд на одной версии кода");
        (await WalletTypeNamesAsync(client)).Should().NotContain("Тип стенда");

        var wallets = (await client.GetFromJsonAsync<WalletPageResponse>("/api/v1/wallets"))!.Data;
        wallets.Select(w => w.Name).Should().Equal("Кошелек из прода");
        wallets.Single().Id.Should().Be(prodWallet.Id);

        // Прод не изменился.
        (await Client.GetFromJsonAsync<WalletPageResponse>("/api/v1/wallets"))!.Data.Select(w => w.Id).Should().Equal(prodWallet.Id);
    }

    [Fact]
    public async Task Copy_WhenProductionHasMigrationUnknownToStand_IsRefusedAndStandIsUntouched()
    {
        var sourceConnectionString = await PrepareReaderAsync();
        var targetConnectionString = await RecreateTargetDatabaseAsync();
        await using var host = TargetHost(sourceConnectionString, targetConnectionString);
        using var client = AuthenticatedClient(host);
        await client.CreateWalletTypeAsync("Тип стенда");

        await ExecuteAsync(Fixture.ConnectionString,
            "INSERT INTO wallets.__ef_migrations_history (migration_id, product_version) VALUES ('99991231000000_FromTheFuture', '8.0.0')");
        try
        {
            var response = await client.PostAsync(Endpoint, null);

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var problem = await response.Content.ReadFromJsonAsync<Problem>();
            problem!.Type.Should().Be("https://lupexwallet/errors/prod-copy-not-possible");
            problem.Detail.Should().Contain("99991231000000_FromTheFuture");
            (await WalletTypeNamesAsync(client)).Should().Contain("Тип стенда");
        }
        finally
        {
            await ExecuteAsync(Fixture.ConnectionString,
                "DELETE FROM wallets.__ef_migrations_history WHERE migration_id = '99991231000000_FromTheFuture'");
        }
    }

    [Fact]
    public async Task Copy_WhenProductionIsOlder_AppliesStandMigrationsOnTopOfProductionData()
    {
        // «Прод» на версию старше: отдельная БД, последняя миграция Planning откатена (берётся из сборки, а не
        // записывается в тест: новая миграция Planning не должна ломать этот тест).
        string latestPlanning;
        var olderProd = await RecreateTargetDatabaseAsync();
        await using (var prodHost = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:LupexWallet", olderProd)))
        {
            using var scope = prodHost.Services.CreateScope();
            var planning = scope.ServiceProvider.GetRequiredService<LupexWallet.Planning.Infrastructure.PlanningDbContext>();
            latestPlanning = planning.Database.GetMigrations().Last();
            var previous = planning.Database.GetMigrations().TakeWhile(id => id != latestPlanning).Last();
            await planning.GetService<IMigrator>().MigrateAsync(previous);
        }

        var sourceConnectionString = await PrepareReaderAsync(olderProd);
        await using var host = TargetHost(sourceConnectionString, await RecreateTargetDatabaseAsync());
        using var client = AuthenticatedClient(host);

        var response = await client.PostAsync(Endpoint, null);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<CopyResult>())!;
        result.AppliedMigrations.Should().Equal($"planning: {latestPlanning}");
    }

    [Fact]
    public async Task ReaderRole_CannotWriteToProduction()
    {
        var sourceConnectionString = await PrepareReaderAsync();

        var act = () => ExecuteAsync(sourceConnectionString, "DELETE FROM wallets.wallets");

        await act.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == PostgresErrorCodes.InsufficientPrivilege);
    }

    private WebApplicationFactory<Program> TargetHost(string sourceConnectionString, string targetConnectionString, string? railwayEnvironment = null) =>
        Fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:LupexWallet", targetConnectionString);
            builder.UseSetting("ProdCopy:Enabled", "true");
            builder.UseSetting("ProdCopy:SourceConnectionString", sourceConnectionString);
            builder.UseSetting("RAILWAY_ENVIRONMENT_NAME", railwayEnvironment ?? "staging");
        });

    private HttpClient AuthenticatedClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        return client;
    }

    /// <summary>Пользователь «прода» только с правом чтения — как роль lupx_staging_reader на настоящем проде (ADR-0016 §2).</summary>
    private Task<string> PrepareReaderAsync() => PrepareReaderAsync(Fixture.ConnectionString);

    private static async Task<string> PrepareReaderAsync(string prodConnectionString)
    {
        await ExecuteAsync(prodConnectionString, $"""
            DO $$ BEGIN
              IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{ReaderRole}') THEN
                CREATE ROLE {ReaderRole} LOGIN PASSWORD '{ReaderPassword}';
              END IF;
            END $$;
            """);

        await using var connection = new NpgsqlConnection(prodConnectionString);
        await connection.OpenAsync();
        var schemas = new List<string>();
        await using (var command = new NpgsqlCommand(
                         "SELECT nspname FROM pg_namespace WHERE nspname NOT LIKE 'pg\\_%' AND nspname <> 'information_schema'", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                schemas.Add(reader.GetString(0));
            }
        }

        foreach (var schema in schemas)
        {
            await ExecuteAsync(prodConnectionString,
                $"GRANT USAGE ON SCHEMA \"{schema}\" TO {ReaderRole}; GRANT SELECT ON ALL TABLES IN SCHEMA \"{schema}\" TO {ReaderRole};");
        }

        return new NpgsqlConnectionStringBuilder(prodConnectionString)
        {
            Username = ReaderRole,
            Password = ReaderPassword,
            Pooling = false,
        }.ConnectionString;
    }

    /// <summary>Пустая БД «стенда»; хост с ProdCopy создаёт в ней схемы миграциями при старте, как настоящий стенд.</summary>
    private async Task<string> RecreateTargetDatabaseAsync()
    {
        // Своя БД на каждый тест: пул соединений прошлого хоста к ней не переиспользуется.
        var database = TargetDatabasePrefix + Guid.NewGuid().ToString("N");
        var admin = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = "postgres", Pooling = false };
        await ExecuteAsync(admin.ConnectionString, $"CREATE DATABASE \"{database}\"");
        return new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = database }.ConnectionString;
    }

    private static async Task<IReadOnlyList<string>> WalletTypeNamesAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/wallet-types");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var items = document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
            ? document.RootElement
            : document.RootElement.GetProperty("data");
        return items.EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToList();
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

using System.Net.Http.Json;
using LupexWallet.Api.Auth;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;
using Xunit;

namespace LupexWallet.IntegrationTests.Infrastructure;

/// <summary>
/// Поднимает один контейнер Postgres 16 и один WebApplicationFactory на весь коллекшн
/// тестов (не на каждый тест — дорого). Между тестами данные сбрасываются через Respawn
/// (см. <see cref="IntegrationTestBase"/>), схема остаётся смигрированной один раз.
/// </summary>
public sealed class ApiTestFixture : IAsyncLifetime
{
    private static readonly string[] Schemas = ["wallets", "reference_data", "operations", "balance_history", "exchange_rates", "budgeting", "funds", "debts", "planning"];

    /// <summary>
    /// Optional external database (for environments without Docker). When set, the database is
    /// dropped and recreated on start instead of starting a Testcontainers Postgres.
    /// </summary>
    private static readonly string? ExternalConnectionString =
        Environment.GetEnvironmentVariable("LUPEX_TEST_POSTGRES");

    /// <summary>
    /// Postgres image of the Testcontainers database; CI points it at a Docker Hub mirror
    /// (Docker Hub rate-limits the shared runners). Default: the Docker Hub image.
    /// </summary>
    private static readonly string PostgresImage =
        Environment.GetEnvironmentVariable("LUPEX_TEST_POSTGRES_IMAGE") is { Length: > 0 } image ? image : "postgres:16";

    private readonly PostgreSqlContainer? _container = ExternalConnectionString is null
        ? new PostgreSqlBuilder()
            .WithImage(PostgresImage)
            .WithDatabase("lupex_wallet")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build()
        : null;

    private string _connectionString = null!;
    private Respawner _respawner = null!;

    public LupexWalletApiFactory Factory { get; private set; } = null!;

    /// <summary>Нужен тестам, которые проверяют физические ограничения БД напрямую (например, CREATE RULE audit.audit_entries_no_update/no_delete) — не выразимо через HTTP API.</summary>
    public string ConnectionString => _connectionString;

    /// <summary>
    /// Токен, полученный один раз на весь прогон коллекции тестов — /auth/login защищен
    /// ограничением частоты (RateLimiting.cs: 5 попыток/минуту, единое на весь Host,
    /// docs/api/api-design.md), поэтому каждый тест НЕ должен логиниться заново (десятки
    /// тестов быстро исчерпали бы лимит и начали получать 429) — см. IntegrationTestBase.AuthenticateAsync.
    /// </summary>
    public string Token { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (_container is not null)
        {
            await _container.StartAsync();
            _connectionString = _container.GetConnectionString();
        }
        else
        {
            _connectionString = await RecreateExternalDatabaseAsync(ExternalConnectionString!);
        }
        TestDataBuilder.UseDatabase(_connectionString);

        Factory = new LupexWalletApiFactory(_connectionString);
        await Factory.MigrateAllAsync();

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = Schemas,
            TablesToIgnore =
            [
                .. Schemas.Select(schema => new Respawn.Graph.Table(schema, "__ef_migrations_history")),
                // Бывший системный справочник видов поведения: с issue #46 (ADR-0014 §2) не маппится,
                // но остаётся в БД до contract-миграции — по нему читают старый FK behavior_kind_id
                // миграционные тесты и backfill Operations. Respawn его не затирает.
                new Respawn.Graph.Table("reference_data", "operation_behavior_kinds"),
            ],
        });

        using var loginClient = Factory.CreateClient();
        var loginResponse = await loginClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(IntegrationTestBase.DevPassword));
        loginResponse.EnsureSuccessStatusCode();
        var body = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        Token = body!.Token;
    }

    public async Task ResetAsync()
    {
        Factory.Clock.Reset();

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await _respawner.ResetAsync(connection);

        // ADR-0006 ("Тестовая инфраструктура: audit.audit_entries и Respawn"): схема audit
        // намеренно не входит в SchemasToInclude — CREATE RULE ... ON DELETE ... DO INSTEAD
        // NOTHING (schema.md) превращает DELETE, который генерирует Respawn, в no-op, поэтому
        // Respawn не может сбросить эту таблицу. TRUNCATE не перехватывается CREATE RULE
        // (PostgreSQL не поддерживает ON TRUNCATE для RULE) и очищает её как обычно.
        await using var truncateCommand = connection.CreateCommand();
        truncateCommand.CommandText = "TRUNCATE TABLE audit.audit_entries;";
        await truncateCommand.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    private static async Task<string> RecreateExternalDatabaseAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database ?? "lupex_wallet_tests";
        var adminBuilder = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };

        await using var admin = new NpgsqlConnection(adminBuilder.ConnectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE); CREATE DATABASE \"{database}\";";
        await command.ExecuteNonQueryAsync();

        builder.Database = database;
        return builder.ConnectionString;
    }
}

[CollectionDefinition(nameof(ApiTestCollection))]
public sealed class ApiTestCollection : ICollectionFixture<ApiTestFixture>;

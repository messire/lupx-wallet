using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LupexWallet.Api.Maintenance;

public sealed record ProdCopyTableResult(string Schema, string Table, long Rows);

public sealed record ProdCopyResult(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyList<ProdCopyTableResult> Tables,
    IReadOnlyList<string> AppliedMigrations);

/// <summary>Копирование невозможно по существу (а не из-за сбоя): версия прода неизвестна staging-коду и т.п.</summary>
public sealed class ProdCopyException(string message) : Exception(message);

/// <summary>
/// Полная замена данных БД стенда копией прод-БД (ADR-0016) — репетиция релиза на реальных данных:
/// 1) из прода (READ ONLY, REPEATABLE READ — согласованный снимок) читается, какие миграции там применены;
/// 2) схемы всех модулей в БД стенда удаляются и создаются заново миграциями ровно до версии прода;
/// 3) данные всех таблиц переносятся бинарным COPY (внешние ключи на время загрузки не проверяются —
///    session_replication_role = replica, нужен суперпользователь БД стенда);
/// 4) применяются остальные миграции текущей версии кода — так же, как при старте после релиза.
/// </summary>
public sealed class ProdCopyService(
    IServiceScopeFactory scopeFactory,
    IOptions<ProdCopyOptions> options,
    ILogger<ProdCopyService> logger)
{
    private const string HistoryTable = "__ef_migrations_history";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    public bool TryStart() => Gate.Wait(0);

    /// <summary>Выполняет копирование; вызывать только после успешного <see cref="TryStart"/>.</summary>
    public async Task<ProdCopyResult> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await RunCoreAsync(cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<ProdCopyResult> RunCoreAsync(CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        using var scope = scopeFactory.CreateScope();
        var contexts = ModuleDatabases.Resolve(scope.ServiceProvider).ToList();
        var schemas = contexts.Select(SchemaOf).ToList();

        var targetConnectionString = contexts[0].Database.GetConnectionString()
            ?? throw new InvalidOperationException("Не задана строка подключения к БД стенда.");

        await using var source = new NpgsqlConnection(options.Value.SourceConnectionString);
        await source.OpenAsync(cancellationToken);
        await ExecuteAsync(source, "SET SESSION CHARACTERISTICS AS TRANSACTION READ ONLY", cancellationToken);
        await using var sourceTransaction = await source.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        await ExecuteAsync(source, "SET TRANSACTION READ ONLY", cancellationToken);

        // 1. Версия прода по каждому модулю.
        var sourceVersions = new Dictionary<DbContext, string?>();
        foreach (var context in contexts)
        {
            var applied = await ReadAppliedMigrationsAsync(source, SchemaOf(context), cancellationToken);
            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var unknown = applied.Where(id => !known.Contains(id)).ToList();
            if (unknown.Count > 0)
            {
                throw new ProdCopyException(
                    $"В проде в схеме «{SchemaOf(context)}» применены миграции, которых нет в коде стенда: " +
                    $"{string.Join(", ", unknown)}. Стенд старше прода — сначала выложите на staging текущую версию.");
            }

            sourceVersions[context] = applied.Count == 0 ? null : applied.Max(StringComparer.Ordinal);
        }

        logger.LogWarning("ProdCopy: замена данных стенда копией прода начата.");

        // 2. Структура стенда = структура прода.
        await using (var target = new NpgsqlConnection(targetConnectionString))
        {
            await target.OpenAsync(cancellationToken);
            foreach (var schema in schemas)
            {
                await ExecuteAsync(target, $"DROP SCHEMA IF EXISTS {Quote(schema)} CASCADE", cancellationToken);
            }
        }

        foreach (var context in contexts)
        {
            var version = sourceVersions[context];
            if (version is not null)
            {
                await context.GetService<IMigrator>().MigrateAsync(version, cancellationToken);
            }
        }

        // 3. Данные.
        var tables = new List<ProdCopyTableResult>();
        await using (var target = new NpgsqlConnection(targetConnectionString))
        {
            await target.OpenAsync(cancellationToken);
            await using var targetTransaction = await target.BeginTransactionAsync(cancellationToken);
            await ExecuteAsync(target, "SET LOCAL session_replication_role = replica", cancellationToken);

            var targetTables = await ReadTablesAsync(target, schemas, cancellationToken);
            if (targetTables.Count > 0)
            {
                // Сид-данные, вставленные миграциями, заменяются данными прода.
                var list = string.Join(", ", targetTables.Select(t => $"{Quote(t.Schema)}.{Quote(t.Table)}"));
                await ExecuteAsync(target, $"TRUNCATE {list}", cancellationToken);
            }

            var sourceTables = await ReadTablesAsync(source, schemas, cancellationToken);
            foreach (var table in sourceTables)
            {
                if (!targetTables.Contains(table))
                {
                    throw new ProdCopyException(
                        $"Таблица {table.Schema}.{table.Table} есть в проде, но не создана миграциями той же версии на стенде.");
                }

                var rows = await CopyTableAsync(source, target, table, cancellationToken);
                tables.Add(new ProdCopyTableResult(table.Schema, table.Table, rows));
            }

            await ResetSequencesAsync(target, schemas, cancellationToken);
            await targetTransaction.CommitAsync(cancellationToken);
        }

        await sourceTransaction.CommitAsync(cancellationToken);

        // 4. Миграции текущей версии кода поверх данных прода — как при старте после релиза.
        var appliedMigrations = new List<string>();
        foreach (var context in contexts)
        {
            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            await context.Database.MigrateAsync(cancellationToken);
            appliedMigrations.AddRange(pending.Select(id => $"{SchemaOf(context)}: {id}"));
        }

        logger.LogWarning(
            "ProdCopy: готово, таблиц {Tables}, строк {Rows}, применено миграций {Migrations}.",
            tables.Count, tables.Sum(t => t.Rows), appliedMigrations.Count);

        return new ProdCopyResult(startedAt, DateTimeOffset.UtcNow, tables, appliedMigrations);
    }

    private static string SchemaOf(DbContext context) =>
        context.Model.GetDefaultSchema()
        ?? throw new InvalidOperationException($"{context.GetType().Name} не задаёт схему по умолчанию.");

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<string>> ReadAppliedMigrationsAsync(
        NpgsqlConnection connection, string schema, CancellationToken cancellationToken)
    {
        await using var exists = new NpgsqlCommand("SELECT to_regclass(@name) IS NOT NULL", connection);
        exists.Parameters.AddWithValue("name", $"{Quote(schema)}.{Quote(HistoryTable)}");
        if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
        {
            return [];
        }

        var result = new List<string>();
        await using var command = new NpgsqlCommand(
            $"SELECT migration_id FROM {Quote(schema)}.{Quote(HistoryTable)}", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private sealed record TableName(string Schema, string Table);

    private static async Task<HashSet<TableName>> ReadTablesAsync(
        NpgsqlConnection connection, IReadOnlyList<string> schemas, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT table_schema, table_name
            FROM information_schema.tables
            WHERE table_type = 'BASE TABLE' AND table_schema = ANY(@schemas) AND table_name <> @history
            ORDER BY table_schema, table_name
            """, connection);
        command.Parameters.AddWithValue("schemas", schemas.ToArray());
        command.Parameters.AddWithValue("history", HistoryTable);
        var result = new HashSet<TableName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new TableName(reader.GetString(0), reader.GetString(1)));
        }

        return result;
    }

    private static async Task<List<string>> ReadCopyableColumnsAsync(
        NpgsqlConnection connection, TableName table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = @schema AND table_name = @table AND is_generated = 'NEVER'
            ORDER BY ordinal_position
            """, connection);
        command.Parameters.AddWithValue("schema", table.Schema);
        command.Parameters.AddWithValue("table", table.Table);
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static async Task<long> CopyTableAsync(
        NpgsqlConnection source, NpgsqlConnection target, TableName table, CancellationToken cancellationToken)
    {
        var sourceColumns = await ReadCopyableColumnsAsync(source, table, cancellationToken);
        var targetColumns = (await ReadCopyableColumnsAsync(target, table, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var missing = sourceColumns.Where(c => !targetColumns.Contains(c)).ToList();
        if (missing.Count > 0)
        {
            throw new ProdCopyException(
                $"В таблице {table.Schema}.{table.Table} на стенде нет колонок прода: {string.Join(", ", missing)}.");
        }

        if (sourceColumns.Count == 0)
        {
            return 0;
        }

        var qualified = $"{Quote(table.Schema)}.{Quote(table.Table)}";
        var columnList = string.Join(", ", sourceColumns.Select(Quote));

        await using (var reader = await source.BeginRawBinaryCopyAsync(
                         $"COPY (SELECT {columnList} FROM {qualified}) TO STDOUT (FORMAT BINARY)", cancellationToken))
        await using (var writer = await target.BeginRawBinaryCopyAsync(
                         $"COPY {qualified} ({columnList}) FROM STDIN (FORMAT BINARY)", cancellationToken))
        {
            await reader.CopyToAsync(writer, cancellationToken);
        }

        await using var count = new NpgsqlCommand($"SELECT count(*) FROM {qualified}", target);
        return (long)(await count.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Последовательности (serial/identity) — за максимальное скопированное значение.</summary>
    private static async Task ResetSequencesAsync(
        NpgsqlConnection target, IReadOnlyList<string> schemas, CancellationToken cancellationToken)
    {
        var owned = new List<(string Sequence, string Table, string Column)>();
        await using (var command = new NpgsqlCommand(
                         """
                         SELECT quote_ident(sn.nspname) || '.' || quote_ident(s.relname),
                                quote_ident(tn.nspname) || '.' || quote_ident(t.relname),
                                quote_ident(a.attname)
                         FROM pg_class s
                         JOIN pg_namespace sn ON sn.oid = s.relnamespace
                         JOIN pg_depend d ON d.objid = s.oid AND d.classid = 'pg_class'::regclass AND d.deptype IN ('a', 'i')
                         JOIN pg_class t ON t.oid = d.refobjid
                         JOIN pg_namespace tn ON tn.oid = t.relnamespace
                         JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = d.refobjsubid
                         WHERE s.relkind = 'S' AND sn.nspname = ANY(@schemas)
                         """, target))
        {
            command.Parameters.AddWithValue("schemas", schemas.ToArray());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                owned.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var (sequence, table, column) in owned)
        {
            await ExecuteAsync(
                target,
                $"SELECT setval('{sequence.Replace("'", "''")}', COALESCE((SELECT max({column}) FROM {table}), 0) + 1, false)",
                cancellationToken);
        }
    }
}

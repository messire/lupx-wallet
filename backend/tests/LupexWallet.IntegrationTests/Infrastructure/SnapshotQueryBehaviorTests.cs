using System.Transactions;
using FluentAssertions;
using LupexWallet.ReferenceData.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Infrastructure;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Infrastructure;

/// <summary>
/// ADR-0017 §9: запрос с маркером <see cref="ISnapshotQuery{TResponse}"/> читает DbContext разных
/// модулей из одного снимка RepeatableRead (одна транзакция, один backend PostgreSQL, без эскалации
/// в распределённую транзакцию), а запись, зафиксированная параллельно посередине запроса, не видна.
/// Проверка идёт через настоящий конвейер MediatR Host (Program.cs): тестовые запросы и обработчики
/// добавляются в DI производной фабрики, behaviors — те же, что в продакшене.
///
/// Оба DbContext читают одну и ту же таблицу <c>reference_data.available_currencies</c> сырым SQL:
/// проверяется общий снимок соединений разных DbContext, а не модель конкретного модуля.
/// </summary>
[Collection(nameof(ApiTestCollection))]
public sealed class SnapshotQueryBehaviorTests(ApiTestFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private ProbeHooks _hooks = null!;

    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();

        _hooks = new ProbeHooks();
        _factory = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_hooks);
            services.AddTransient<IRequestHandler<SnapshotProbeQuery, ProbeResult>, SnapshotProbeHandler>();
            services.AddTransient<IRequestHandler<PlainProbeQuery, ProbeResult>, PlainProbeHandler>();
            services.AddTransient<IRequestHandler<OverlappingProbeQuery, ProbeResult>, OverlappingProbeHandler>();
        }));
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Snapshot_query_reads_two_db_contexts_from_one_snapshot_and_misses_concurrent_commit()
    {
        await InsertCurrencyOutsideTransactionAsync("AAA");
        _hooks.BetweenReads = () => InsertCurrencyOutsideTransactionAsync("BBB");

        var result = await SendAsync(new SnapshotProbeQuery());

        result.First.Isolation.Should().Be("repeatable read");
        result.Second.Isolation.Should().Be("repeatable read");
        result.Second.BackendPid.Should().Be(result.First.BackendPid, "оба DbContext работают через одно физическое соединение — без распределённой транзакции");
        result.Second.TransactionStartedAt.Should().Be(result.First.TransactionStartedAt, "оба чтения идут в одной транзакции");
        result.First.CurrencyCount.Should().Be(1);
        result.Second.CurrencyCount.Should().Be(1, "запись, зафиксированная после начала снимка, не видна до конца запроса");

        (await CountCurrenciesOutsideTransactionAsync()).Should().Be(2, "параллельная запись зафиксирована и видна после запроса");
    }

    [Fact]
    public async Task Plain_query_without_marker_sees_concurrent_commit()
    {
        await InsertCurrencyOutsideTransactionAsync("AAA");
        _hooks.BetweenReads = () => InsertCurrencyOutsideTransactionAsync("BBB");

        var result = await SendAsync(new PlainProbeQuery());

        result.First.Isolation.Should().Be("read committed");
        result.First.CurrencyCount.Should().Be(1);
        result.Second.CurrencyCount.Should().Be(2, "без маркера каждый оператор видит последние зафиксированные данные");
    }

    /// <summary>
    /// Ограничение стратегии (ADR-0017 §9), зафиксированное тестом: если обработчик держит соединение
    /// одного DbContext открытым и в это время читает другим, Npgsql не эскалирует транзакцию в
    /// распределённую и не бросает исключение — второе соединение подключается к той же
    /// ambient-транзакции как отдельная транзакция PostgreSQL (свой backend, свой снимок). Согласованность
    /// молча теряется, поэтому правило «чтения строго последовательно, соединения не держать открытыми»
    /// обязательно для обработчиков <see cref="ISnapshotQuery{TResponse}"/>.
    /// </summary>
    [Fact]
    public async Task Snapshot_query_with_two_connections_open_at_once_silently_reads_two_snapshots()
    {
        await InsertCurrencyOutsideTransactionAsync("AAA");
        _hooks.BetweenReads = () => InsertCurrencyOutsideTransactionAsync("BBB");

        var result = await SendAsync(new OverlappingProbeQuery());

        result.First.Isolation.Should().Be("repeatable read");
        result.Second.Isolation.Should().Be("repeatable read");
        result.Second.BackendPid.Should().NotBe(result.First.BackendPid, "второе одновременно открытое соединение — другой backend");
        result.First.CurrencyCount.Should().Be(1);
        result.Second.CurrencyCount.Should().Be(2, "у второго соединения своя транзакция и свой, более поздний снимок");
    }

    [Fact]
    public async Task Snapshot_query_inside_existing_transaction_joins_it_without_error()
    {
        await InsertCurrencyOutsideTransactionAsync("AAA");

        ProbeResult result;
        using (var outer = new TransactionScope(
                   TransactionScopeOption.Required,
                   new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted },
                   TransactionScopeAsyncFlowOption.Enabled))
        {
            result = await SendAsync(new SnapshotProbeQuery());
            outer.Complete();
        }

        result.First.Isolation.Should().Be("read committed", "вложенный запрос присоединяется к уже открытой транзакции");
        result.Second.BackendPid.Should().Be(result.First.BackendPid);
        result.Second.CurrencyCount.Should().Be(1);
    }

    [Fact]
    public void Application_clock_is_replaceable_in_tests()
    {
        var clock = fixture.Factory.Services.GetRequiredService<TimeProvider>();
        clock.Should().BeSameAs(fixture.Factory.Clock);

        var asOf = new DateTimeOffset(2026, 12, 6, 10, 30, 0, TimeSpan.Zero);
        fixture.Factory.Clock.SetUtcNow(asOf);
        clock.GetUtcNow().Should().Be(asOf);

        fixture.Factory.Clock.Reset();
        clock.GetUtcNow().Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    private async Task<ProbeResult> SendAsync(IRequest<ProbeResult> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(query);
    }

    /// <summary>
    /// Отдельное соединение с Enlist=false: запись фиксируется сразу и не подключается к ambient-транзакции
    /// запроса, даже если вызвана изнутри обработчика (как параллельный клиент).
    /// </summary>
    private async Task InsertCurrencyOutsideTransactionAsync(string code)
    {
        await using var connection = new NpgsqlConnection(NonEnlistingConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO reference_data.available_currencies (code, name, refreshed_at) VALUES (@code, @code, now())";
        command.Parameters.AddWithValue("code", code);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountCurrenciesOutsideTransactionAsync()
    {
        await using var connection = new NpgsqlConnection(NonEnlistingConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM reference_data.available_currencies";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private string NonEnlistingConnectionString() =>
        new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Enlist = false }.ConnectionString;

    public sealed record SnapshotProbeQuery : IRequest<ProbeResult>, ISnapshotQuery<ProbeResult>;

    public sealed record PlainProbeQuery : IRequest<ProbeResult>, IQuery<ProbeResult>;

    public sealed record OverlappingProbeQuery : IRequest<ProbeResult>, ISnapshotQuery<ProbeResult>;

    public sealed record ProbeResult(ReadObservation First, ReadObservation Second);

    public sealed record ReadObservation(int BackendPid, DateTime TransactionStartedAt, string Isolation, long CurrencyCount);

    public sealed class ProbeHooks
    {
        public Func<Task> BetweenReads { get; set; } = () => Task.CompletedTask;
    }

    /// <summary>Первое чтение — через DbContext ReferenceData, второе — через DbContext Wallets; между ними — хук теста.</summary>
    public abstract class ProbeHandlerBase(ReferenceDataDbContext referenceData, WalletsDbContext wallets, ProbeHooks hooks)
    {
        protected ReferenceDataDbContext ReferenceData { get; } = referenceData;

        // Имена колонок — snake_case: модули используют соглашение именования snake_case и для SqlQueryRaw.
        private const string ObservationSql =
            """
            SELECT pg_backend_pid() AS backend_pid,
                   now() AS transaction_started_at,
                   current_setting('transaction_isolation') AS isolation,
                   (SELECT count(*) FROM reference_data.available_currencies) AS currency_count
            """;

        protected async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken)
        {
            var first = await ReferenceData.Database.SqlQueryRaw<ReadObservation>(ObservationSql).SingleAsync(cancellationToken);
            await hooks.BetweenReads();
            var second = await wallets.Database.SqlQueryRaw<ReadObservation>(ObservationSql).SingleAsync(cancellationToken);
            return new ProbeResult(first, second);
        }
    }

    public sealed class SnapshotProbeHandler(ReferenceDataDbContext referenceData, WalletsDbContext wallets, ProbeHooks hooks)
        : ProbeHandlerBase(referenceData, wallets, hooks), IRequestHandler<SnapshotProbeQuery, ProbeResult>
    {
        public Task<ProbeResult> Handle(SnapshotProbeQuery request, CancellationToken cancellationToken) => ProbeAsync(cancellationToken);
    }

    public sealed class PlainProbeHandler(ReferenceDataDbContext referenceData, WalletsDbContext wallets, ProbeHooks hooks)
        : ProbeHandlerBase(referenceData, wallets, hooks), IRequestHandler<PlainProbeQuery, ProbeResult>
    {
        public Task<ProbeResult> Handle(PlainProbeQuery request, CancellationToken cancellationToken) => ProbeAsync(cancellationToken);
    }

    /// <summary>Нарушает правило ADR-0017 §9: держит соединение ReferenceData открытым и читает Wallets — второе физическое соединение.</summary>
    public sealed class OverlappingProbeHandler(ReferenceDataDbContext referenceData, WalletsDbContext wallets, ProbeHooks hooks)
        : ProbeHandlerBase(referenceData, wallets, hooks), IRequestHandler<OverlappingProbeQuery, ProbeResult>
    {
        public async Task<ProbeResult> Handle(OverlappingProbeQuery request, CancellationToken cancellationToken)
        {
            await ReferenceData.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                return await ProbeAsync(cancellationToken);
            }
            finally
            {
                await ReferenceData.Database.CloseConnectionAsync();
            }
        }
    }
}

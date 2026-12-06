using System.Transactions;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.Extensions.Logging;

namespace LupexWallet.BuildingBlocks.Infrastructure;

/// <summary>
/// Оборачивает обработку <see cref="ISnapshotQuery{TResponse}"/> в TransactionScope с
/// <see cref="IsolationLevel.RepeatableRead"/> (ADR-0017 §9): в PostgreSQL все операторы такой
/// транзакции видят снимок, взятый на её первом операторе, — DbContext всех модулей читают одно
/// согласованное состояние БД, а записи, зафиксированные позже, не видны.
///
/// Механизм тот же, что у <see cref="TransactionBehavior{TRequest,TResponse}"/>: каждый DbContext
/// открывает своё NpgsqlConnection, которое подключается к ambient-транзакции; когда EF Core
/// закрывает его после оператора, Npgsql оставляет физическое соединение привязанным к транзакции
/// и отдаёт его следующему соединению, открытому в той же транзакции. Поэтому все чтения идут
/// через один backend PostgreSQL и одну транзакцию — при условии, что два соединения не открыты
/// одновременно (параллельные чтения, явно открытое соединение DbContext или недочитанный
/// потоковый запрос открыли бы второе физическое соединение, т.е. распределённую транзакцию,
/// которую Npgsql не поддерживает).
///
/// Scope никогда не завершается (Complete не вызывается): транзакция откатывается, запрос не может
/// зафиксировать запись. Если ambient-транзакция уже есть (запрос отправлен изнутри команды или
/// другого снимочного запроса), behavior присоединяется к ней без изменений — вложенный scope
/// с другим уровнем изоляции System.Transactions не допускает.
/// </summary>
public sealed class SnapshotQueryBehavior<TRequest, TResponse>(ILogger<SnapshotQueryBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull, ISnapshotQuery<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;

        if (Transaction.Current is not null)
        {
            logger.LogDebug(
                "Запрос {RequestName} выполняется внутри уже открытой транзакции ({IsolationLevel}) — отдельный снимок не открывается",
                requestName,
                Transaction.Current.IsolationLevel);
            return await next();
        }

        logger.LogDebug("Открытие снимка RepeatableRead для запроса {RequestName}", requestName);

        using var scope = new TransactionScope(
            TransactionScopeOption.Required,
            new TransactionOptions { IsolationLevel = IsolationLevel.RepeatableRead },
            TransactionScopeAsyncFlowOption.Enabled);

        // scope.Complete() намеренно не вызывается: транзакция только для чтения откатывается.
        return await next();
    }
}

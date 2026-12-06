namespace LupexWallet.SharedKernel;

/// <summary>
/// Command/query markers with no dependency on MediatR (the Domain layer must not see
/// MediatR transitively through SharedKernel). Concrete commands/queries in modules'
/// Application layer implement both MediatR.IRequest&lt;TResponse&gt; (for dispatching)
/// and one of these markers, so TransactionBehavior in BuildingBlocks.Infrastructure
/// applies only to commands, not queries.
/// </summary>
public interface ICommand<out TResponse>
{
}

public interface IQuery<out TResponse>
{
}

/// <summary>
/// Маркер запроса, который читает данные всех модулей из одного согласованного снимка
/// (ADR-0017 §9): SnapshotQueryBehavior (BuildingBlocks.Infrastructure) оборачивает обработчик
/// в транзакцию RepeatableRead. Обработчик такого запроса читает DbContext модулей строго
/// последовательно — не параллельно и без двух одновременно открытых соединений.
/// </summary>
public interface ISnapshotQuery<out TResponse> : IQuery<TResponse>
{
}

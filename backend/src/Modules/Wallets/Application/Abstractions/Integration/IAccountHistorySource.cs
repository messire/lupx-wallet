using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Consumer-owned port (ADR-0001 §2, way d; ADR-0012 М16, К8; ADR-0013 §3): "does this account have
/// history" — operations on the account and spill parts taken from it, soft-deleted ones and transfer legs
/// included; snapshots and balance corrections are not history (as for a wallet, ADR-0002 §2). An account
/// without history is deleted, an account with history is archived. Exactly one implementation is expected —
/// Operations.Infrastructure (W1). An empty implementation list is a DI configuration error, not "no history".
/// </summary>
public interface IAccountHistorySource
{
    Task<bool> HasHistoryAsync(AccountId accountId, CancellationToken cancellationToken);
}

/// <summary>Aggregation over all registered sources with the fail-fast empty-list check (as IWalletHistorySource).</summary>
public static class AccountHistorySourceExtensions
{
    public static async Task<bool> AnyHasHistoryAsync(
        this IEnumerable<IAccountHistorySource> sources, AccountId accountId, CancellationToken cancellationToken)
    {
        var materializedSources = sources as ICollection<IAccountHistorySource> ?? sources.ToList();
        if (materializedSources.Count == 0)
        {
            throw new InvalidOperationException(
                "Не зарегистрировано ни одной реализации IAccountHistorySource — ожидалась реализация " +
                "Operations.Infrastructure (ADR-0013 §3). Пустой список — ошибка конфигурации DI, не " +
                "«истории нет» (ADR-0001 §2).");
        }

        // Sequentially: the sources share one connection inside the command's TransactionScope.
        foreach (var source in materializedSources)
        {
            if (await source.HasHistoryAsync(accountId, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }
}

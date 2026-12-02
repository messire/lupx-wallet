using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Consumer-owned port (ADR-0001 §2, way d; ADR-0010 §4; ADR-0013 §3): "does this account hold a reserve of
/// an active fund". An account with a reserve cannot be deleted or archived until the reserve is released
/// (as a wallet, IWalletReservationProbe). Exactly one implementation is expected — Funds.Infrastructure (W1).
/// An empty implementation list is a DI configuration error, not "no reserve".
/// </summary>
public interface IAccountReservationProbe
{
    Task<bool> HasActiveReservationsAsync(AccountId accountId, CancellationToken cancellationToken);
}

/// <summary>Aggregation over all registered probes with the fail-fast empty-list check.</summary>
public static class AccountReservationProbeExtensions
{
    public static async Task<bool> AnyHasActiveReservationsAsync(
        this IEnumerable<IAccountReservationProbe> probes, AccountId accountId, CancellationToken cancellationToken)
    {
        var materializedProbes = probes as ICollection<IAccountReservationProbe> ?? probes.ToList();
        if (materializedProbes.Count == 0)
        {
            throw new InvalidOperationException(
                "Не зарегистрировано ни одной реализации IAccountReservationProbe — ожидалась реализация " +
                "Funds.Infrastructure (ADR-0013 §3). Пустой список — ошибка конфигурации DI, не «резервов нет» " +
                "(ADR-0001 §2).");
        }

        // Sequentially: the probes share one connection inside the command's TransactionScope.
        foreach (var probe in materializedProbes)
        {
            if (await probe.HasActiveReservationsAsync(accountId, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }
}

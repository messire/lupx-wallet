namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Data transfer of the migration SnapshotsPerAccount (ADR-0012 М5, М13; ADR-0013 §2, §8; docs/PROGRESS.md,
/// stage 2, section 3): every existing snapshot belongs to the only account of its wallet, and that account
/// has the wallet's id (AccountId.OfMigratedWallet), so <c>account_id = wallet_id</c> — no read of the Wallets
/// schema and no dependency on the order of module migrations. Public so that it can be re-run by hand and
/// from integration tests.
/// <list type="bullet">
/// <item>Idempotent: only rows with <c>account_id IS NULL</c> are touched.</item>
/// <item>Nothing is deleted: wallet_id, balances and dates stay as they are.</item>
/// </list>
/// </summary>
public static class SnapshotsPerAccountTransfer
{
    public const string Sql = """
        UPDATE balance_history.balance_snapshots
        SET account_id = wallet_id
        WHERE account_id IS NULL;
        """;
}

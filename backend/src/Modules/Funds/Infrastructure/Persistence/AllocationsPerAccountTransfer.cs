namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// One-off SQL data transfer of the migration AllocationsPerAccount (ADR-0012 М3, М5; ADR-0013 §2; docs/PROGRESS.md,
/// stage 2, section 3): allocations, linked releases and spendings of funds move from wallets to accounts. The single
/// account of a migrated wallet has the wallet's id, so <c>account_id = wallet_id</c> — no read of another schema and no
/// dependency on the order of the module migrations. The currency of an allocation and of a spending is the fund
/// currency: before stage 2 a reserve and a spending were allowed only from a wallet in the fund currency
/// (FundWalletCurrencyMismatch, FundSpendingCurrencyMismatch).
/// <list type="bullet">
/// <item>Idempotent: every statement touches only rows still <c>IS NULL</c>, so a repeated run changes nothing.</item>
/// <item>Nothing is deleted or overwritten: wallet_id stays in all three tables (denormalized wallet of the account).</item>
/// </list>
/// Public so that integration tests can run it on rows seeded in the old shape.
/// </summary>
public static class AllocationsPerAccountTransfer
{
    public const string Sql = """
        UPDATE funds.fund_allocations
        SET account_id = wallet_id
        WHERE account_id IS NULL;

        UPDATE funds.fund_allocations a
        SET currency_id = f.currency_id
        FROM funds.funds f
        WHERE f.id = a.fund_id AND a.currency_id IS NULL;

        UPDATE funds.fund_linked_releases
        SET account_id = wallet_id
        WHERE account_id IS NULL;

        UPDATE funds.fund_spendings
        SET account_id = wallet_id
        WHERE account_id IS NULL;

        UPDATE funds.fund_spendings s
        SET currency_id = f.currency_id
        FROM funds.funds f
        WHERE f.id = s.fund_id AND s.currency_id IS NULL;
        """;
}

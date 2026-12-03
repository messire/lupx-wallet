namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// One-off SQL transfer "wallet → one account" (ADR-0012 М5, ADR-0013 §2; docs/PROGRESS.md, stage 2, section 3),
/// run by the migration AddAccounts after the schema change. Public so that integration tests (and an operator,
/// by hand) can run it again on rows in the pre-stage-2 shape.
/// <list type="bullet">
/// <item>Every wallet that still has its legacy currency (currency_id IS NOT NULL) and no account yet gets one
/// account with <c>id = wallet.id</c> (other schemas then move their references as <c>account_id = wallet_id</c>):
/// currency, initial and current balance, accounting start date and created_at of the wallet; not archived (the
/// archive flag of the wallet stays on the wallet).</item>
/// <item><c>display_currency_id = currency_id</c> where it is not set yet.</item>
/// <item>Idempotent: <c>NOT EXISTS</c> on the wallet's accounts, <c>ON CONFLICT DO NOTHING</c> and
/// <c>WHERE display_currency_id IS NULL</c> — a repeated run changes nothing. Wallets created after the
/// migration have no legacy currency and are skipped.</item>
/// <item>Nothing is deleted: the legacy columns currency_id, initial_balance_amount, current_balance_amount
/// stay as a snapshot at migration time (dropping them needs the owner's approval).</item>
/// </list>
/// </summary>
public static class WalletsToAccountsTransfer
{
    public const string Sql = """
        INSERT INTO wallets.accounts
            (id, wallet_id, currency_id, initial_balance_amount, current_balance_amount, accounting_start_date, is_archived, created_at)
        SELECT w.id, w.id, w.currency_id, w.initial_balance_amount, w.current_balance_amount, w.accounting_start_date, FALSE, w.created_at
        FROM wallets.wallets w
        WHERE w.currency_id IS NOT NULL
          AND w.initial_balance_amount IS NOT NULL
          AND w.current_balance_amount IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM wallets.accounts a WHERE a.wallet_id = w.id)
        ON CONFLICT DO NOTHING;

        UPDATE wallets.wallets
        SET display_currency_id = currency_id
        WHERE display_currency_id IS NULL AND currency_id IS NOT NULL;
        """;
}

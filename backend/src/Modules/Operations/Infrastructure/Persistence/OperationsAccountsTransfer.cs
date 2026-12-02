namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// Stage 2 data transfer of the Operations schema to accounts (ADR-0012 М5, ADR-0013 §2; docs/PROGRESS.md, «Этап 2»,
/// section 3): the account of a migrated wallet has the wallet's id, so every reference is copied from the wallet
/// column — operations (and balance corrections) get account_id = wallet_id, transfers get source/target_account_id =
/// source/target_wallet_id, target_amount = amount and target_currency_id = currency_id (one currency before stage 2).
/// No other schema is read, nothing is deleted. Idempotent (only NULL columns are filled), so it can be re-run by hand;
/// the migration <c>AddAccounts</c> runs it before the columns become NOT NULL.
/// </summary>
public static class OperationsAccountsTransfer
{
    public const string Sql = @"
UPDATE operations.operations SET account_id = wallet_id WHERE account_id IS NULL;
UPDATE operations.transfers SET source_account_id = source_wallet_id WHERE source_account_id IS NULL;
UPDATE operations.transfers SET target_account_id = target_wallet_id WHERE target_account_id IS NULL;
UPDATE operations.transfers SET target_amount = amount WHERE target_amount IS NULL;
UPDATE operations.transfers SET target_currency_id = currency_id WHERE target_currency_id IS NULL;";
}

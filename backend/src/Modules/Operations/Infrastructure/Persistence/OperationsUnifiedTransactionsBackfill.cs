namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// Issue #46 backfill (ADR-0014 §5, §8; docs/PROGRESS.md, П46.4): copies the pre-#46 rows into operations.transactions
/// and operations.postings, keeping every id.
/// <list type="bullet">
/// <item>a regular operation or a correction (<c>transfer_id IS NULL</c>): transaction id = operation id; its Main posting
/// id = operation id, amount = applied_delta_amount on account_id;</item>
/// <item>a spill part: a Spill posting with the id of the part, position + 1;</item>
/// <item>a transfer: transaction id = transfer id (kind Transfer, the deletion moment of the transfer), the two postings
/// carry the ids and the amounts of the former legs; Rate = target_amount / amount, IsManualRate = false (not stored
/// before).</item>
/// </list>
/// The kind of a regular operation: StatedBalanceCorrection for a correction; DeltaAdjustment when it has an adjustment
/// mode; otherwise the behavior of its operation type — read from <c>operation_types.behavior_kind</c> when the column
/// exists (ReferenceData, issue #46), else through the former <c>behavior_kind_id → operation_behavior_kinds.code</c>
/// (Adjustment → DeltaAdjustment); a type that cannot be read (only in tests) falls back to the former sign rule
/// (a negative delta or a spill — Expense, otherwise Income). Other schemas are read only when they exist.
/// <para>
/// The old tables are neither changed nor deleted. Idempotent (<c>ON CONFLICT (id) DO NOTHING</c>): the migration
/// <c>UnifiedTransactions</c> runs it once; backend/scripts/issue46-catchup.sql repeats it and also brings over the rows
/// the old version changed during the deploy window.
/// </para>
/// </summary>
public static class OperationsUnifiedTransactionsBackfill
{
    /// <summary>Fills the temporary table issue46_type_behavior (operation type id → kind code).</summary>
    public const string TypeBehaviorSql = @"
DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;
CREATE TEMP TABLE issue46_type_behavior (id uuid PRIMARY KEY, code text NOT NULL);
DO $$
BEGIN
    IF to_regclass('reference_data.operation_types') IS NULL THEN
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT id, behavior_kind FROM reference_data.operation_types WHERE behavior_kind IS NOT NULL
                 ON CONFLICT (id) DO NOTHING';
    END IF;

    IF to_regclass('reference_data.operation_behavior_kinds') IS NOT NULL
       AND EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind_id') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT ot.id, CASE bk.code WHEN ''Adjustment'' THEN ''DeltaAdjustment'' ELSE bk.code END
                 FROM reference_data.operation_types ot
                 JOIN reference_data.operation_behavior_kinds bk ON bk.id = ot.behavior_kind_id
                 ON CONFLICT (id) DO NOTHING';
    END IF;
END $$;";

    /// <summary>The kind of a row of operations.operations (alias o, type behavior alias tb), as an SQL expression.</summary>
    public const string KindExpression = @"
CASE
    WHEN o.is_correction THEN 'StatedBalanceCorrection'
    WHEN o.adjustment_mode IS NOT NULL THEN 'DeltaAdjustment'
    WHEN tb.code IN ('Income', 'Expense', 'DeltaAdjustment') THEN tb.code
    WHEN o.applied_delta_amount < 0
         OR EXISTS (SELECT 1 FROM operations.operation_spill_parts sp WHERE sp.operation_id = o.id) THEN 'Expense'
    ELSE 'Income'
END";

    public const string Sql = TypeBehaviorSql + @"

INSERT INTO operations.transactions
    (id, kind, operation_type_id, amount, currency_id, stated_balance_amount, operation_date, created_at, updated_at, deleted_at)
SELECT o.id, " + KindExpression + @",
       CASE WHEN o.is_correction THEN NULL ELSE o.operation_type_id END,
       o.amount, o.currency_id, o.stated_balance_amount, o.operation_date, o.created_at, o.updated_at, o.deleted_at
FROM operations.operations o
LEFT JOIN issue46_type_behavior tb ON tb.id = o.operation_type_id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT o.id, o.id, 'Main', o.wallet_id, o.account_id, o.currency_id, o.applied_delta_amount, 0, NULL, NULL, false,
       t.operation_date, t.kind
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT sp.id, o.id, 'Spill', o.wallet_id, sp.account_id, sp.currency_id, sp.amount, sp.position + 1, sp.covered_amount,
       sp.rate, sp.is_manual_rate, t.operation_date, t.kind
FROM operations.operation_spill_parts sp
JOIN operations.operations o ON o.id = sp.operation_id
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.transactions
    (id, kind, operation_type_id, amount, currency_id, stated_balance_amount, operation_date, created_at, updated_at, deleted_at)
SELECT tr.id, 'Transfer', NULL, tr.amount, tr.currency_id, NULL, tr.transfer_date, tr.created_at,
       GREATEST(tr.created_at, so.updated_at, tg.updated_at), tr.deleted_at
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.operations tg ON tg.id = tr.target_operation_id
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT so.id, tr.id, 'TransferSource', so.wallet_id, so.account_id, so.currency_id, so.applied_delta_amount, 0, NULL, NULL,
       false, tr.transfer_date, 'Transfer'
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.transactions t ON t.id = tr.id AND t.kind = 'Transfer'
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT tg.id, tr.id, 'TransferTarget', tg.wallet_id, tg.account_id, tg.currency_id, tg.applied_delta_amount, 1, NULL,
       tr.target_amount / tr.amount, false, tr.transfer_date, 'Transfer'
FROM operations.transfers tr
JOIN operations.operations tg ON tg.id = tr.target_operation_id
JOIN operations.transactions t ON t.id = tr.id AND t.kind = 'Transfer'
ON CONFLICT (id) DO NOTHING;

DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;";
}

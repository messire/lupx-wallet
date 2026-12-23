namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// One-off SQL transfer of debts into funds (ADR-0010 B13, B16; docs/PROGRESS.md, stage 1), run by the
/// migration MergeDebtsIntoFunds after the schema change. Public so that integration tests can run it on
/// rows seeded in the old shape.
/// <list type="bullet">
/// <item>Guarded by <c>to_regclass('debts.debts')</c>: on an empty database the Funds migrations run before
/// the Debts ones (Host/Program.cs) and there is nothing to transfer.</item>
/// <item>A not cancelled debt with an active fund linked to it in the same currency is merged into the
/// earliest such fund (by created_at): the fund keeps its id, reserves and released-by-payment records and
/// gets name, target (original amount), creditor name and start date of the debt; repayments become its
/// spendings. Other funds linked to the same debt stay separate funds without a link.</item>
/// <item>Any other debt becomes a new fund with the debt's id: target = original amount, creditor name as
/// text, start date, repayments as spendings, no reserves; a cancelled debt becomes a closed fund
/// (closed_at = cancelled_at). A cancelled debt is never merged into an active fund: that would close the
/// fund and release reserves the user made.</item>
/// <item>Funds without a debt link (including funds linked to a loan) are not touched.</item>
/// <item>Idempotent: inserts use ON CONFLICT DO NOTHING (fund id, spending id, spending operation_id), the
/// merge update writes the same values again.</item>
/// <item>Stage 2: when it is re-run by hand after the migration AllocationsPerAccount, the spendings also get
/// account_id = wallet_id and currency_id = the debt currency (the columns are NOT NULL there); the statement for the
/// other shape is never executed, so PL/pgSQL does not resolve its columns.</item>
/// <item>The legacy column funds.linked_debt_id and the tables debts.debts/debts.debt_repayments are left
/// as they are (dropping them needs the owner's approval).</item>
/// <item>Issue #140: after the Debts migration LoanCreditorName the creditor name of a debt is read from
/// debts.debts.creditor_name (the dictionary debts.creditors is dropped), before it — from the dictionary.</item>
/// </list>
/// </summary>
public static class DebtsToFundsTransfer
{
    public const string Sql = """
        DO $transfer$
        DECLARE
            debt RECORD;
            target_fund uuid;
            has_account_columns boolean;
            creditor_name_sql text;
        BEGIN
            IF to_regclass('debts.debts') IS NULL OR to_regclass('debts.debt_repayments') IS NULL THEN
                RETURN;
            END IF;

            has_account_columns := EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'funds' AND table_name = 'fund_spendings' AND column_name = 'account_id');

            -- Issue #140: the Debts migration LoanCreditorName copied the creditor name into debts.debts.creditor_name and
            -- dropped debts.creditors; before it the name is read from the dictionary.
            creditor_name_sql := CASE
                WHEN to_regclass('debts.creditors') IS NOT NULL
                    THEN '(SELECT left(c.name, 200) FROM debts.creditors c WHERE c.id = d.creditor_id)'
                ELSE 'left(d.creditor_name, 200)'
            END;

            FOR debt IN EXECUTE
                'SELECT d.id, d.name, d.currency_id, d.original_amount, d.start_date, d.cancelled_at, '
                || 'd.created_at, d.updated_at, ' || creditor_name_sql || ' AS creditor_name '
                || 'FROM debts.debts d ORDER BY d.created_at, d.id'
            LOOP
                target_fund := NULL;

                IF debt.cancelled_at IS NULL THEN
                    SELECT f.id INTO target_fund
                    FROM funds.funds f
                    WHERE f.linked_debt_id = debt.id
                      AND f.status = 'Active'
                      AND f.currency_id = debt.currency_id
                    ORDER BY f.created_at, f.id
                    LIMIT 1;
                END IF;

                IF target_fund IS NOT NULL THEN
                    UPDATE funds.funds
                    SET name = debt.name,
                        target_amount = debt.original_amount,
                        creditor_name = debt.creditor_name,
                        start_date = debt.start_date
                    WHERE id = target_fund;
                ELSE
                    target_fund := debt.id;
                    INSERT INTO funds.funds
                        (id, name, target_amount, currency_id, linked_loan_id, creditor_name, start_date,
                         status, created_at, updated_at, closed_at)
                    VALUES
                        (debt.id, debt.name, debt.original_amount, debt.currency_id, NULL, debt.creditor_name, debt.start_date,
                         CASE WHEN debt.cancelled_at IS NULL THEN 'Active' ELSE 'Closed' END,
                         debt.created_at, debt.updated_at, debt.cancelled_at)
                    ON CONFLICT (id) DO NOTHING;
                END IF;

                IF has_account_columns THEN
                    -- Re-run after AllocationsPerAccount (stage 2): account_id = wallet_id, currency = the debt currency.
                    INSERT INTO funds.fund_spendings
                        (id, fund_id, operation_id, wallet_id, account_id, amount, currency_id, spending_date, created_at)
                    SELECT r.id, target_fund, r.operation_id, r.wallet_id, r.wallet_id, r.amount, debt.currency_id,
                           r.repayment_date, r.created_at
                    FROM debts.debt_repayments r
                    WHERE r.debt_id = debt.id
                    ON CONFLICT DO NOTHING;
                ELSE
                    INSERT INTO funds.fund_spendings (id, fund_id, operation_id, wallet_id, amount, spending_date, created_at)
                    SELECT r.id, target_fund, r.operation_id, r.wallet_id, r.amount, r.repayment_date, r.created_at
                    FROM debts.debt_repayments r
                    WHERE r.debt_id = debt.id
                    ON CONFLICT DO NOTHING;
                END IF;
            END LOOP;
        END
        $transfer$;
        """;
}

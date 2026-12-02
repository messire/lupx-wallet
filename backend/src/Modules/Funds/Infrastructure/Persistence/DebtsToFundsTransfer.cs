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
/// <item>The legacy column funds.linked_debt_id and the tables debts.debts/debts.debt_repayments are left
/// as they are (dropping them needs the owner's approval).</item>
/// </list>
/// </summary>
public static class DebtsToFundsTransfer
{
    public const string Sql = """
        DO $transfer$
        DECLARE
            debt RECORD;
            target_fund uuid;
        BEGIN
            IF to_regclass('debts.debts') IS NULL OR to_regclass('debts.debt_repayments') IS NULL THEN
                RETURN;
            END IF;

            FOR debt IN
                SELECT d.id, d.name, d.currency_id, d.original_amount, d.start_date, d.cancelled_at,
                       d.created_at, d.updated_at, left(c.name, 200) AS creditor_name
                FROM debts.debts d
                LEFT JOIN debts.creditors c ON c.id = d.creditor_id
                ORDER BY d.created_at, d.id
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

                INSERT INTO funds.fund_spendings (id, fund_id, operation_id, wallet_id, amount, spending_date, created_at)
                SELECT r.id, target_fund, r.operation_id, r.wallet_id, r.amount, r.repayment_date, r.created_at
                FROM debts.debt_repayments r
                WHERE r.debt_id = debt.id
                ON CONFLICT DO NOTHING;
            END LOOP;
        END
        $transfer$;
        """;
}

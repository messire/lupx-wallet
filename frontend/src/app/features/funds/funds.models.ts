import { extractErrorMessage } from '../../core/http/problem-details';
import { FundSpending } from '../../data-access/funds/funds-api.models';

/**
 * Readable message of a failed POST/PATCH /funds: the server's own text (api-design.md, «Фонды»). #125: a fund is no longer
 * linked to a loan from the UI (the legacy link is read-only), so there is no loan-link mapping any more.
 */
export function fundSaveErrorMessage(error: unknown): string {
  return extractErrorMessage(error, 'Не удалось сохранить фонд.');
}

/**
 * An expense against the fund stops being counted (FundSpending.isCounted = false) when its operation was
 * soft-deleted or is no longer an expense — the contract does not say which, so the label stays neutral and the
 * reasons are given in a hint (SPENDING_NOT_COUNTED_HINT). Since stage 2 the operation currency may differ from the
 * fund currency (ADR-0012 М8), so a currency change no longer uncounts it.
 */
export function spendingStateLabel(spending: FundSpending): string {
  return spending.isCounted ? 'Учтён' : 'Не учитывается';
}

export const SPENDING_NOT_COUNTED_HINT = 'Не учитывается: операция удалена или больше не расход';

/** An account of a wallet an expense against the fund can be taken from (not archived). */
export interface SpendingAccountOption {
  id: string;
  currencyId: string;
  accountingStartDate: string;
  isArchived: boolean;
}

/** A wallet an expense against the fund can be paid from: any currency (ADR-0012 М8), not archived. */
export interface SpendingWalletOption {
  id: string;
  name: string;
  /** For an account created by the expense (К1, К4: it gets the wallet's date). */
  accountingStartDate: string;
  accounts: SpendingAccountOption[];
  /** The fund's reserve on this wallet in the fund currency («0» when there is none). */
  reserved?: string;
}

/**
 * «Счёта в USD в кошельке нет — он будет создан» for an expense currency the wallet has no account of (К1). К10 «Б»
 * (ADR-0012 М18): an archived account of that currency takes the expense and is returned from the archive — kept here
 * so another answer changes only this function.
 */
export function missingAccountHint(wallet: SpendingWalletOption | undefined, currencyId: string, currencyCode: string): string | null {
  if (!wallet || !currencyId) {
    return null;
  }
  const account = wallet.accounts.find((candidate) => candidate.currencyId === currencyId);
  if (!account) {
    return `Счёта в ${currencyCode} в кошельке нет — он будет создан`;
  }
  return account.isArchived ? `Счёт ${currencyCode} этого кошелька в архиве — он будет возвращён из архива, расход запишется на него` : null;
}

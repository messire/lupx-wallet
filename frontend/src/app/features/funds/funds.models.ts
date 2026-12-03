import { HttpErrorResponse } from '@angular/common/http';
import { extractErrorMessage } from '../../core/http/problem-details';
import { FundSpending, FundWriteRequest } from '../../data-access/funds/funds-api.models';

export interface FundSaveError {
  message: string;
  /** The loan list is stale (the linked loan was cancelled or deleted) — reload it. */
  reloadLinks: boolean;
}

/**
 * Readable messages for the loan link checks of POST/PATCH /funds (api-design.md, «Фонды»):
 * 400 — the linked loan does not exist or its currency differs from the fund currency;
 * 409 — a new link to a cancelled loan (recognized by the server's `detail`; other 409s — a concurrent change, a
 * closed fund — keep the server's own text, as do all other errors).
 * A fund links only to a loan since ADR-0010 В13 (debts are funds themselves).
 */
export function fundSaveErrorMessage(error: unknown, request: FundWriteRequest): FundSaveError {
  const fallback = extractErrorMessage(error, 'Не удалось сохранить фонд.');
  if (!request.linkedLoanId || !(error instanceof HttpErrorResponse)) {
    return { message: fallback, reloadLinks: false };
  }
  if (error.status === 409 && fallback.toLowerCase().includes('отменённым кредитом')) {
    return {
      message: 'Выбранный кредит уже отменён — связать с ним фонд нельзя. Выберите другой кредит или уберите связь.',
      reloadLinks: true,
    };
  }
  if (error.status === 400) {
    const detail = fallback.toLowerCase();
    if (detail.includes('валют')) {
      return {
        message: 'Валюта выбранного кредита отличается от валюты фонда. Выберите кредит в той же валюте или смените валюту фонда.',
        reloadLinks: false,
      };
    }
    if (detail.includes('не найден')) {
      return {
        message: 'Выбранный кредит не найден — возможно, он удалён. Список обновлён, выберите связь заново.',
        reloadLinks: true,
      };
    }
  }
  return { message: fallback, reloadLinks: false };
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

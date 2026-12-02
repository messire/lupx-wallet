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
 * 409 — a new link to a cancelled loan. Other errors keep the server's own text.
 * A fund links only to a loan since ADR-0010 В13 (debts are funds themselves).
 */
export function fundSaveErrorMessage(error: unknown, request: FundWriteRequest): FundSaveError {
  const fallback = extractErrorMessage(error, 'Не удалось сохранить фонд.');
  if (!request.linkedLoanId || !(error instanceof HttpErrorResponse)) {
    return { message: fallback, reloadLinks: false };
  }
  if (error.status === 409) {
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

/** An expense against the goal stops being counted when its operation was soft-deleted (FundSpending.isCounted). */
export function spendingStateLabel(spending: FundSpending): string {
  return spending.isCounted ? 'Учтён' : 'Операция удалена — не учитывается';
}

/** A wallet an expense against the fund can be paid from: the fund currency, not archived. */
export interface SpendingWalletOption {
  id: string;
  name: string;
  accountingStartDate: string;
}

export function todayIso(): string {
  return new Date().toISOString().slice(0, 10);
}

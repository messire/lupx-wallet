import { HttpErrorResponse } from '@angular/common/http';
import { FundSpending } from '../../data-access/funds/funds-api.models';
import { SpendingWalletOption, fundSaveErrorMessage, missingAccountHint, spendingStateLabel } from './funds.models';

function problem(status: number, detail: string): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: { status, detail } });
}

describe('fundSaveErrorMessage', () => {
  it('keeps the server text (#125: no loan-link mapping — the link is not edited any more)', () => {
    expect(fundSaveErrorMessage(problem(400, 'Новая связь фонда с кредитом не создаётся.'))).toBe('Новая связь фонда с кредитом не создаётся.');
    expect(fundSaveErrorMessage(problem(409, 'Фонд изменён параллельно — повторите запрос.'))).toBe('Фонд изменён параллельно — повторите запрос.');
  });
});

describe('spendingStateLabel', () => {
  it('labels an expense that is not counted neutrally (deleted or no longer an expense)', () => {
    const spending = { isCounted: false } as FundSpending;
    expect(spendingStateLabel(spending)).toBe('Не учитывается');
    expect(spendingStateLabel({ ...spending, isCounted: true })).toBe('Учтён');
  });
});

describe('missingAccountHint', () => {
  const wallet: SpendingWalletOption = {
    id: 'w-1',
    name: 'Наличные',
    accountingStartDate: '2026-01-01',
    accounts: [
      { id: 'acc-eur', currencyId: 'c-eur', accountingStartDate: '2026-01-01', isArchived: false },
      { id: 'acc-gbp', currencyId: 'c-gbp', accountingStartDate: '2026-01-01', isArchived: true },
    ],
  };

  it('is silent for an account that exists', () => {
    expect(missingAccountHint(wallet, 'c-eur', 'EUR')).toBeNull();
    expect(missingAccountHint(undefined, 'c-eur', 'EUR')).toBeNull();
  });

  it('says a missing account is created (К1)', () => {
    expect(missingAccountHint(wallet, 'c-usd', 'USD')).toBe('Счёта в USD в кошельке нет — он будет создан');
  });

  it('К10 «Б»: an archived account takes the expense and is returned from the archive', () => {
    expect(missingAccountHint(wallet, 'c-gbp', 'GBP')).toContain('будет возвращён из архива');
  });
});

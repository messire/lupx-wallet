import { HttpErrorResponse } from '@angular/common/http';
import { FundSpending } from '../../data-access/funds/funds-api.models';
import { SpendingWalletOption, fundSaveErrorMessage, missingAccountHint, spendingStateLabel } from './funds.models';

const base = { name: 'Отпуск', targetAmount: '100.00', currencyId: 'c-rub' };

function problem(status: number, detail: string): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: { status, detail } });
}

describe('fundSaveErrorMessage', () => {
  it('maps 409 on a loan link to a cancelled-loan message and asks to reload the list', () => {
    const result = fundSaveErrorMessage(problem(409, 'Нельзя связать фонд с отменённым кредитом.'), { ...base, linkedLoanId: 'l-1' });
    expect(result.message).toContain('Выбранный кредит уже отменён');
    expect(result.reloadLinks).toBe(true);
  });

  it('maps 400 currency mismatch on a loan link', () => {
    const result = fundSaveErrorMessage(
      problem(400, 'Валюта связанного кредита должна совпадать с валютой фонда.'),
      { ...base, linkedLoanId: 'l-1' },
    );
    expect(result.message).toContain('Валюта выбранного кредита отличается от валюты фонда');
    expect(result.reloadLinks).toBe(false);
  });

  it('maps 400 not-found on a link and asks to reload the list', () => {
    const result = fundSaveErrorMessage(problem(400, 'Связанный кредит не найден.'), { ...base, linkedLoanId: 'l-1' });
    expect(result.message).toContain('Выбранный кредит не найден');
    expect(result.reloadLinks).toBe(true);
  });

  it('keeps the server text for another 409 even with a loan link (a concurrent change, a closed fund)', () => {
    const result = fundSaveErrorMessage(problem(409, 'Фонд изменён параллельно — повторите запрос.'), { ...base, linkedLoanId: 'l-1' });
    expect(result).toEqual({ message: 'Фонд изменён параллельно — повторите запрос.', reloadLinks: false });
  });

  it('keeps the server text for errors unrelated to the link', () => {
    const result = fundSaveErrorMessage(problem(400, 'Название фонда обязательно.'), base);
    expect(result).toEqual({ message: 'Название фонда обязательно.', reloadLinks: false });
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

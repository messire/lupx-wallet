import { OperationAccountOption, defaultOperationCurrencyId, operationCurrencyNote } from './operations.models';

const account = (currencyId: string, isArchived = false): OperationAccountOption => ({
  id: `acc-${currencyId}`,
  currencyId,
  currencyCode: currencyId.toUpperCase(),
  accountingStartDate: '2026-01-01',
  isArchived,
});

describe('operation currency helpers (ADR-0012 §1, К1, К10 «Б»)', () => {
  it('defaults to the only active account, else the display currency account, else the first active one', () => {
    expect(defaultOperationCurrencyId([account('usd'), account('eur', true)], 'eur')).toBe('usd');
    expect(defaultOperationCurrencyId([account('usd'), account('eur')], 'eur')).toBe('eur');
    expect(defaultOperationCurrencyId([account('usd'), account('gel')], 'eur')).toBe('usd');
    expect(defaultOperationCurrencyId([], 'eur')).toBe('eur');
    expect(defaultOperationCurrencyId([account('usd', true)], null)).toBeNull();
  });

  it('a currency without an account: the account is created with the operation (К1)', () => {
    expect(operationCurrencyNote([account('usd')], 'eur', 'EUR')).toBe('Счёта в EUR в кошельке нет — он будет создан вместе с операцией.');
  });

  it('an archived account: the operation goes to it and returns it from the archive (К10 «Б»)', () => {
    expect(operationCurrencyNote([account('eur', true)], 'eur', 'EUR')).toBe(
      'Счёт в EUR в архиве — он будет возвращён из архива, операция будет записана на него.',
    );
  });

  it('no note for an active account', () => {
    expect(operationCurrencyNote([account('eur')], 'eur', 'EUR')).toBeNull();
  });
});

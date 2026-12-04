import {
  buildComposition,
  buildRisks,
  formatDayMonth,
  formatLongDate,
  plural,
  selectRecentOperations,
} from './dashboard.models';
import { forecastFixture, freeFundsFixture, operationFixture, upcomingFixture, usd } from './dashboard.testing';

describe('dashboard models', () => {
  describe('buildComposition (D01)', () => {
    it('draws the bar when actual > 0 and free/reserved are not negative', () => {
      const composition = buildComposition(freeFundsFixture());
      expect(composition.kind).toBe('bar');
      expect(composition.reservedShare).toBeCloseTo(61.54, 1);
      expect(composition.freeShare + composition.reservedShare).toBeCloseTo(100, 5);
    });

    it('replaces the bar with a deficit state when free funds are negative', () => {
      const composition = buildComposition(
        freeFundsFixture({ actualAmount: usd('1000'), reservedAmount: usd('1500'), freeAmount: usd('-500'), deficitAmount: usd('500') }),
      );
      expect(composition).toEqual({ kind: 'deficit', freeShare: 0, reservedShare: 0 });
    });

    it('treats a positive deficitAmount as a deficit even when the total free amount is positive', () => {
      expect(buildComposition(freeFundsFixture({ deficitAmount: usd('10.00') })).kind).toBe('deficit');
    });

    it('is neutral for a zero balance and draws nothing for a negative balance', () => {
      expect(buildComposition(freeFundsFixture({ actualAmount: usd('0.00'), reservedAmount: usd('0'), freeAmount: usd('0') })).kind).toBe('zero');
      expect(buildComposition(freeFundsFixture({ actualAmount: usd('-5'), reservedAmount: usd('0'), freeAmount: usd('0') })).kind).toBe('negative');
    });
  });

  describe('selectRecentOperations (D09)', () => {
    it('takes the newest active operations from a newest-first list, skipping deleted ones and transfers', () => {
      const operations = [
        operationFixture('o5', { operationDate: '2026-11-05' }),
        operationFixture('o4', { operationDate: '2026-11-04' }),
        operationFixture('o3', { operationDate: '2026-11-03', kind: 'Transfer', operationTypeId: null }),
        operationFixture('o2', { operationDate: '2026-11-02', isDeleted: true }),
        operationFixture('o1', { operationDate: '2026-11-01' }),
      ];
      expect(selectRecentOperations(operations, 2).map((operation) => operation.id)).toEqual(['o5', 'o4']);
      expect(selectRecentOperations(operations, 5).map((operation) => operation.id)).toEqual(['o5', 'o4', 'o1']);
    });
  });

  describe('buildRisks (D02)', () => {
    const format = { money: (value: { amount: string }) => `${value.amount} USD`, currencyCode: (id: string) => (id === 'c-eur' ? 'EUR' : '') };

    it('lists deficit, excluded wallets, overdue payments, negative forecast and missing rates', () => {
      const risks = buildRisks(
        {
          freeFunds: freeFundsFixture({
            deficitAmount: usd('500'),
            excludedWallets: [{ walletId: 'w-eur', reason: 'Нет курса EUR → USD' }],
          }),
          upcoming: upcomingFixture({ overdueAmount: usd('100'), missingRates: [{ currencyId: 'c-eur', reason: 'нет курса', itemCount: 1 }] }),
          debts: null,
          forecast: forecastFixture(),
        },
        format,
      );
      expect(risks.map((risk) => risk.id)).toEqual(['deficit', 'excluded-wallets', 'overdue', 'negative-forecast', 'missing-upcoming']);
      expect(risks[0].text).toContain('500 USD');
      expect(risks[1].text).toContain('Сумма неполная: 1 кошелёк');
      expect(risks[3].text).toContain('10 декабря');
      expect(risks[4].text).toContain('EUR');
    });

    it('counts accounts excluded for a missing rate whose wallet still counts (ADR-0012)', () => {
      const risks = buildRisks(
        {
          freeFunds: freeFundsFixture({
            excludedWallets: [{ walletId: 'w-eur', reason: 'Нет курса EUR → USD' }],
            excludedAccounts: [
              { walletId: 'w-eur', accountId: 'acc-eur', currencyId: 'c-eur', reason: 'Нет курса EUR → USD' },
              { walletId: 'w-1', accountId: 'acc-xyz', currencyId: 'c-xyz', reason: 'Нет курса XYZ → USD' },
              { walletId: 'w-1', accountId: 'acc-abc', currencyId: 'c-abc', reason: 'Нет курса ABC → USD' },
            ],
          }),
          upcoming: null,
          debts: null,
          forecast: null,
        },
        format,
      );
      expect(risks.map((risk) => risk.id)).toEqual(['excluded-wallets']);
      expect(risks[0].text).toBe('Сумма неполная: 1 кошелёк и 2 счёта без курса не входят в сводку');
    });

    it('is empty when nothing is at risk', () => {
      expect(buildRisks({ freeFunds: freeFundsFixture(), upcoming: upcomingFixture(), debts: null, forecast: forecastFixture({ firstNegativeDate: null }) }, format)).toEqual([]);
    });
  });

  it('formats Russian dates and plurals', () => {
    expect(formatLongDate('2026-11-30')).toBe('Понедельник, 30 ноября 2026');
    expect(formatDayMonth('2026-12-01')).toBe('1 декабря');
    expect(plural(1, ['долг', 'долга', 'долгов'])).toBe('долг');
    expect(plural(3, ['долг', 'долга', 'долгов'])).toBe('долга');
    expect(plural(11, ['долг', 'долга', 'долгов'])).toBe('долгов');
  });
});

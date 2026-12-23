import {
  buildComposition,
  buildRisks,
  forecastChartDays,
  formatDayMonth,
  formatLongDate,
  isForecastIncomplete,
  negativeCashPeriods,
  plural,
} from './dashboard.models';
import { financialPlanFixture, freeFundsFixture, upcomingFixture, usd } from './dashboard.testing';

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
          forecast: financialPlanFixture(),
        },
        format,
      );
      expect(risks.map((risk) => risk.id)).toEqual(['deficit', 'excluded-wallets', 'overdue', 'negative-forecast', 'missing-upcoming']);
      expect(risks[0].text).toContain('500 USD');
      expect(risks[1].text).toContain('Сумма неполная: 1 кошелёк');
      expect(risks[3].text).toContain('27 декабря');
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

    it('flags an incomplete forecast by the server coverage of the financial plan', () => {
      const plan = financialPlanFixture({ firstNegativeCashDate: null });
      plan.totals.coverage = plan.totals.coverage.map((entry) => (entry.metric === 'CashBalance' ? { ...entry, status: 'Partial' as const } : entry));
      const risks = buildRisks({ freeFunds: null, upcoming: null, debts: null, forecast: plan }, format);
      expect(risks.map((risk) => risk.id)).toEqual(['missing-forecast']);
      expect(risks[0].link).toBe('/planning');
    });

    it('the current month free balance limited only by the unavailable historical reserve is not an incomplete forecast', () => {
      // An answer without the structured reasons (before #142): FreeBalance = Partial meant only «Резерв на начало периода
      // недоступен» — not missing amounts of the forecast (ревью PR #63).
      const plan = financialPlanFixture({ firstNegativeCashDate: null });
      plan.totals.coverage = plan.totals.coverage.map((entry) =>
        entry.metric === 'FreeBalance' || entry.metric === 'ReservedBalance'
          ? { ...entry, status: 'Partial' as const, reasons: ['Резерв на начало периода недоступен'] }
          : entry,
      );
      expect(isForecastIncomplete(plan)).toBe(false);
      expect(buildRisks({ freeFunds: null, upcoming: null, debts: null, forecast: plan }, format)).toEqual([]);

      plan.totals.coverage = plan.totals.coverage.map((entry) => (entry.metric === 'Forecast' ? { ...entry, status: 'Partial' as const } : entry));
      expect(isForecastIncomplete(plan)).toBe(true);
    });

    it('#142: with structured reasons a regular limit or a start-only reason is not an incomplete forecast; a real reason of the free balance is', () => {
      const reason = (kind: 'Problem' | 'Limitation' | 'RateMissing', scope: 'Metric' | 'Start' = 'Metric') => ({
        code: 'X',
        kind,
        scope,
        text: 'x',
        exclusionIds: [],
        rateCurrencyId: null,
        planId: null,
        entryId: null,
      });
      const withDetails = (metric: string, status: 'Partial' | 'Unavailable', details: ReturnType<typeof reason>[]) => {
        const plan = financialPlanFixture({ firstNegativeCashDate: null });
        plan.totals.coverage = plan.totals.coverage.map((entry) => (entry.metric === metric ? { ...entry, status, details } : { ...entry, details: [] }));
        return plan;
      };
      expect(isForecastIncomplete(withDetails('FreeBalance', 'Unavailable', [reason('Limitation')]))).toBe(false);
      expect(isForecastIncomplete(withDetails('CashBalance', 'Partial', [reason('RateMissing', 'Start')]))).toBe(false);
      expect(isForecastIncomplete(withDetails('FreeBalance', 'Partial', [reason('Problem')]))).toBe(true);
      expect(isForecastIncomplete(withDetails('Reconciliation', 'Partial', [reason('Problem')]))).toBe(false);
    });

    it('is empty when nothing is at risk', () => {
      expect(buildRisks({ freeFunds: freeFundsFixture(), upcoming: upcomingFixture(), debts: null, forecast: financialPlanFixture({ firstNegativeCashDate: null }) }, format)).toEqual([]);
    });
  });

  describe('D05 from the financial plan (ADR-0017 §10)', () => {
    it('maps the server days to chart points with cashClose and the kinds of the day movements', () => {
      const days = forecastChartDays(financialPlanFixture());
      expect(days.map((day) => [day.date, day.expectedBalance.amount, day.isNegative])).toEqual([
        ['2026-12-06', '400', false],
        ['2026-12-17', '100', false],
        ['2026-12-27', '-615', true],
        ['2026-12-31', '3385', false],
      ]);
      expect(days[1].movements).toEqual([{ kind: 'LoanPayment' }]);
      expect(days[2].movements).toEqual([{ kind: 'PlannedExpense' }]);
      expect(days[3].movements).toEqual([{ kind: 'PlannedIncome' }]);
    });

    it('groups negative server days into periods by the server flag (dates only)', () => {
      const plan = financialPlanFixture();
      expect(negativeCashPeriods(plan.forecast.days, plan.to)).toEqual([{ from: '2026-12-27', to: '2026-12-30' }]);
    });

    it('is incomplete when an item is excluded from the forecast', () => {
      const plan = financialPlanFixture();
      expect(isForecastIncomplete(plan)).toBe(false);
      plan.exclusions = [{ sourceType: 'Account', amount: usd('10'), valuationDate: null, reason: 'Нет курса', metrics: ['FreeBalance'] }];
      expect(isForecastIncomplete(plan)).toBe(true);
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

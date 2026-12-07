import { pluralDays, signedSpendingMoney, spendingDaysText, spendingMoney, spendingPeriodText, spendingPlanPeriodText, spendingTone } from './spending-plan-text';

describe('spending plan texts', () => {
  it('writes the sign of a deviation (never colour only)', () => {
    expect(signedSpendingMoney('30', 'USD')).toBe('+30 USD');
    expect(signedSpendingMoney('30.00', 'USD')).toBe('+30.00 USD');
    expect(signedSpendingMoney('-15.00', 'USD')).toBe('−15.00 USD');
    expect(signedSpendingMoney('0.00', 'USD')).toBe('0.00 USD');
    expect(signedSpendingMoney('-0.001', 'USD')).toBe('0.00 USD');
  });

  it('tells savings from overspend', () => {
    expect(spendingTone('5', 'USD')).toBe('saving');
    expect(spendingTone('-5', 'USD')).toBe('overspend');
    expect(spendingTone('0.004', 'USD')).toBe('zero');
    expect(spendingTone(null, 'USD')).toBe('zero');
  });

  it('keeps a negative remainder visible with a true minus', () => {
    expect(spendingMoney('-1234.5', 'USD')).toBe('−1 234.5 USD');
  });

  it('formats the period and the day progress', () => {
    expect(spendingPeriodText('2026-12-01', '2026-12-31')).toBe('1 дек – 31 дек 2026');
    expect(spendingPeriodText('2026-12-28', '2027-01-10')).toBe('28 дек 2026 – 10 янв 2027');
    expect(spendingDaysText('Active', 5, 20, 15)).toBe('день 6 из 20');
    expect(spendingDaysText('Future', 0, 20, 20)).toBe('20 дней');
    expect(pluralDays(1)).toBe('1 день');
    expect(pluralDays(3)).toBe('3 дня');
    expect(pluralDays(11)).toBe('11 дней');
  });

  it('without a currency code rounds to 2 decimals and takes the sign from the rounded value', () => {
    expect(spendingMoney('52.631578947368421052631578947', '')).toBe('52.63');
    expect(spendingTone('-0.004', '')).toBe('zero');
    expect(spendingTone('-0.005', '')).toBe('overspend');
    expect(signedSpendingMoney('1234.567', '')).toBe('+1\u00a0234.57');
  });

  it('the period of a plan finished early ends on finishedOn with the original end', () => {
    expect(spendingPlanPeriodText({ startDate: '2026-12-01', endDate: '2026-12-31', finishedOn: null })).toBe('1 дек – 31 дек 2026');
    expect(spendingPlanPeriodText({ startDate: '2026-12-01', endDate: '2026-12-31', finishedOn: '2026-12-10' })).toBe('1 дек – 10 дек 2026 · план до 31 дек');
  });
});

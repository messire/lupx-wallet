import { pluralDays, signedSpendingMoney, spendingDaysText, spendingMoney, spendingPeriodText, spendingTone } from './spending-plan-text';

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
});

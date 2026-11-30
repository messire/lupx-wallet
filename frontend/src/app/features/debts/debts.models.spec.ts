import { Payment } from '../../data-access/debts/debts-api.models';
import { meterWidth, paymentStateLabel, percentOf } from './debts.models';

describe('debts.models', () => {
  it('computes the repayment progress exactly, without a fake value for a zero amount', () => {
    expect(percentOf('250.50', '1000')).toBe('25');
    expect(percentOf('1000', '1000.00')).toBe('100');
    expect(percentOf('10', '0')).toBeNull();
    expect(meterWidth('100')).toBe(100);
    expect(meterWidth('130')).toBe(100);
    expect(meterWidth(null)).toBe(0);
  });

  it('labels a payment whose operation was deleted as not counted', () => {
    const payment = { isOperationDeleted: true, isCounted: false } as Payment;
    expect(paymentStateLabel(payment)).toBe('Операция удалена — не учитывается');
    expect(paymentStateLabel({ ...payment, isOperationDeleted: false, isCounted: true })).toBe('Учтён');
  });
});

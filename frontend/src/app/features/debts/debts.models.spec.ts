import { Payment } from '../../data-access/debts/debts-api.models';
import { paymentStateLabel } from './debts.models';

describe('debts.models', () => {
  it('labels a payment whose operation was deleted as not counted', () => {
    const payment = { isOperationDeleted: true, isCounted: false } as Payment;
    expect(paymentStateLabel(payment)).toBe('Операция удалена — не учитывается');
    expect(paymentStateLabel({ ...payment, isOperationDeleted: false, isCounted: true })).toBe('Учтён');
  });
});

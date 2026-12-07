import { FormControl, FormGroup } from '@angular/forms';
import { SpendingPlan } from '../../../data-access/spending-plans/spending-plans-api.models';
import {
  SpendingPlanFormValue,
  buildSpendingPlanCreate,
  buildSpendingPlanUpdate,
  needsRecalculation,
  spendingPeriodError,
  spendingPeriodValidator,
} from './spending-plan-form.logic';

const plan: SpendingPlan = {
  id: 'sp-1',
  name: 'Декабрь',
  currencyId: 'c-usd',
  amount: '1000.00',
  startDate: '2026-12-01',
  endDate: '2026-12-20',
  finishedOn: null,
  walletIds: ['w-1', 'w-2'],
  operationTypeIds: [],
  status: 'Active',
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
};

const value: SpendingPlanFormValue = {
  name: 'Декабрь',
  currencyId: 'c-usd',
  amount: '1000',
  startDate: '2026-12-01',
  endDate: '2026-12-20',
  walletIds: ['w-2', 'w-1'],
  operationTypeIds: [],
};

function period(start: string, end: string, required = false): FormGroup {
  return new FormGroup(
    { startDate: new FormControl(start), endDate: new FormControl(end) },
    { validators: spendingPeriodValidator(() => required) },
  );
}

describe('spending plan form rules', () => {
  it('accepts both dates or none, rejects one of them and a reversed period', () => {
    expect(period('', '').errors).toBeNull();
    expect(period('2026-12-01', '2026-12-31').errors).toBeNull();
    expect(period('2026-12-01', '').errors).toEqual({ datePair: true });
    expect(period('', '2026-12-31').errors).toEqual({ datePair: true });
    expect(period('2026-12-31', '2026-12-01').errors).toEqual({ dateOrder: true });
    expect(spendingPeriodError({ datePair: true })).toBe('Укажите обе даты или ни одной');
    expect(spendingPeriodError(null)).toBeNull();
  });

  it('requires both dates when editing', () => {
    expect(period('', '', true).errors).toEqual({ datesRequired: true });
  });

  it('a renamed plan is saved without the recalculation confirmation', () => {
    expect(needsRecalculation(plan, { ...value, name: 'Новый год' })).toBe(false);
    expect(buildSpendingPlanUpdate(plan, { ...value, name: ' Новый год ' })).toEqual({ name: 'Новый год' });
  });

  it('an unchanged form sends nothing (same amount in another notation, wallets in another order)', () => {
    expect(buildSpendingPlanUpdate(plan, value)).toBeNull();
  });

  it('any base change asks for the recalculation and sends only the changed fields with the confirmation', () => {
    expect(needsRecalculation(plan, { ...value, amount: '900' })).toBe(true);
    expect(buildSpendingPlanUpdate(plan, { ...value, amount: '900' })).toEqual({ amount: '900', confirmRecalculation: true });
    expect(buildSpendingPlanUpdate(plan, { ...value, walletIds: [] })).toEqual({ walletIds: [], confirmRecalculation: true });
    expect(buildSpendingPlanUpdate(plan, { ...value, operationTypeIds: ['t-1'] })).toEqual({ operationTypeIds: ['t-1'], confirmRecalculation: true });
    expect(buildSpendingPlanUpdate(plan, { ...value, endDate: '2026-12-31' })).toEqual({
      startDate: '2026-12-01',
      endDate: '2026-12-31',
      confirmRecalculation: true,
    });
    expect(buildSpendingPlanUpdate(plan, { ...value, currencyId: 'c-eur', name: 'X' })).toEqual({
      name: 'X',
      currencyId: 'c-eur',
      confirmRecalculation: true,
    });
  });

  it('creates without dates when none are given', () => {
    expect(buildSpendingPlanCreate({ ...value, startDate: '', endDate: '', amount: ' 500 ' })).toEqual({
      name: 'Декабрь',
      currencyId: 'c-usd',
      amount: '500',
      walletIds: ['w-2', 'w-1'],
      operationTypeIds: [],
    });
    expect(buildSpendingPlanCreate(value)).toMatchObject({ startDate: '2026-12-01', endDate: '2026-12-20' });
  });
});

import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FundSpendingRequest } from '../../../../data-access/funds/funds-api.models';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { SpendingWalletOption } from '../../funds.models';
import { SpendingFormComponent } from './spending-form.component';

describe('SpendingFormComponent', () => {
  let fixture: ComponentFixture<SpendingFormComponent>;
  let component: SpendingFormComponent;
  let emitted: FundSpendingRequest | undefined;

  function create(wallets: SpendingWalletOption[] = [{ id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01' }]): void {
    fixture = TestBed.createComponent(SpendingFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('operationTypes', [{ id: 'ot-1', name: 'Отпуск', behaviorKindId: 'bk', isActive: true }]);
    fixture.componentRef.setInput('remainingAmount', '750.00');
    fixture.componentRef.setInput('currencyCode', 'RUB');
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SpendingFormComponent] }).compileComponents();
  });

  it('preselects the only wallet and type, leaves the amount empty and dates the expense today', () => {
    create();
    expect(component.form.controls.walletId.value).toBe('w-1');
    expect(component.form.controls.operationTypeId.value).toBe('ot-1');
    expect(component.form.controls.amount.value).toBe('');
    expect(component.form.controls.spendingDate.value).toBe(todayIsoDate());
    expect(fixture.nativeElement.textContent).toContain('Осталось до цели: 750.00 RUB');
  });

  it('preselects the wallet holding the fund reserve (the largest one) and shows the reserve in its label', () => {
    create([
      { id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01', reserved: '0' },
      { id: 'w-2', name: 'Наличные', accountingStartDate: '2026-03-01', reserved: '50.00' },
      { id: 'w-3', name: 'Вклад', accountingStartDate: '2026-03-01', reserved: '200.00' },
    ]);
    expect(component.form.controls.walletId.value).toBe('w-3');
    expect(component.walletLabel({ id: 'w-3', name: 'Вклад', accountingStartDate: '2026-03-01', reserved: '200.00' })).toBe('Вклад — резерв 200.00 RUB');
    expect(component.walletLabel({ id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01', reserved: '0' })).toBe('Карта');
  });

  it('leaves the wallet empty when there are several and none holds a reserve', () => {
    create([
      { id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01' },
      { id: 'w-2', name: 'Наличные', accountingStartDate: '2026-03-01' },
    ]);
    expect(component.form.controls.walletId.value).toBe('');
  });

  it('rejects an amount above what is left of the goal', () => {
    create();
    component.form.controls.amount.setValue('750.01');
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.amountError()).toContain('не может превышать остаток');
  });

  it('rejects a date before the wallet accounting start', () => {
    create();
    component.form.patchValue({ amount: '100.00', spendingDate: '2026-02-28' });
    fixture.detectChanges();
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.form.controls.spendingDate.hasError('tooEarly')).toBe(true);
    expect(component.dateError()).toBe('Дата не может быть раньше 01.03.2026 — начала учёта кошелька');
  });

  it('emits the expense with a trimmed amount', () => {
    create();
    component.form.patchValue({ amount: ' 750.00 ', spendingDate: '2026-11-01' });
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '750.00', spendingDate: '2026-11-01' });
  });
});

import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FundSpendingRequest } from '../../../../data-access/funds/funds-api.models';
import { todayIso } from '../../funds.models';
import { SpendingFormComponent } from './spending-form.component';

describe('SpendingFormComponent', () => {
  let fixture: ComponentFixture<SpendingFormComponent>;
  let component: SpendingFormComponent;
  let emitted: FundSpendingRequest | undefined;

  function create(): void {
    fixture = TestBed.createComponent(SpendingFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01' }]);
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
    expect(component.form.controls.spendingDate.value).toBe(todayIso());
    expect(fixture.nativeElement.textContent).toContain('Осталось: 750.00 RUB');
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
  });

  it('emits the expense with a trimmed amount', () => {
    create();
    component.form.patchValue({ amount: ' 750.00 ', spendingDate: '2026-11-01' });
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '750.00', spendingDate: '2026-11-01' });
  });
});

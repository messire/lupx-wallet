import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Fund, FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { FundFormComponent } from './fund-form.component';

const money = (amount: string) => ({ amount, currencyId: 'c-rub' });

describe('FundFormComponent', () => {
  let fixture: ComponentFixture<FundFormComponent>;
  let component: FundFormComponent;
  let emitted: FundWriteRequest | undefined;

  function create(fund: Partial<Fund> | null = null): void {
    fixture = TestBed.createComponent(FundFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    fixture.componentRef.setInput('linkOptions', [{ value: 'l-1', label: 'Ипотека' }]);
    fixture.componentRef.setInput('fund', fund);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [FundFormComponent] }).compileComponents();
  });

  it('sends the optional creditor and start date as null when left empty, without a debt link', () => {
    create();
    component.form.patchValue({ name: ' Отпуск ', targetAmount: '1000.00', currencyId: 'c-rub' });
    component.submit();
    expect(emitted).toEqual({
      name: 'Отпуск',
      targetAmount: '1000.00',
      currencyId: 'c-rub',
      creditorName: null,
      startDate: null,
      linkedLoanId: null,
    });
    expect(fixture.nativeElement.textContent).not.toContain('Долг:');
  });

  it('sends the creditor, start date and loan link', () => {
    create();
    component.form.patchValue({
      name: 'Долг Ивану',
      targetAmount: '500.00',
      currencyId: 'c-rub',
      creditorName: ' Иван ',
      startDate: '2026-05-01',
      linkedLoanId: 'l-1',
    });
    component.submit();
    expect(emitted).toMatchObject({ creditorName: 'Иван', startDate: '2026-05-01', linkedLoanId: 'l-1' });
  });

  it('fills the edited fund and locks the currency once it has expenses against the goal', () => {
    create({
      id: 'f-1',
      name: 'Долг Ивану',
      currencyId: 'c-rub',
      targetAmount: money('500.00'),
      creditorName: 'Иван',
      startDate: '2026-05-01',
      linkedLoanId: null,
      hasAllocationHistory: false,
      hasSpendings: true,
    });
    expect(component.form.getRawValue()).toMatchObject({ creditorName: 'Иван', startDate: '2026-05-01', linkedLoanId: '' });
    expect(component.currencyLocked()).toBe(true);
    expect(component.form.controls.currencyId.disabled).toBe(true);
  });
});

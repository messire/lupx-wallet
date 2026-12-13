import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { of } from 'rxjs';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { PlannedOccurrence, PlannedOccurrenceExecuteRequest } from '../../../../data-access/planning/planning-api.models';
import { PlanWalletOption } from '../../planning.models';
import { OccurrenceExecuteFormComponent } from './occurrence-execute-form.component';

const EUR = 'c-eur';
const USD = 'c-usd';

function occurrence(direction: 'Income' | 'Expense' = 'Expense'): PlannedOccurrence {
  return {
    plannedTransactionId: 'p-1',
    occurrenceDate: '2026-11-10',
    effectiveDate: '2026-11-10',
    operationTypeId: 'ot-1',
    direction,
    walletId: 'w-usd',
    plannedAmount: { amount: '100', currencyId: EUR },
    executedAmount: { amount: '0', currencyId: EUR },
    expectedAmount: { amount: '100', currencyId: EUR },
    status: 'Expected',
    isOverdue: true,
    isMoved: false,
    isAmountChanged: false,
    executions: [],
  } as PlannedOccurrence;
}

const wallets: PlanWalletOption[] = [
  {
    id: 'w-usd',
    name: 'Доллары',
    currencyId: USD,
    accountingStartDate: '2026-01-01',
    accounts: [{ id: 'acc-usd', currencyId: USD, accountingStartDate: '2026-01-01', isArchived: false }],
  },
  {
    id: 'w-mix',
    name: 'Наличные',
    currencyId: EUR,
    accountingStartDate: '2026-01-01',
    accounts: [
      { id: 'acc-eur', currencyId: EUR, accountingStartDate: '2026-06-01', isArchived: false },
      { id: 'acc-usd2', currencyId: USD, accountingStartDate: '2026-01-01', isArchived: false },
    ],
  },
];

describe('OccurrenceExecuteFormComponent', () => {
  let fixture: ComponentFixture<OccurrenceExecuteFormComponent>;
  let component: OccurrenceExecuteFormComponent;
  let emitted: PlannedOccurrenceExecuteRequest | undefined;

  function create(direction: 'Income' | 'Expense' = 'Expense'): void {
    fixture = TestBed.createComponent(OccurrenceExecuteFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('occurrence', occurrence(direction));
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('currencyCode', 'EUR');
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [OccurrenceExecuteFormComponent],
      providers: [{ provide: OperationsApiService, useValue: { proposeExpenseSplit: vi.fn(() => of(null)) } }],
    }).compileComponents();
  });

  it('keeps the plan wallet of another currency and says the account of the plan currency is created (К1)', () => {
    create();
    expect(component.form.controls.walletId.value).toBe('w-usd');
    expect(component.walletHint()).toBe('Счёта в EUR в кошельке нет — он будет создан при исполнении');
    expect(component.minDate()).toBe('2026-01-01');
  });

  it('bounds the date by the account of the plan currency', () => {
    create();
    component.form.controls.walletId.setValue('w-mix');
    fixture.detectChanges();
    expect(component.walletHint()).toBeNull();
    expect(component.minDate()).toBe('2026-06-01');
    component.form.controls.operationDate.setValue('2026-05-31');
    component.form.controls.operationDate.markAsTouched();
    expect(component.dateError()).toBe('Дата не может быть раньше 01.06.2026 — начала учёта счёта');
  });

  it('names the wallet date as the bound when the plan currency account is created (N3)', () => {
    create();
    component.form.controls.operationDate.setValue('2025-12-31');
    component.form.controls.operationDate.markAsTouched();
    expect(component.dateError()).toBe('Дата не может быть раньше 01.01.2026 — начала учёта кошелька');
  });

  it('does not execute an expense while the split preview has an invalid or missing rate (UC-12)', () => {
    create();
    component.form.patchValue({ amount: '100', operationDate: '2026-11-10' });
    component.onSplitValidChange(false);
    component.submit();
    expect(emitted).toBeUndefined();
  });

  it('sends explicit parts of an expense, and none for an income', () => {
    create();
    component.onPartsChange([{ accountId: 'acc-usd2', amount: '54.16', coveredAmount: '50' }]);
    component.submit();
    expect(emitted?.parts).toEqual([{ accountId: 'acc-usd2', amount: '54.16', coveredAmount: '50' }]);

    create('Income');
    component.onPartsChange([{ accountId: 'acc-usd2', amount: '1', coveredAmount: '1' }]);
    component.submit();
    expect(emitted).toEqual({ walletId: 'w-usd', amount: '100', operationDate: '2026-11-10' });
  });

  it('gives the split preview the operation date and follows its changes', () => {
    create();
    const preview = () => fixture.debugElement.query(By.directive(ExpenseSplitPreviewComponent)).componentInstance as ExpenseSplitPreviewComponent;
    expect(preview().operationDate()).toBe('2026-11-10');

    component.form.controls.operationDate.setValue('2026-11-05');
    fixture.detectChanges();
    expect(preview().operationDate()).toBe('2026-11-05');
  });

  describe('a plan linked to a fund (release blocker #96)', () => {
    function createFundPayment(fund: { name: string; currencyId: string } | null): void {
      fixture = TestBed.createComponent(OccurrenceExecuteFormComponent);
      component = fixture.componentInstance;
      fixture.componentRef.setInput('occurrence', { ...occurrence(), fundId: 'f-1' });
      fixture.componentRef.setInput('wallets', wallets);
      fixture.componentRef.setInput('currencyCode', 'EUR');
      fixture.componentRef.setInput('fund', fund);
      fixture.componentRef.setInput('fundCurrencyCode', fund?.currencyId === USD ? 'USD' : 'EUR');
      emitted = undefined;
      component.save.subscribe((value) => (emitted = value));
      fixture.detectChanges();
    }

    const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';

    it('names the fund and pays from it; no rate field in the fund currency', () => {
      createFundPayment({ name: 'Отпуск', currencyId: EUR });
      expect(text()).toContain('Трата фонда «Отпуск»');
      expect(text()).toContain('Оплатить из фонда');
      expect(text()).not.toContain('Создать операцию');
      expect(component.needsFundRate()).toBe(false);
      component.form.controls.manualRate.setValue('0.5');
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-usd', amount: '100', operationDate: '2026-11-10' });
    });

    it('takes an optional rate to the fund currency when it differs from the plan currency', () => {
      createFundPayment({ name: 'Машина', currencyId: USD });
      expect(text()).toContain('Курс вручную: USD за 1 EUR');
      component.submit();
      expect(emitted?.manualRate).toBeUndefined();

      component.form.controls.manualRate.setValue('0');
      emitted = undefined;
      component.submit();
      expect(emitted).toBeUndefined();
      expect(component.manualRateError()).toBe('Курс должен быть больше нуля');

      component.form.controls.manualRate.setValue('1.08');
      component.submit();
      expect((emitted as PlannedOccurrenceExecuteRequest | undefined)?.manualRate).toBe('1.08');
    });

    it('a plan without a fund link keeps the plain execution', () => {
      create();
      expect(text()).not.toContain('Трата фонда');
      expect(text()).toContain('Создать операцию');
    });
  });
});

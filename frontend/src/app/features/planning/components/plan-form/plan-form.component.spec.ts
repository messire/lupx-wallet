import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { chooseSelectValue, selectOptionTexts } from '@shared/testing/form-controls.testing';
import { flushOperationTypeTree } from '@shared/testing/operation-types.testing';
import { PlannedTransactionWriteRequest } from '../../../../data-access/planning/planning-api.models';
import { PlanFormComponent, PlanTypeOption } from './plan-form.component';

describe('PlanFormComponent', () => {
  let fixture: ComponentFixture<PlanFormComponent>;
  let component: PlanFormComponent;
  let emitted: PlannedTransactionWriteRequest | undefined;

  const types: PlanTypeOption[] = [
    { type: { id: 'ot-rent', name: 'Аренда', behaviorKind: 'Expense', isActive: true }, direction: 'Expense' },
  ];

  let restoreDialog: () => void;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [PlanFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(PlanFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('types', types);
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    fixture.componentRef.setInput('wallets', [
      { id: 'w-rub', name: 'Карта', currencyId: 'c-rub', accountingStartDate: '2026-01-01' },
      { id: 'w-usd', name: 'USD', currencyId: 'c-usd', accountingStartDate: '2026-01-01' },
    ]);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy(); // closes the dialog while the stubbed close() is still in place
    restoreDialog();
  });

  it('chooses the type in the shared tree selector of both directions; a quick-created type is selected (ADR-0018 §3)', () => {
    const root = fixture.nativeElement as HTMLElement;
    const httpMock = TestBed.inject(HttpTestingController);
    flushOperationTypeTree(httpMock, [types[0].type]);
    const created: PlanTypeOption[] = [];
    component.typeCreated.subscribe((option) => created.push(option));

    expect(root.querySelector('app-operation-type-picker[formcontrolname="operationTypeId"]')).not.toBeNull();
    const operationType = { id: 'ot-new', name: 'Отпуск', behaviorKind: 'Expense' as const, isActive: true };
    component.onTypeCreated({ operationType, behaviorKindCode: 'Expense' });
    fixture.detectChanges();

    expect(component.form.controls.operationTypeId.value).toBe('ot-new');
    expect(component.typeOptions().map((option) => option.type.id)).toEqual(['ot-rent', 'ot-new']);
    expect(created).toEqual([{ type: operationType, direction: 'Expense' }]);
    httpMock.verify();
  });

  it('preselects the only currency and offers wallets of any currency (ADR-0012)', () => {
    expect(component.form.controls.currencyId.value).toBe('c-rub');
    expect(component.walletOptions().map((wallet) => wallet.id)).toEqual(['w-rub', 'w-usd']);
  });

  it('emits a one-off plan without recurrence', () => {
    component.form.patchValue({ operationTypeId: 'ot-rent', amount: ' 40000.00 ', startDate: '2026-11-10' });
    component.submit();

    expect(emitted).toEqual({
      operationTypeId: 'ot-rent',
      amount: '40000.00',
      currencyId: 'c-rub',
      walletId: null,
      description: null,
      startDate: '2026-11-10',
      recurrence: null,
    });
  });

  it('emits a recurrence with a count end and ignores the hidden until date', () => {
    component.form.patchValue({ operationTypeId: 'ot-rent', amount: '100.00', startDate: '2026-11-10' });
    component.form.controls.repeats.setValue(true);
    fixture.detectChanges();
    component.form.patchValue({ frequency: 'Weekly', interval: 2, endMode: 'count', count: 6 });
    fixture.detectChanges();
    component.submit();

    expect(emitted?.recurrence).toEqual({ frequency: 'Weekly', interval: 2, until: null, count: 6, dayOfMonth: null });
  });

  it('a monthly plan sends the chosen day of month and moves the first date onto it', () => {
    component.form.patchValue({ operationTypeId: 'ot-rent', amount: '100.00', startDate: '2026-11-12' });
    component.form.controls.repeats.setValue(true);
    fixture.detectChanges();
    expect(component.showDayOfMonth()).toBe(true);
    expect(component.form.controls.dayOfMonth.value).toBe('12');

    component.form.controls.dayOfMonth.setValue('10');
    expect(component.form.controls.startDate.value).toBe('2026-12-10');
    component.submit();
    expect(emitted?.startDate).toBe('2026-12-10');
    expect(emitted?.recurrence).toEqual({ frequency: 'Monthly', interval: 1, until: null, count: null, dayOfMonth: 10 });
  });

  it('«last day» starting in a short month stays 31, a first date sets its own day', () => {
    component.form.patchValue({ operationTypeId: 'ot-rent', amount: '100.00', startDate: '2026-11-12' });
    component.form.controls.repeats.setValue(true);
    fixture.detectChanges();

    component.form.controls.dayOfMonth.setValue('31');
    expect(component.form.controls.startDate.value).toBe('2026-11-30');
    expect(component.form.controls.dayOfMonth.value).toBe('31');

    component.form.controls.startDate.setValue('2026-12-05');
    expect(component.form.controls.dayOfMonth.value).toBe('5');
  });

  it('hides the day of month for other frequencies', () => {
    component.form.controls.repeats.setValue(true);
    component.form.controls.frequency.setValue('Weekly');
    fixture.detectChanges();
    expect(component.showDayOfMonth()).toBe(false);
    expect(fixture.nativeElement.textContent).not.toContain('Число месяца');
  });

  it('rejects an end date before the first occurrence', () => {
    component.form.patchValue({ operationTypeId: 'ot-rent', amount: '100.00', startDate: '2026-11-10' });
    component.form.controls.repeats.setValue(true);
    fixture.detectChanges();
    component.form.controls.endMode.setValue('until');
    fixture.detectChanges();
    component.form.controls.until.setValue('2026-11-01');
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.form.controls.until.hasError('beforeStart')).toBe(true);
  });
});

describe('PlanFormComponent — in the saved plan editor (#116)', () => {
  let restoreDialog: () => void;

  beforeEach(() => {
    restoreDialog = stubNativeDialog();
    TestBed.configureTestingModule({ imports: [PlanFormComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
  });

  afterEach(() => restoreDialog());

  it('offers only the direction of the group and starts in the currency of the plan', () => {
    const fixture = TestBed.createComponent(PlanFormComponent);
    fixture.componentRef.setInput('types', []);
    fixture.componentRef.setInput('currencies', [
      { id: 'c-rub', code: 'RUB', name: 'Рубль' },
      { id: 'c-usd', code: 'USD', name: 'Доллар' },
    ]);
    fixture.componentRef.setInput('wallets', []);
    fixture.componentRef.setInput('direction', 'Income');
    fixture.componentRef.setInput('defaultCurrencyId', 'c-usd');
    fixture.detectChanges();
    expect(fixture.componentInstance.form.controls.currencyId.value).toBe('c-usd');
    expect(fixture.componentInstance['planDirections']()).toEqual(['Income']);
    fixture.destroy();
  });
});

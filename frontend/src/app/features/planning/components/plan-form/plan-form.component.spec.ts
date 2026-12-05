import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { chooseSelectValue, selectOptionTexts } from '@shared/testing/form-controls.testing';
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

  it('«+ добавить новый» creates an income or expense type and selects it (ADR-0009 §7)', () => {
    const root = fixture.nativeElement as HTMLElement;
    const httpMock = TestBed.inject(HttpTestingController);
    const created: PlanTypeOption[] = [];
    component.typeCreated.subscribe((option) => created.push(option));

    expect(selectOptionTexts(root, 'operationTypeId', () => fixture.detectChanges())).toEqual(['Аренда (расход)', '+ добавить новый']);
    (root.querySelector('app-select[formcontrolname="operationTypeId"] button[role="combobox"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    (root.querySelector('.app-listbox__option--create') as HTMLElement).click();
    fixture.detectChanges();
    expect(component.isCreatingType()).toBe(true);
    httpMock.expectOne(`${environment.apiBaseUrl}/operation-behavior-kinds`).flush([
      { code: 'Income', name: 'Доход' },
      { code: 'Expense', name: 'Расход' },
      { code: 'DeltaAdjustment', name: 'Корректировка' },
    ]);
    fixture.detectChanges();
    expect(selectOptionTexts(root, 'behaviorKind', () => fixture.detectChanges())).toEqual(['Доход', 'Расход']);

    const name = root.querySelector('input[formcontrolname="name"]') as HTMLInputElement;
    name.value = 'Отпуск';
    name.dispatchEvent(new Event('input'));
    chooseSelectValue(root, 'behaviorKind', 'Expense', () => fixture.detectChanges());
    (root.querySelector('app-operation-type-create-dialog button[type="submit"]') as HTMLButtonElement).click();
    httpMock
      .expectOne(`${environment.apiBaseUrl}/operation-types`)
      .flush({ id: 'ot-new', name: 'Отпуск', behaviorKind: 'Expense', isActive: true });
    fixture.detectChanges();

    expect(component.isCreatingType()).toBe(false);
    expect(component.form.controls.operationTypeId.value).toBe('ot-new');
    expect(component.typeOptions().map((option) => option.type.id)).toEqual(['ot-rent', 'ot-new']);
    expect(created).toEqual([
      { type: { id: 'ot-new', name: 'Отпуск', behaviorKind: 'Expense', isActive: true }, direction: 'Expense' },
    ]);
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

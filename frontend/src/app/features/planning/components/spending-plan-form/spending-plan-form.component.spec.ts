import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { ORACLE_PLAN } from '../../spending/spending-plans.testing';
import { SpendingPlanFormValue } from '../../spending/spending-plan-form.logic';
import { SpendingAvailableRequest, SpendingPlanFormComponent } from './spending-plan-form.component';

describe('SpendingPlanFormComponent', () => {
  let fixture: ComponentFixture<SpendingPlanFormComponent>;
  let component: SpendingPlanFormComponent;
  let saved: SpendingPlanFormValue | undefined;
  let requested: SpendingAvailableRequest | undefined;

  function create(plan: typeof ORACLE_PLAN | null = null): HTMLElement {
    fixture = TestBed.createComponent(SpendingPlanFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('plan', plan);
    fixture.componentRef.setInput('currencies', [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]);
    fixture.componentRef.setInput('wallets', [
      { id: 'w-1', name: 'Карта', isArchived: false },
      { id: 'w-old', name: 'Старый', isArchived: true },
    ]);
    saved = undefined;
    requested = undefined;
    component.save.subscribe((value) => (saved = value));
    component.availableRequested.subscribe((value) => (requested = value));
    fixture.detectChanges();
    flushOperationTypeTree(TestBed.inject(HttpTestingController), [typeNode('t-food', 'Еда', { behaviorKind: 'Expense' })]);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SpendingPlanFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  it('a single date is an inline error; none means «до конца месяца»', () => {
    const root = create();
    expect(root.textContent).toContain('до конца месяца');
    component.form.controls.startDate.setValue('2026-12-01');
    component.form.controls.startDate.markAsTouched();
    component.onDateBlur();
    fixture.detectChanges();
    expect(root.querySelector('.spending-form__group .form-error')?.textContent).toContain('Укажите обе даты или ни одной');

    component.form.patchValue({ name: 'Декабрь', amount: '100' });
    component.submit();
    expect(saved).toBeUndefined();

    component.form.controls.endDate.setValue('2026-12-31');
    fixture.detectChanges();
    component.submit();
    expect(saved).toMatchObject({ startDate: '2026-12-01', endDate: '2026-12-31', currencyId: 'c-usd' });
  });

  it('empty wallets and types mean all; the selected wallets and types are sent; archived wallets are not offered', () => {
    const root = create();
    expect(root.textContent).toContain('Все кошельки');
    expect(root.textContent).toContain('Все расходы');
    expect(root.textContent).not.toContain('Старый');
    component.toggleWallet('w-1', true);
    component.typePicker.setValue('t-food');
    fixture.detectChanges();
    expect(component.typePicker.value).toBe('');
    expect(root.textContent).toContain('с подтипами');
    component.form.patchValue({ name: 'Еда', amount: '300' });
    component.submit();
    expect(saved).toMatchObject({ walletIds: ['w-1'], operationTypeIds: ['t-food'] });
  });

  it('«Взять доступный остаток» asks for the selected wallets and fills the amount, marking incomplete data', () => {
    const root = create();
    component.toggleWallet('w-1', true);
    component.requestAvailable();
    expect(requested).toEqual({ currencyId: 'c-usd', walletIds: ['w-1'] });
    fixture.componentRef.setInput('available', { status: 'ready', amount: '1234.56', partial: true, request: { currencyId: 'c-usd', walletIds: ['w-1'] } });
    fixture.detectChanges();
    expect(component.form.controls.amount.value).toBe('1234.56');
    expect(root.textContent).toContain('неполные данные');
  });

  it('«Взять доступный остаток» answered for another currency or wallets is ignored', () => {
    create();
    component.form.patchValue({ amount: '300' });
    component.toggleWallet('w-1', true);
    fixture.componentRef.setInput('available', { status: 'ready', amount: '999', partial: true, request: { currencyId: 'c-other', walletIds: ['w-1'] } });
    fixture.detectChanges();
    expect(component.form.controls.amount.value).toBe('300');
    expect(component.availableHint()).toBeNull();
    fixture.componentRef.setInput('available', { status: 'ready', amount: '999', partial: false, request: { currencyId: 'c-usd', walletIds: [] } });
    fixture.detectChanges();
    expect(component.form.controls.amount.value).toBe('300');
  });

  it('«Взять доступный остаток» with no free funds keeps the amount field and shows a short note', () => {
    const root = create();
    component.form.patchValue({ amount: '300' });
    fixture.componentRef.setInput('available', { status: 'ready', amount: '-12.5', partial: false, request: { currencyId: 'c-usd', walletIds: [] } });
    fixture.detectChanges();
    expect(component.form.controls.amount.value).toBe('300');
    expect(root.textContent).toContain('нет свободных средств: −12.5 USD');
  });

  it('a plan finished early changes only its name', () => {
    create({ ...ORACLE_PLAN, status: 'Completed', finishedOn: '2026-12-05', walletIds: ['w-old'] });
    expect(component.form.controls.name.enabled).toBe(true);
    expect(component.form.controls.amount.disabled).toBe(true);
    expect(component.form.controls.startDate.disabled).toBe(true);
    expect(component.walletOptions().map((option) => option.label)).toEqual(['Карта', 'Старый · в архиве']);
  });
});

import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { IDLE_CREATE_ATTACH } from '../../saved/create-attach.flow';
import { EMPTY_SAVED_PLAN_SOURCES, SavedPlanSources } from '../../saved/saved-plans.logic';
import { FundBudgetCreate, SavedPlanEntryDialogComponent } from './saved-plan-entry-dialog.component';

const CURRENCIES = [
  { id: 'c-usd', code: 'USD', name: 'US Dollar' },
  { id: 'c-eur', code: 'EUR', name: 'Euro' },
] as never;

const SOURCES: SavedPlanSources = {
  ...EMPTY_SAVED_PLAN_SOURCES,
  Fund: [
    { id: 'f-bike', name: 'Велосипед', fundKind: 'Goal' },
    { id: 'f-closed', name: 'Старая цель', fundKind: 'Goal', unavailable: 'Закрыт' },
    { id: 'f-debt', name: 'Долг Ивану', fundKind: 'Debt' },
    { id: 'f-old', name: 'Без типа', fundKind: 'Unclassified' },
  ],
};

/** #127: the items of the Goals group — a goal saving and the debt budget take only an amount and a currency; no fund form. */
describe('SavedPlanEntryDialogComponent — goal saving and debt repayment (#127)', () => {
  let fixture: ComponentFixture<SavedPlanEntryDialogComponent>;
  let restoreDialog: () => void;
  let emitted: FundBudgetCreate[];
  const el = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [SavedPlanEntryDialogComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanEntryDialogComponent);
    fixture.componentRef.setInput('sources', SOURCES);
    fixture.componentRef.setInput('flow', IDLE_CREATE_ATTACH);
    fixture.componentRef.setInput('currencies', CURRENCIES);
    fixture.componentRef.setInput('currencyId', 'c-usd');
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.componentRef.setInput('openMonths', ['2027-01', '2027-02']);
    emitted = [];
    fixture.componentInstance.addFundBudget.subscribe((event) => emitted.push(event));
    fixture.componentRef.setInput('target', { group: 'Goals', where: { scope: 'template' } });
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
  });

  function submit(): void {
    el().querySelector<HTMLFormElement>('[data-fund-budget-form]')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }

  it('opens on «Накопление на цель»: goal, amount and currency only (the plan currency prefilled), no fund fields', () => {
    const kind = el().querySelector<HTMLSelectElement>('[data-entry-kind]')!;
    expect([...kind.options].map((o) => o.textContent?.trim())).toEqual(['Накопление на цель', 'Погашение долгов', 'Фонд по своему графику']);
    const form = el().querySelector('[data-fund-budget-form]')!;
    expect(form.getAttribute('data-kind')).toBe('GoalSaving');
    expect(form.querySelector('[data-goal-select]')).not.toBeNull();
    expect(el().querySelector('[data-mode="create"]')).toBeNull();
    expect(el().querySelector('[data-entry-panel]')).toBeNull();
    expect(el().textContent).not.toMatch(/Кредитор|Дата начала|Стратегия|Приоритет|Связь с кредитом/);
    expect(fixture.componentInstance.budgetForm.getRawValue().currencyId).toBe('c-usd');
    // Only active goals: no closed one, no debt, no unclassified fund.
    expect(fixture.componentInstance.goalOptions().map((o) => o.id)).toEqual(['f-bike']);
    expect(el().querySelector('[data-create-goal]')?.getAttribute('href')).toContain('/funds?create=Goal');
  });

  it('a goal saving needs a goal; then it emits the goal, the amount and the currency', () => {
    fixture.componentInstance.budgetForm.patchValue({ amount: '100' });
    submit();
    expect(emitted).toEqual([]);
    expect(el().textContent).toContain('Выберите цель');

    fixture.componentInstance.budgetForm.patchValue({ fundId: 'f-bike', amount: '100' });
    submit();
    expect(emitted).toEqual([{ kind: 'GoalSaving', sourceId: 'f-bike', amount: '100', currencyId: 'c-usd', where: { scope: 'template' } }]);
  });

  it('«Погашение долгов»: only the amount (0 allowed) and the currency, no debt to pick; in one month', () => {
    fixture.componentInstance.chooseKind('DebtRepayment');
    fixture.componentInstance.scope.set('month');
    fixture.componentInstance.month.set('2027-02');
    fixture.detectChanges();
    expect(el().querySelector('[data-goal-select]')).toBeNull();
    expect(el().querySelector('[data-create-goal]')).toBeNull();
    fixture.componentInstance.budgetForm.patchValue({ amount: '-5' });
    submit();
    expect(emitted).toEqual([]);
    fixture.componentInstance.budgetForm.patchValue({ amount: '0', currencyId: 'c-eur' });
    submit();
    expect(emitted).toEqual([{ kind: 'DebtRepayment', sourceId: null, amount: '0', currencyId: 'c-eur', where: { scope: 'month', month: '2027-02' } }]);
  });

  it('the debt budget already in the plan: a new amount replaces it (said, not a second item)', () => {
    fixture.componentRef.setInput('linkedKeys', new Set(['DebtRepayment:d-key']));
    fixture.componentInstance.chooseKind('DebtRepayment');
    fixture.detectChanges();
    expect(el().querySelector('[data-debt-budget-exists]')?.textContent).toContain('сумма заменится');
  });

  it('a legacy fund link only links an existing fund: no «Создать новую», no fund form', () => {
    fixture.componentInstance.chooseKind('Fund');
    fixture.detectChanges();
    expect(el().querySelector('[data-mode="create"]')).toBeNull();
    expect(el().querySelector('[data-entry-link]')).not.toBeNull();
    expect(el().querySelector('[data-entry-panel]')).toBeNull();
  });

  it('#143: a linked category takes the plan\'s own limit — required (0 is an amount), no budget of a month is involved', () => {
    const links: unknown[] = [];
    fixture.componentInstance.link.subscribe((event) => links.push(event));
    fixture.componentRef.setInput('sources', { ...SOURCES, BudgetCategory: [{ id: 'cat-1', name: 'Продукты' }] });
    fixture.componentInstance.chooseGroup('Everyday');
    fixture.componentInstance.chooseKind('BudgetCategory');
    fixture.componentInstance.chooseMode('link');
    fixture.detectChanges();
    expect(el().querySelector('[data-limit-amount]')).not.toBeNull();
    fixture.componentInstance.chosen.set('cat-1');
    fixture.componentInstance.submitLink();
    fixture.detectChanges();
    expect(links).toEqual([]);
    expect(el().textContent).toContain('Укажите лимит в месяц');

    fixture.componentInstance.limitForm.patchValue({ amount: '0' });
    fixture.componentInstance.submitLink();
    fixture.componentInstance.limitForm.patchValue({ amount: '100' });
    fixture.componentInstance.submitLink();
    expect(links).toEqual([
      { source: { kind: 'BudgetCategory', id: 'cat-1', name: 'Продукты', amount: '0' }, where: { scope: 'template' } },
      { source: { kind: 'BudgetCategory', id: 'cat-1', name: 'Продукты', amount: '100' }, where: { scope: 'template' } },
    ]);

    fixture.componentInstance.chooseKind('Everyday');
    fixture.detectChanges();
    expect(el().querySelector('[data-limit-amount]')).toBeNull();
  });
});

import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlanMatrixEditAction } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { amounts, matrixRowFixture } from '../../saved/saved-plans.testing';
import { ItemCommand, ItemDialogContext, SavedPlanItemDialogComponent } from './saved-plan-item-dialog.component';

const CURRENCIES = [
  { id: 'c-usd', code: 'USD', name: 'US Dollar' },
  { id: 'c-eur', code: 'EUR', name: 'Euro' },
] as never;

function context(action: SavedPlanMatrixEditAction, overrides: Partial<ItemDialogContext> = {}): ItemDialogContext {
  return {
    mode: 'cell',
    row: matrixRowFixture({ editAction: { template: action, month: action } }),
    month: '2027-06',
    item: null,
    closed: false,
    action,
    inTemplate: true,
    entry: null,
    amount: '750',
    editFrom: '2027-01',
    ...overrides,
  };
}

/** Review S5 №3 (C3, R13) and №11: the amount of a linked source in its own currency, what it affects, the budget of a limit. */
describe('SavedPlanItemDialogComponent', () => {
  let fixture: ComponentFixture<SavedPlanItemDialogComponent>;
  let restoreDialog: () => void;
  let commands: ItemCommand[];
  const el = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({ imports: [SavedPlanItemDialogComponent], providers: [provideRouter([])] }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanItemDialogComponent);
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.componentRef.setInput('currencies', CURRENCIES);
    commands = [];
    fixture.componentInstance.command.subscribe((c) => commands.push(c));
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
  });

  function open(value: ItemDialogContext): void {
    fixture.componentRef.setInput('context', value);
    fixture.detectChanges();
  }

  it('a source in another currency: no amount field, the reason with its currency and the link to the source', () => {
    open(context({ action: 'OpenSource', reason: 'Сумма источника в другой валюте — изменить в источнике', sourceCurrencyId: 'c-eur' }));
    expect(el().querySelector('[data-amount-input]')).toBeNull();
    expect(el().querySelector('[data-action-reason]')?.textContent).toContain('Сумма источника в EUR — изменить в источнике');
    expect(el().querySelector('[data-source-link]')).not.toBeNull();
  });

  it('a source in the plan currency: the field with its code and what else it changes (every plan, the months)', () => {
    open(context({ action: 'EditOccurrenceAmount', reason: null, sourceCurrencyId: 'c-usd' }));
    expect(el().querySelector('[data-amount-code]')?.textContent).toContain('USD');
    expect(el().querySelector<HTMLInputElement>('[data-amount-input]')!.value).toBe('750');
    const note = el().querySelector('[data-action-note]')!.textContent!;
    expect(note).toContain('Изменится источник — это видно во всех планах');
    expect(note).toContain('июнь 2027');

    open(context({ action: 'EditAmountFrom', reason: null, sourceCurrencyId: 'c-usd' }, { month: null }));
    expect(el().querySelector('[data-action-note]')!.textContent).toContain('наступления: январь 2027 и все следующие');
  });

  it('a budget limit: one budget — its currency; several — the user chooses one, the command carries it', () => {
    const budget = { budgetId: 'b-1', currencyId: 'c-usd', expenseCategoryIds: [], isEffective: true };
    open(context({ action: 'CreateBudgetLimit', reason: null }, { row: matrixRowFixture({ kind: 'BudgetCategory' }), amount: null, budget: { status: 'one', budget } }));
    expect(el().querySelector('[data-amount-code]')?.textContent).toContain('USD');
    expect(el().querySelector('[data-budget-choice]')).toBeNull();

    const eur = { budgetId: 'b-2', currencyId: 'c-eur', expenseCategoryIds: ['x'], isEffective: true };
    open(context({ action: 'CreateBudgetLimit', reason: null }, { row: matrixRowFixture({ kind: 'BudgetCategory' }), amount: null, budget: { status: 'choose', budgets: [budget, eur] } }));
    const select = el().querySelector<HTMLSelectElement>('[data-budget-choice] select')!;
    expect([...select.options].map((o) => o.textContent?.trim())).toEqual(['Выберите бюджет', 'Бюджет июнь 2027 · USD · категорий 0', 'Бюджет июнь 2027 · EUR · категорий 1']);
    const input = el().querySelector<HTMLInputElement>('[data-amount-input]')!;
    input.value = '300';
    input.dispatchEvent(new Event('input'));
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(commands).toEqual([]);
    expect(el().textContent).toContain('Выберите бюджет месяца');

    select.value = 'b-2';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(el().querySelector('[data-amount-code]')?.textContent).toContain('EUR');
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    expect(commands).toEqual([{ type: 'amount', amount: '300', budgetId: 'b-2' }]);
  });

  it('a budget conflict or no budget: the reason and the link to the budgets of that month, no field', () => {
    open(context({ action: 'EditBudgetLimit', reason: null }, { row: matrixRowFixture({ kind: 'BudgetCategory', sourceId: 'cat' }), budget: { status: 'conflict' } }));
    expect(el().querySelector('[data-amount-input]')).toBeNull();
    expect(el().querySelector('[data-action-reason]')?.textContent).toContain('Категория в нескольких бюджетах месяца');
    expect(el().querySelector('[data-source-link]')?.getAttribute('href')).toBe('/planning/budgets?month=2027-06');

    open(context({ action: 'CreateBudgetLimit', reason: null }, { row: matrixRowFixture({ kind: 'BudgetCategory', sourceId: 'cat' }), budget: { status: 'none' } }));
    expect(el().querySelector('[data-action-reason]')?.textContent).toContain('Нет бюджета месяца');
  });

  it('#126/#127: a goal saving / debt budget amount — 0 skips the month, a negative one is refused; the breakdown is shown', () => {
    const item = {
      kind: 'DebtRepayment',
      sourceId: 'd-key',
      amounts: amounts({ planned: '200' }),
      excluded: false,
      hasOverride: false,
      fundBudget: {
        currencyId: 'c-usd',
        planned: '200',
        actual: null,
        distributed: '200',
        unallocated: '0',
        status: 'Ok',
        allocations: [
          { fundId: 'f-1', name: 'Долг 300', priority: 10, fundCurrencyId: 'c-usd', amount: '200', amountInFundCurrency: '200', leftToProvide: '100', status: 'Allocated' },
          { fundId: 'f-2', name: 'Долг 200', priority: 5, fundCurrencyId: 'c-eur', amount: '0', amountInFundCurrency: '0', leftToProvide: '200', status: 'NotReached' },
        ],
        repaid: null,
        warnings: ['Нет курса для «Долг 200» — распределение дальше неизвестно'],
      },
    } as never;
    open(context({ action: 'EditItemAmount', reason: null, sourceCurrencyId: 'c-usd' }, { row: matrixRowFixture({ kind: 'DebtRepayment', sourceId: 'd-key', group: 'Goals' }), item, amount: '200' }));
    expect(el().querySelector('[data-amount-code]')?.textContent).toContain('USD');
    const allocations = [...el().querySelectorAll('[data-allocation]')].map((li) => li.getAttribute('data-allocation'));
    expect(allocations).toEqual(['f-1', 'f-2']);
    expect(el().querySelector('[data-allocation="f-2"]')?.textContent).toContain('не дошла очередь');
    expect(el().querySelector('[data-fb-warning]')?.textContent).toContain('Нет курса');

    const input = el().querySelector<HTMLInputElement>('[data-amount-input]')!;
    input.value = '-1';
    input.dispatchEvent(new Event('input'));
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(commands).toEqual([]);
    expect(el().textContent).toContain('0 — пропуск месяца');

    input.value = '0';
    input.dispatchEvent(new Event('input'));
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    expect(commands).toEqual([{ type: 'amount', amount: '0', budgetId: null }]);
  });
});

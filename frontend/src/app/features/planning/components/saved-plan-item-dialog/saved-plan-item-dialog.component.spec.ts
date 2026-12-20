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

/** Review S5 №3 (C3, R13) and №11: the amount of a linked source in its own currency, what it affects; #143 — a category limit is the plan's own amount. */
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

  it('#143: a category limit — the plan\'s own amount in the plan currency, no budget is asked; an explicit 0 is kept, an empty one is refused', () => {
    const row = matrixRowFixture({ kind: 'BudgetCategory', sourceId: 'cat' });
    open(context({ action: 'EditLimitAmount', reason: null, sourceCurrencyId: 'c-usd' }, { row, month: null, amount: null }));
    expect(el().querySelector('[data-amount-code]')?.textContent).toContain('USD');
    expect(el().querySelector('[data-budget-choice]')).toBeNull();
    expect(el().querySelector('[data-action-note]')).toBeNull();
    expect(el().textContent).not.toMatch(/бюджет[а-я]* месяца/i);
    const input = el().querySelector<HTMLInputElement>('[data-amount-input]')!;
    expect(input.value).toBe('');
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(commands).toEqual([]);

    input.value = '0';
    input.dispatchEvent(new Event('input'));
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    input.value = '150';
    input.dispatchEvent(new Event('input'));
    el().querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
    expect(commands).toEqual([{ type: 'amount', amount: '0' }, { type: 'amount', amount: '150' }]);
  });

  it('#143: a month of a category limit with its own amount offers «Вернуть к шаблону»; an inherited one does not', () => {
    const row = matrixRowFixture({ kind: 'BudgetCategory', sourceId: 'cat' });
    const item = { kind: 'BudgetCategory', sourceId: 'cat', amounts: amounts({ planned: '150' }), excluded: false, hasOverride: true } as never;
    open(context({ action: 'EditLimitAmount', reason: null }, { row, item, amount: '150' }));
    expect(el().querySelector('[data-item-override]')).not.toBeNull();
    el().querySelector<HTMLElement>('[data-item-reset] button')!.click();
    expect(commands).toEqual([{ type: 'reset' }]);

    open(context({ action: 'EditLimitAmount', reason: null }, { row, item: { ...(item as object), hasOverride: false } as never, amount: '100' }));
    expect(el().querySelector('[data-item-reset]')).toBeNull();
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
    expect(commands).toEqual([{ type: 'amount', amount: '0' }]);
  });
});

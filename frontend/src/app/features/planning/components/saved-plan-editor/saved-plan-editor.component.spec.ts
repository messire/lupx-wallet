import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SavedPlanMatrix } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { amounts, matrixFixture, matrixMonthFixture, matrixRowFixture } from '../../saved/saved-plans.testing';
import { SavedPlanCellRef, SavedPlanEditorComponent } from './saved-plan-editor.component';

/** A matrix of three months: a closed one, the current one with an exception, a future one. */
function editorMatrix(): SavedPlanMatrix {
  const item = (month: string, overrides: object = {}) => ({
    kind: 'Everyday' as const,
    sourceId: 'e-food',
    name: 'Продукты',
    direction: 'Limit' as const,
    group: 'Everyday' as const,
    amounts: amounts({ planned: '400' }),
    effectiveAssigned: '400',
    status: 'Ok' as const,
    reason: null,
    details: [],
    includedIn: null,
    hasOverride: false,
    excluded: false,
    closed: month === '2027-05',
    ...overrides,
  });
  const surplus = {
    kind: 'Fund' as const,
    sourceId: 'f-free',
    name: 'Подушка',
    direction: 'Reserve' as const,
    group: 'Goals' as const,
    amounts: amounts({ planned: null, unavailable: { planned: 'NoPlannedAmount', actual: null, remaining: 'NoPlannedAmount', deviation: 'NoPlannedAmount', forecast: null, forecastDeviation: 'NoPlannedAmount' } }),
    effectiveAssigned: '0',
    status: 'Ok' as const,
    reason: null,
    details: [],
    includedIn: null,
    hasOverride: false,
    excluded: false,
    closed: false,
  };
  return matrixFixture({
    months: [
      matrixMonthFixture({ month: '2027-05', timeframe: 'Past', closed: true, items: [item('2027-05')], effectiveAssigned: '2850', unallocated: '2150' }),
      matrixMonthFixture({
        month: '2027-06',
        timeframe: 'Current',
        items: [item('2027-06', { amounts: amounts({ planned: '500' }), effectiveAssigned: '700', hasOverride: true }), surplus],
        effectiveAssigned: '3750',
        unallocated: '1250',
        groups: [{ group: 'Everyday', amounts: amounts({ planned: '500' }), effectiveAssigned: '700' }],
      }),
      matrixMonthFixture({ month: '2027-07', items: [item('2027-07', { excluded: true, amounts: amounts({ planned: '0' }) })], effectiveAssigned: '2450', unallocated: '-50' }),
    ],
    rows: [
      matrixRowFixture({ kind: 'Everyday', sourceId: 'e-food', name: 'Продукты', group: 'Everyday', direction: 'Limit', template: { state: 'Amount', amount: '400' }, editAction: { template: { action: 'EditEverydayAmount', reason: null }, month: { action: 'EditEverydayAmount', reason: null } } }),
      matrixRowFixture({ kind: 'Fund', sourceId: 'f-free', name: 'Подушка', group: 'Goals', direction: 'Reserve', template: { state: 'NoAmount', amount: null }, editAction: { template: { action: 'None', reason: 'Без плановой суммы' }, month: { action: 'None', reason: 'Без плановой суммы' } } }),
      matrixRowFixture({ kind: 'Loan', sourceId: 'l-1', name: 'Ипотека', group: 'Payments', necessary: true, template: { state: 'BySchedule', amount: null }, editAction: { template: { action: 'OpenSource', reason: null }, month: { action: 'OpenSource', reason: null } } }),
    ],
  });
}

describe('SavedPlanEditorComponent (#116)', () => {
  let fixture: ComponentFixture<SavedPlanEditorComponent>;
  let cells: SavedPlanCellRef[];
  let adds: (string | null)[];

  const el = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const cell = (source: string, month: string) => el().querySelector<HTMLElement>(`[data-row][data-source="${source}"] [data-cell="${month}"]`)!;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SavedPlanEditorComponent] }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanEditorComponent);
    fixture.componentRef.setInput('matrix', editorMatrix());
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.componentRef.setInput('selectedMonth', '2027-06');
    cells = [];
    adds = [];
    fixture.componentInstance.cellEdit.subscribe((ref) => cells.push(ref));
    fixture.componentInstance.add.subscribe((group) => adds.push(group));
    fixture.detectChanges();
  });

  afterEach(() => fixture.destroy());

  it('is one matrix «Статья / Шаблон / месяцы» grouped by meaning, with the add action of every group', () => {
    const heads = [...el().querySelectorAll('thead th')].map((th) => th.textContent?.replace(/\s+/g, ' ').trim());
    expect(heads.slice(0, 2)).toEqual(['Статья', 'Шаблон']);
    expect(heads).toHaveLength(5);
    expect([...el().querySelectorAll('tbody[data-group] .group-row__title')].map((t) => t.textContent?.trim())).toEqual([
      'Доходы',
      'Плановые платежи',
      'Повседневные расходы',
      'Цели и накопления',
    ]);
    for (const label of ['+ Доход', '+ Платёж', '+ Лимит', '+ Накопление / долги']) {
      expect(el().textContent).toContain(label);
    }
    expect(el().querySelector('[data-add-any]')?.textContent).toContain('Добавить статью');
    el().querySelector<HTMLButtonElement>('[data-group-add="Goals"]')!.click();
    expect(adds).toEqual(['Goals']);
  });

  it('a month-only entry has no template amount and its template cell is not editable', () => {
    fixture.componentRef.setInput('editable', true);
    fixture.componentRef.setInput('templateKeys', new Set(['Fund:f-free', 'Loan:l-1']));
    fixture.detectChanges();
    const template = el().querySelector<HTMLElement>('[data-row][data-source="e-food"] [data-template-cell]')!;
    expect(template.textContent?.trim()).toBe('—');
    expect(template.tagName).toBe('SPAN');
  });

  it('a cell shows the planned intent: a limit of 500 with 700 of payments inside stays 500, the 700 apart', () => {
    const june = cell('e-food', '2027-06');
    expect(june.querySelector('.cell-btn__value')?.textContent).toContain('500');
    expect(june.querySelector('[data-effective]')?.textContent).toContain('700');
    expect(el().querySelector('[data-row][data-source="e-food"] [data-template-cell]')?.textContent).toContain('400');
  });

  it('an exception of the month is marked not only by colour; an excluded month says so', () => {
    const june = cell('e-food', '2027-06');
    expect(june.getAttribute('data-override')).toBe('true');
    expect(june.querySelector('.mark-override')?.textContent).toBe('*');
    expect(june.querySelector('button')?.getAttribute('aria-label')).toContain('изменено в месяце');
    expect(cell('e-food', '2027-07').textContent).toContain('исключено');
  });

  it('a closed month is read-only; an open one is a button for keyboard and touch', () => {
    expect(cell('e-food', '2027-05').querySelector('button')).toBeNull();
    const button = cell('e-food', '2027-06').querySelector<HTMLButtonElement>('button')!;
    button.click();
    expect(cells).toEqual([{ row: expect.objectContaining({ sourceId: 'e-food' }), month: '2027-06' }]);
    el().querySelector<HTMLButtonElement>('[data-row][data-source="e-food"] [data-template-cell]')!.click();
    expect(cells[1].month).toBeNull();
  });

  it('#139: a legacy fund link is «Без суммы», a variable schedule «По графику» — never a fake 0', () => {
    expect(el().querySelector('[data-row][data-source="f-free"] [data-template-cell]')?.textContent).toContain('Без суммы');
    expect(cell('f-free', '2027-06').textContent).toContain('Без суммы');
    expect(cell('f-free', '2027-06').textContent).not.toContain('0.00');
    expect(el().querySelector('[data-row][data-source="l-1"] [data-template-cell]')?.textContent).toContain('По графику');
    expect(el().querySelector('[data-row][data-source="l-1"]')?.textContent).toContain('обязательный');
  });

  it('shows «Назначено», «Нераспределено» and the free balance of every month from the API', () => {
    const assigned = [...el().querySelectorAll('[data-total="assigned"] td[data-month]')].map((td) => td.textContent?.replace(/\s/g, ''));
    expect(assigned).toEqual(['2850', '3750', '2450']);
    const unallocated = el().querySelector('[data-total="unallocated"] td[data-month="2027-07"]')!;
    expect(unallocated.classList.contains('amount--negative')).toBe(true);
    expect(el().querySelector('[data-total="free"]')).not.toBeNull();
  });

  it('nothing is clickable while a command runs or for an archived plan', () => {
    fixture.componentRef.setInput('editable', false);
    fixture.detectChanges();
    expect(el().querySelector('[data-add-any]')).toBeNull();
    expect(cell('e-food', '2027-06').querySelector('button')).toBeNull();
  });

  it('shows saving/saved/error of the last command', () => {
    fixture.componentRef.setInput('saveState', { status: 'saving' });
    fixture.detectChanges();
    expect(el().querySelector('[data-save-state]')?.textContent).toContain('Сохранение');
    fixture.componentRef.setInput('saveState', { status: 'error', message: 'x' });
    fixture.detectChanges();
    expect(el().querySelector('[data-save-state]')?.textContent).toContain('Не сохранено');
  });

  it('labels a fund that repays a loan with the server second line, not as a saving (review S5, R5)', () => {
    const base = editorMatrix();
    const rows = base.rows.map((row) => (row.sourceId === 'f-free' ? { ...row, secondaryLabel: 'Погашение кредита «Ипотека»' } : row));
    fixture.componentRef.setInput('matrix', { ...base, rows });
    fixture.detectChanges();

    expect(el().querySelector('[data-row][data-source="f-free"] [data-row-secondary]')!.textContent).toContain('Погашение кредита «Ипотека»');
    expect(el().querySelector('[data-row][data-source="l-1"] [data-row-secondary]')!.textContent).not.toContain('Погашение');
  });

  // #142 (ADR-0031)
  it('#142: the forecast of the free balance carries its own reason — never the month coverage, no bare «неполно», no tooltip', () => {
    const base = editorMatrix();
    const months = base.months.map((month) => ({ ...month, coverage: { status: 'Partial' as const, reasons: ['Строки расходятся с итогами месяца'] } }));
    fixture.componentRef.setInput('matrix', { ...base, months });
    fixture.detectChanges();
    const free = fixture.nativeElement.querySelector('tr[data-total="free"]') as HTMLElement;
    expect(free.querySelector('[data-partial]')).toBeNull();
    expect(free.querySelector('[data-free-note]')).toBeNull();
    expect(free.querySelector('[title]')).toBeNull();
    expect(fixture.nativeElement.textContent.toLowerCase()).not.toContain('неполно');

    fixture.componentRef.setInput('issueView', {
      issues: [
        {
          key: 'rate:c-eur:c-usd:latest',
          text: 'Нет курса EUR → USD',
          effects: ['Прогноз свободного остатка: июн 2027'],
          items: [{ key: 'i-1', label: 'Взнос статьи плана «Отпуск»', text: '200 EUR', link: null }],
          actions: [{ id: 'enter-rate', label: 'Указать вручную', link: null }],
          status: null,
          busy: false,
          rate: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', fromCode: 'EUR', toCode: 'USD', date: null },
        },
      ],
      freeNotes: new Map([
        ['2027-05', { text: 'история резервов не хранится', tone: 'info' }],
        ['2027-06', { text: 'не учтено 200 EUR — нет курса EUR → USD', tone: 'warning' }],
      ]),
    });
    fixture.detectChanges();
    const note = (month: string) => free.querySelector(`td[data-month="${month}"] [data-free-note]`);
    expect(note('2027-06')?.textContent).toBe('не учтено 200 EUR — нет курса EUR → USD');
    expect(note('2027-06')?.getAttribute('data-tone')).toBe('warning');
    expect(note('2027-05')?.textContent).toBe('история резервов не хранится');
    expect(note('2027-07')).toBeNull();

    const events: unknown[] = [];
    fixture.componentInstance.issueAction.subscribe((event) => events.push(event));
    const issue = fixture.nativeElement.querySelector('[data-issue="rate:c-eur:c-usd:latest"]') as HTMLElement;
    expect(issue.textContent).toContain('Взнос статьи плана «Отпуск»');
    (issue.querySelector('[data-issue-action="enter-rate"]') as HTMLButtonElement).click();
    expect(events).toEqual([{ issueKey: 'rate:c-eur:c-usd:latest', actionId: 'enter-rate' }]);
  });
});

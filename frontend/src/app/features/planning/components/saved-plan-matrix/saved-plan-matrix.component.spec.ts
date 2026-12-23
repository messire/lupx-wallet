import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SavedPlanMatrix, SavedPlanMatrixUnavailable } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { amounts, matrixFixture, matrixMonthFixture, matrixRowFixture } from '../../saved/saved-plans.testing';
import { SavedPlanMatrixComponent } from './saved-plan-matrix.component';

const NONE: SavedPlanMatrixUnavailable = { planned: null, actual: null, remaining: null, deviation: null, forecast: null, forecastDeviation: null };
const FUTURE: SavedPlanMatrixUnavailable = { ...NONE, actual: 'FutureMonth', remaining: 'FutureMonth', deviation: 'FutureMonth' };

function planFact(): SavedPlanMatrix {
  const food = (overrides: object) => ({
    kind: 'Everyday' as const,
    sourceId: 'e-food',
    name: 'Продукты',
    direction: 'Limit' as const,
    group: 'Everyday' as const,
    amounts: amounts(),
    effectiveAssigned: '1000',
    status: 'Ok' as const,
    reason: null,
    details: [],
    includedIn: null,
    hasOverride: false,
    excluded: false,
    closed: false,
    ...overrides,
  });
  return matrixFixture({
    months: [
      matrixMonthFixture({
        month: '2026-11',
        timeframe: 'Past',
        closed: true,
        items: [food({ closed: true, amounts: amounts({ planned: '500', actual: '450', remaining: '50', deviation: '-50', forecast: '450', forecastDeviation: '-50' }) })],
        expense: amounts({ planned: '500', actual: '550', deviation: '50', forecast: '550' }),
        offPlan: {
          income: { amounts: amounts(), details: [] },
          expense: { amounts: amounts({ planned: '0', actual: '100', deviation: '100', forecast: '100' }), details: [{ type: 'Execution', date: '2026-11-20', amount: '100', status: null, operationId: 'op-1', label: 'Такси' }] },
        },
      }),
      matrixMonthFixture({
        month: '2026-12',
        timeframe: 'Current',
        actualAsOf: '2026-12-16',
        items: [food({ amounts: amounts({ planned: '1000', actual: '400', remaining: '600', deviation: '-600', forecast: '1100', forecastDeviation: '100' }) })],
        expense: amounts({ planned: '1000', actual: '400', remaining: '600', deviation: '-600', forecast: '1100', forecastDeviation: '100' }),
      }),
      matrixMonthFixture({
        month: '2027-01',
        timeframe: 'Future',
        items: [food({ amounts: amounts({ planned: '1000', actual: null, remaining: null, deviation: null, forecast: '1000', forecastDeviation: '0', unavailable: FUTURE }) })],
      }),
    ],
    rows: [matrixRowFixture({ kind: 'Everyday', sourceId: 'e-food', name: 'Продукты', group: 'Everyday', direction: 'Limit' })],
    totals: {
      ...matrixFixture().totals,
      closedMonths: { count: 1, income: '0', expense: '50', reserve: '0', status: 'Complete', reasons: [], unavailable: { income: null, expense: null, reserve: null } },
      currentMonth: { month: '2026-12', actualAsOf: '2026-12-16' },
    },
  });
}

describe('SavedPlanMatrixComponent — «План/факт» (#115/#116)', () => {
  let fixture: ComponentFixture<SavedPlanMatrixComponent>;
  const el = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => (el().textContent ?? '').replace(/\s+/g, ' ');

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SavedPlanMatrixComponent] }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanMatrixComponent);
    fixture.componentRef.setInput('matrix', planFact());
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.componentRef.setInput('selectedMonth', '2026-12');
    fixture.detectChanges();
  });

  afterEach(() => fixture.destroy());

  it('totals the deviation of the closed months apart from the current month «факт на сегодня»', () => {
    const closed = el().querySelector('[data-total="closed"]')!;
    expect(closed.textContent).toContain('Отклонение за закрытые месяцы');
    expect(closed.querySelector('[data-closed="expense"]')?.textContent?.replace(/\s+/g, ' ')).toContain('+50 перерасход');
    const current = el().querySelector('[data-total="current"]')!;
    expect(current.textContent).toContain('декабрь 2026 · факт на сегодня');
    expect(current.textContent).toContain('400');
  });

  it('never calls an unspent limit of the current month a saving', () => {
    expect(text()).not.toMatch(/сэконом/i);
    const deviation = el().querySelector('[data-detail-group="Everyday"] [data-item="e-food"] [data-cell="deviation"]')!;
    expect(deviation.textContent).toContain('-600');
    expect(deviation.textContent).toContain('меньше плана');
  });

  it('the drill-down of the current month names the fact «Факт на сегодня» and shows plan, fact, deviation, remaining, forecast apart', () => {
    const heads = [...el().querySelectorAll('[data-drilldown] thead th')].map((th) => th.textContent?.trim());
    expect(heads).toEqual(['Статья', 'План', 'Факт на сегодня', 'Отклонение', 'Остаток', 'Прогноз', 'Прогнозное отклонение']);
    const row = el().querySelector('[data-detail-group="Everyday"] [data-item="e-food"]')!;
    expect(row.querySelector('[data-cell="planned"]')?.textContent).toContain('1');
    expect(row.querySelector('[data-cell="forecast"]')?.textContent).toContain('1');
    expect(row.querySelector('[data-cell="forecastDeviation"]')?.textContent).toContain('+100');
  });

  it('a future month has no actual deviation: the reason, not a 0; the forecast stays', () => {
    fixture.componentRef.setInput('selectedMonth', '2027-01');
    fixture.detectChanges();
    expect(el().querySelector('[data-timeframe]')?.textContent).toContain('будущий');
    const row = el().querySelector('[data-detail-group="Everyday"] [data-item="e-food"]')!;
    expect(row.querySelector('[data-cell="deviation"]')?.textContent).toContain('будущий месяц');
    expect(row.querySelector('[data-cell="deviation"]')?.textContent).not.toContain('0');
    expect(row.querySelector('[data-cell="actual"]')?.textContent).toContain('—');
  });

  it('a closed month: the full comparison and the off-plan expense with its operations, read-only', () => {
    fixture.componentRef.setInput('selectedMonth', '2026-11');
    fixture.detectChanges();
    const offPlan = el().querySelector('[data-detail-off-plan="expense"]')!;
    expect(offPlan.querySelector('[data-cell="actual"]')?.textContent).toContain('100');
    offPlan.querySelector<HTMLButtonElement>('button')!.click();
    fixture.detectChanges();
    expect(el().querySelector('[data-detail-off-plan="expense"] [data-details]')?.textContent).toContain('Такси');
    expect(el().querySelector('[data-detail-off-plan="expense"] input')).toBeNull();
  });

  it('the period grid shows the planned amount with the chosen metric under it', () => {
    const cellNov = el().querySelector('[data-plan-fact] [data-row][data-source="e-food"] [data-cell="2026-11"]')!;
    expect(cellNov.querySelector('.pf-plan')?.textContent).toContain('500');
    expect(cellNov.textContent).toContain('450');
    el().querySelector<HTMLButtonElement>('[data-metric-option="deviation"]')!.click();
    fixture.detectChanges();
    const updated = el().querySelector('[data-plan-fact] [data-row][data-source="e-food"] [data-cell="2026-11"]')!;
    expect(updated.textContent).toContain('-50');
    expect(el().querySelector('[data-off-plan="expense"]')).not.toBeNull();
    expect(el().querySelector('[data-off-plan="income"]')).not.toBeNull();
  });

  it('shows the reconciliation with the main page', () => {
    expect(el().querySelector('[data-main-page]')?.textContent).toContain('Совпадает');
  });

  it('shows the fact and forecast of the rows without a plan of a sum (a legacy fund link, #139) and the deviation over the rows with a plan', () => {
    const goals = { group: 'Goals' as const, amounts: amounts({ planned: '1000', actual: '1500', deviation: '100', forecast: '1500', forecastDeviation: '100', withoutPlan: { actual: '400', forecast: '400', unavailable: { actual: null, forecast: null } } }), effectiveAssigned: '1000' };
    const base = planFact();
    const months = base.months.map((m) => (m.month === '2026-12' ? { ...m, groups: [goals], reserve: goals.amounts } : m));
    fixture.componentRef.setInput('matrix', { ...base, months });
    fixture.detectChanges();

    const detail = el().querySelector('[data-drilldown] [data-detail-group="Goals"]')!;
    const note = detail.querySelector('[data-without-plan]')!;
    expect(note.textContent!.replace(/\s+/g, ' ')).toContain('без плановой суммы: факт 400 · прогноз 400');
    expect(detail.querySelector('[data-field="deviation"] [data-deviation-scope]')!.textContent).toContain('по статьям с планом');
    expect(el().querySelector('[data-drilldown] [data-detail-total="reserve"] [data-without-plan]')).not.toBeNull();
    expect(el().querySelector('[data-group="Goals"] [data-group-total="2026-12"] [data-without-plan]')).not.toBeNull();
    // A sum without such rows shows no note and no 0 in its place.
    expect(el().querySelector('[data-drilldown] [data-detail-total="expense"] [data-without-plan]')).toBeNull();
  });

  it('a future month shows only the forecast of the rows without a plan, not «факт будущий месяц»', () => {
    const goals = { group: 'Goals' as const, amounts: amounts({ planned: '1000', actual: null, deviation: null, forecast: '1400', forecastDeviation: '0', withoutPlan: { actual: null, forecast: '400', unavailable: { actual: 'FutureMonth', forecast: null } } }), effectiveAssigned: '1000' };
    const base = planFact();
    const months = base.months.map((m) => (m.month === '2026-12' ? { ...m, groups: [goals], reserve: goals.amounts } : m));
    fixture.componentRef.setInput('matrix', { ...base, months });
    fixture.detectChanges();

    const note = el().querySelector('[data-drilldown] [data-detail-group="Goals"] [data-without-plan]')!;
    expect(note.textContent!.replace(/\s+/g, ' ').trim()).toBe('без плановой суммы: прогноз 400');
  });

  it('shows no note and no scope when the rows without a plan of a sum have a zero fact and forecast', () => {
    const zero = { actual: '0', forecast: '0.00', unavailable: { actual: null, forecast: null } };
    const goals = { group: 'Goals' as const, amounts: amounts({ planned: '1000', actual: '0', deviation: '-1000', forecast: '0', forecastDeviation: '-1000', withoutPlan: zero }), effectiveAssigned: '1000' };
    const base = planFact();
    const months = base.months.map((m) => (m.month === '2026-12' ? { ...m, groups: [goals], reserve: goals.amounts } : m));
    fixture.componentRef.setInput('matrix', { ...base, months });
    fixture.detectChanges();

    const detail = el().querySelector('[data-drilldown] [data-detail-group="Goals"]')!;
    expect(detail.querySelector('[data-without-plan]')).toBeNull();
    expect(detail.querySelector('[data-deviation-scope]')).toBeNull();
    expect(el().querySelector('[data-group="Goals"] [data-group-total="2026-12"] [data-without-plan]')).toBeNull();
  });

  it('shows the group «Направление неизвестно» with its rows and the reason in the grid and in the drill-down of the month', () => {
    const base = planFact();
    const unknownItem = {
      ...base.months[1].items[0],
      kind: 'PlannedTransaction' as const,
      sourceId: 'p-gone',
      name: 'Удалённая операция',
      direction: 'Unknown' as const,
      group: 'Unknown' as const,
      status: 'Unavailable' as const,
      reason: 'Источник удалён',
      amounts: amounts({ planned: null, unavailable: { ...NONE, planned: 'SourceUnavailable' } }),
    };
    const months = base.months.map((m) => (m.month === '2026-12' ? { ...m, items: [...m.items, unknownItem] } : m));
    const rows = [...base.rows, matrixRowFixture({ kind: 'PlannedTransaction', sourceId: 'p-gone', name: 'Удалённая операция', group: 'Unknown', direction: 'Unknown', unavailableReason: 'Источник удалён' })];
    fixture.componentRef.setInput('matrix', { ...base, months, rows });
    fixture.detectChanges();

    const group = el().querySelector('[data-plan-fact] [data-group="Unknown"]')!;
    expect(group.textContent).toContain('Направление неизвестно');
    expect(group.querySelector('[data-unknown-reason]')).not.toBeNull();
    expect(group.querySelector('[data-row][data-source="p-gone"]')!.textContent).toContain('Источник удалён');
    const detail = el().querySelector('[data-drilldown] [data-detail-group="Unknown"]')!;
    expect(detail.querySelector('[data-item="p-gone"]')!.textContent).toContain('Удалённая операция');
  });

  it('has no group «Направление неизвестно» when no row or item has it', () => {
    expect(el().querySelector('[data-group="Unknown"]')).toBeNull();
  });

  it('#126: the debt queue of the plan in priority order with its coverage forecast, overdue risk and no repayment date', () => {
    fixture.componentRef.setInput('currencies', [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]);
    const debt = (overrides: object) => ({
      fundId: 'f-1', name: 'Долг 300', priority: 10, currencyId: 'c-usd', remaining: '300', leftToProvide: '300', coveredMonth: '2027-01',
      beyondHorizon: false, rateMissing: false, targetDate: null, overdue: false, overdueRisk: false, status: 'Forecast', ...overrides,
    });
    fixture.componentRef.setInput('matrix', {
      ...planFact(),
      debtQueue: [
        debt({}),
        debt({ fundId: 'f-2', name: 'Долг 200', priority: 5, coveredMonth: null, beyondHorizon: true, status: 'BeyondHorizon', targetDate: '2027-01-15', overdueRisk: true }),
      ],
    });
    fixture.detectChanges();
    const queue = el().querySelector('[data-debt-queue-panel]')!;
    expect([...queue.querySelectorAll('[data-debt]')].map((li) => li.getAttribute('data-debt'))).toEqual(['f-1', 'f-2']);
    expect(queue.querySelector('[data-debt="f-1"]')!.textContent).toContain('покрытие: январь 2027');
    expect(queue.querySelector('[data-debt="f-2"]')!.textContent).toContain('за горизонтом плана');
    expect(queue.querySelector('[data-debt-risk]')!.textContent).toContain('не успевает к 15.01.2027');
  });

  it('#126: no debt queue panel without a debt repayment item', () => {
    expect(el().querySelector('[data-debt-queue-panel]')).toBeNull();
  });

  // #142 (ADR-0031)
  it('#142: no «Неполно» badge and no tooltip — the reasons of the month are text, the free balance has its own note, the issues their actions', () => {
    const base = planFact();
    const months = base.months.map((month) =>
      month.month === '2026-12' ? { ...month, coverage: { status: 'Partial' as const, reasons: ['Строки расходятся с итогами месяца'] } } : month,
    );
    fixture.componentRef.setInput('matrix', { ...base, coverage: { status: 'Partial', reasons: ['Строки расходятся с итогами месяца'] }, months });
    fixture.componentRef.setInput('issueView', {
      issues: [
        {
          key: 'reason:RowsNotReconciled',
          text: 'Строки расходятся с итогами месяца',
          effects: ['План/факт: дек 2026'],
          items: [],
          actions: [],
          status: null,
          busy: false,
          rate: null,
        },
      ],
      freeNotes: new Map([['2027-01', { text: 'не учтено 200 EUR — нет курса EUR → USD', tone: 'warning' }]]),
    });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent?.toLowerCase()).not.toContain('неполно');
    expect(el.querySelector('[data-plan-fact] [data-issue]')?.textContent).toContain('Строки расходятся с итогами месяца');
    expect(el.querySelector('[data-plan-fact] [data-issue-effects]')?.textContent).toContain('План/факт: дек 2026');
    expect(el.querySelector('[data-drilldown] [data-coverage-reasons]')?.textContent).toBe('Строки расходятся с итогами месяца');
    expect(el.querySelector('[data-drilldown] .grid-head [title]')).toBeNull();
    const notes = Array.from(el.querySelectorAll('[data-free-note]'));
    expect(notes.map((note) => [note.closest('td')?.getAttribute('data-month'), note.textContent])).toEqual([['2027-01', 'не учтено 200 EUR — нет курса EUR → USD']]);
  });
});

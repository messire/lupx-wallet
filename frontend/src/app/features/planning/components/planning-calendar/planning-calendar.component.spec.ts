import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { PlanningCalendarIntent, PlanningCalendarViewModel } from '../../view-models/planning-calendar.view-model';
import { PlanningCalendarComponent } from './planning-calendar.component';

/** Default renderer of `planning.calendar` (Indigo Glass) with the read-model fields of P3.6 (P3.8 parity check). */

const vm: PlanningCalendarViewModel = {
  view: 'month',
  status: 'ready',
  errorMessage: null,
  refreshing: false,
  monthLabel: 'Ноябрь 2026',
  totals: [{ currencyId: 'c-usd', currencyCode: 'USD', label: 'Осталось', scopeText: 'Кошельки «в общей сумме»', incomeText: '+0.00 USD', expenseText: '−225.00 USD', subsetLabel: 'План «Аренда»', incomplete: true }],
  totalsError: null,
  overdueCount: 0,
  overdueHint: '',
  loanPayments: null,
  loansError: null,
  overdueElsewhere: [],
  weekdays: ['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'],
  weeks: [
    [
      {
        date: '2026-11-02',
        day: 2,
        inMonth: true,
        isToday: false,
        selected: false,
        tabStop: true,
        dropTarget: false,
        ariaLabel: '2 ноября',
        chips: [],
        moreCount: 0,
        amounts: { incomeText: '+1 250.00 USD', expenseText: '−200.00 USD', incomplete: true },
      },
    ],
  ],
  selectedDay: null,
  drag: null,
  dayGroups: [],
  empty: null,
};

function render(model: PlanningCalendarViewModel): { el: HTMLElement; actions: PlanningCalendarIntent[] } {
  const fixture = TestBed.createComponent(PlanningCalendarComponent);
  fixture.componentRef.setInput('vm', model);
  const actions: PlanningCalendarIntent[] = [];
  fixture.componentInstance.action.subscribe((intent) => actions.push(intent));
  fixture.detectChanges();
  return { el: fixture.nativeElement as HTMLElement, actions };
}

describe('PlanningCalendarComponent (default planning.calendar)', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideRouter([])] }));

  it('shows the day sums, the subset label and the incomplete mark from the read model', () => {
    const { el } = render(vm);
    expect(el.querySelector('[data-date="2026-11-02"] .day__sums')?.textContent).toContain('+1 250.00 USD');
    expect(el.querySelector('[data-date="2026-11-02"] .day__sums')?.textContent).toContain('−200.00 USD');
    expect(el.textContent).toContain('План «Аренда»');
    expect(el.textContent).toContain('Неполно');
  });

  it('offers «Повторить» for the totals error as retry-totals', () => {
    const { el, actions } = render({ ...vm, totals: [], totalsError: 'Не удалось загрузить итоги' });
    expect(el.textContent).toContain('Не удалось загрузить итоги');
    const retry = Array.from(el.querySelectorAll('button')).find((button) => button.textContent?.includes('Повторить'));
    retry?.click();
    expect(actions).toContainEqual({ type: 'retry-totals' });
  });

  it('a loan event links to «Изменить сумму платежа» of its exact item (#121)', () => {
    const link = { label: 'Изменить сумму платежа', path: '/obligations/loans', query: { loanId: 'loan-1', action: 'change-amount', position: '0' } };
    const { el } = render({
      ...vm,
      view: 'list',
      dayGroups: [
        {
          date: '2026-11-03',
          title: '3 ноября, вторник',
          isToday: false,
          events: [
            {
              key: 'loan:loan-1:0',
              kind: 'loan',
              title: 'Ипотека',
              subtitle: 'Платёж по кредиту',
              notes: [],
              amountText: '−25.00 USD',
              positive: false,
              statusLabel: 'К оплате',
              statusTone: 'warning',
              actionsLabel: null,
              loanLink: { label: 'Внести платёж', path: '/obligations/loans', query: { loanId: 'loan-1', action: 'pay' } },
              loanAmountLink: link,
            },
          ],
        },
      ],
    });
    const anchor = el.querySelector('[data-testid="calendar-loan-change-amount"]');
    expect(anchor?.getAttribute('href')).toBe('/obligations/loans?loanId=loan-1&action=change-amount&position=0');
  });
});

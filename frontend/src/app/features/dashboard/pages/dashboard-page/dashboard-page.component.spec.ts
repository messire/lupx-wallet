import { provideHttpClient } from '@angular/common/http';
import { SpendingPlansReport } from '../../../../data-access/spending-plans/spending-plans-api.models';
import { DASHBOARD_SPENDING_PLAN_KEY } from '../../dashboard-spending';
import { spendingSummaryFixture as spendingSummary } from '../../dashboard.testing';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { FreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { RECENT_WINDOWS_DAYS } from '../../dashboard.facade';
import {
  debtsFixture,
  emptyPage,
  executionFixture,
  financialPlanFixture,
  freeFundsFixture,
  upcomingFixture,
  usd,
} from '../../dashboard.testing';
import { DashboardComponent } from './dashboard-page.component';

const api = environment.apiBaseUrl;

describe('DashboardComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  function take(path: string): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}`);
  }

  interface Answers {
    freeFunds?: FreeFunds | 'not-found';
    budget?: ReturnType<typeof executionFixture> | null;
    forecast?: ReturnType<typeof financialPlanFixture>;
    funds?: unknown[];
    spending?: SpendingPlansReport | 'error' | 'pending';
  }

  function render(answers: Answers = {}) {
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    const free = take('/reporting/free-funds');
    if (answers.freeFunds === 'not-found') {
      free.flush(null, { status: 404, statusText: 'Not Found' });
      take('/reporting/upcoming-payments').flush(null, { status: 404, statusText: 'Not Found' });
      take('/reporting/debts-summary').flush(null, { status: 404, statusText: 'Not Found' });
      take('/reporting/financial-plan').flush(null, { status: 404, statusText: 'Not Found' });
    } else {
      free.flush(answers.freeFunds ?? freeFundsFixture());
      take('/reporting/upcoming-payments').flush(upcomingFixture());
      take('/reporting/debts-summary').flush(debtsFixture());
      take('/reporting/financial-plan').flush(answers.forecast ?? financialPlanFixture());
    }
    take('/wallets').flush({ data: [{ id: 'w-1', name: 'Основной', displayCurrencyId: 'c-usd', isPrimary: true, currentBalance: { amount: '1234.56', currencyId: 'c-usd' } }], pagination: { nextCursor: null, hasMore: false } });
    take('/currencies').flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: { nextCursor: null, hasMore: false } });
    take('/operation-types/tree').flush({ data: [{ id: 'ot-rent', name: 'Аренда', behaviorKind: 'Expense', isActive: true }], pagination: { nextCursor: null, hasMore: false } });
    if (answers.budget) {
      take('/budgets').flush({
        data: [{ id: 'b-usd', month: '2026-11', currencyId: 'c-usd', limits: [], createdAt: '', updatedAt: '' }],
        pagination: { nextCursor: null, hasMore: false },
      });
      take('/budgets/b-usd/execution').flush(answers.budget);
    } else {
      take('/budgets').flush(emptyPage);
    }
    take('/funds').flush(answers.funds ? { data: answers.funds, pagination: { nextCursor: null, hasMore: false } } : emptyPage);
    const spending = take('/reporting/spending-plans');
    if (answers.spending === 'error') {
      spending.flush({ title: 'Сбой' }, { status: 500, statusText: 'Server Error' });
    } else if (answers.spending !== 'pending') {
      spending.flush(answers.spending ?? { asOf: '2026-12-07', items: [] });
    }
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    return { fixture, element, text: (element.textContent ?? '').replace(/\s+/g, ' ') };
  }

  it('shows the page heading, the free funds summary with its composition bar and the upcoming payments', () => {
    const { element, text } = render();
    expect(element.querySelector('h1')?.textContent).toBe('Обзор');
    expect(text).toContain('3 250');
    expect(text).toContain('8 450.00 USD');
    expect(text).toContain('5 200.00 USD');
    expect(element.querySelector('.composition__bar')).not.toBeNull();
    expect(text).toContain('Аренда');
    expect(text).toContain('3 000.00 USD');
    expect(text).toContain('1 активный кредит');
    // Debts are funds since ADR-0010 В13: no separate debts total on the Dashboard.
    expect(element.querySelector('.dash-cell--debts')).toBeNull();
    expect(text).not.toContain('Остаток долгов');
    expect(element.querySelector('a[href="/dashboard/liquidity"]')).not.toBeNull();
    expect(element.querySelector('a[href="/obligations/loans"]')).not.toBeNull();
    expect(element.querySelector('app-forecast-step-chart svg')).not.toBeNull();
  });

  it('shows the forecast to the end of the current month from the financial plan: money, free balance, minimum and the gap', () => {
    const { element, text } = render({ forecast: financialPlanFixture({ freeEnd: usd('2900') }) });
    const forecast = element.querySelector('app-dashboard-forecast') as HTMLElement;
    expect(forecast.textContent).toMatch(/3\s385/);
    expect(forecast.textContent).toMatch(/Свободно\s*2\s900/);
    expect(forecast.textContent).toContain('-615');
    expect(forecast.textContent).toContain('кассовый разрыв с 27 декабря');
    expect(forecast.querySelector('a[href="/planning"]')).not.toBeNull();
    expect(text).toContain('Минимум по прогнозу');
  });

  it('shows a short incomplete mark when the forecast coverage is partial', () => {
    const plan = financialPlanFixture();
    plan.totals.coverage = plan.totals.coverage.map((entry) => (entry.metric === 'Forecast' ? { ...entry, status: 'Partial' as const } : entry));
    const { element } = render({ forecast: plan });
    expect(element.querySelector('app-dashboard-forecast')?.textContent).toContain('Неполно');
  });

  it('shows a fund as «отложено · ещё отложить» next to the coverage percent; spent and what is left only once spent', () => {
    const m = (amount: string) => ({ amount, currencyId: 'c-usd' });
    const base = {
      currencyId: 'c-usd', targetAmount: m('3000.00'), creditorName: null, startDate: null, deficit: m('0'), linkedLoanId: null,
      status: 'Active', hasAllocationHistory: true, allocations: [], createdAt: '', updatedAt: '',
    };
    const { text } = render({
      funds: [
        { ...base, id: 'f-1', name: 'Отпуск', reserved: m('1800.00'), spent: m('0'), remaining: m('3000.00'), toReserve: m('1200.00'), progress: '0.6', isReached: false, hasSpendings: false, spendings: [] },
        { ...base, id: 'f-2', name: 'Долг Ивану', reserved: m('100.00'), spent: m('500.00'), remaining: m('2500.00'), toReserve: m('2400.00'), progress: '0.2', isReached: false, hasSpendings: true, spendings: [] },
      ],
    });
    expect(text).toContain('отложено 1 800.00 USD · ещё отложить 1 200.00 USD');
    expect(text).toContain('покрыто 60%');
    expect(text).not.toContain('осталось до цели 3 000.00 USD');
    expect(text).toContain('потрачено 500.00 USD · осталось до цели 2 500.00 USD');
  });

  it('renders a deficit as text instead of the composition bar', () => {
    const { element, text } = render({
      freeFunds: freeFundsFixture({ actualAmount: usd('1000.00'), reservedAmount: usd('1500.00'), freeAmount: usd('-500.00'), deficitAmount: usd('500.00') }),
    });
    expect(element.querySelector('.composition__bar')).toBeNull();
    expect(text).toContain('Дефицит обеспечения: 500.00 USD');
    expect(text).toContain('Дефицит обеспечения резервов');
  });

  it('marks the summary as incomplete and lists excluded wallets when a rate is missing', () => {
    const { text } = render({
      freeFunds: freeFundsFixture({ excludedWallets: [{ walletId: 'w-1', reason: 'Нет курса EUR → USD' }] }),
    });
    expect(text).toContain('Сумма неполная');
    expect(text).toContain('Основной — Нет курса EUR → USD');
  });

  it('lists an account without a rate of a wallet that still counts (ADR-0012)', () => {
    const base = freeFundsFixture();
    const { text } = render({
      freeFunds: freeFundsFixture({
        excludedAccounts: [{ walletId: 'w-1', accountId: 'acc-xyz', currencyId: 'c-xyz', reason: 'Нет курса XYZ → USD' }],
        wallets: [{ ...base.wallets[0], excludedAccountIds: ['acc-xyz'] }],
      }),
    });
    expect(text).toContain('Сумма неполная');
    expect(text).toContain('Нет курса XYZ → USD');
    expect(text).toContain('счёт без курса не учтён');
  });

  it('shows the onboarding state without a primary wallet instead of zeros', () => {
    const { element, text } = render({ freeFunds: 'not-found' });
    expect(text).toContain('Назначьте основной кошелёк');
    expect(element.querySelector('a[href="/wallets"]')).not.toBeNull();
    expect(text).not.toContain('0.00');
    expect(element.querySelector('app-error-state')).toBeNull();
  });

  it('without a primary wallet shows one onboarding message, leaves out the dependent blocks and keeps the wallets list (UI v2.1)', () => {
    const { element, text } = render({ freeFunds: 'not-found' });
    for (const cell of ['risk', 'loans', 'minimum', 'forecast', 'payments']) {
      expect(element.querySelector(`.dash-cell--${cell}`), cell).toBeNull();
    }
    expect(text).not.toContain('Нужен основной кошелёк');
    expect(element.querySelector('.dash-cell--wallets')?.textContent).toMatch(/1\s234\.56 USD/);
    expect(element.querySelector('.dash-cell--budget')).not.toBeNull();
    expect(element.querySelector('.dash-cell--recent')).not.toBeNull();
  });

  it('shows warnings as a compact block when there are any (UI v2.1)', () => {
    const { element, text } = render();
    expect(element.querySelector('.dash-cell--risk')).not.toBeNull();
    expect(text).not.toContain('Предупреждений нет');
  });

  it('shows «no warnings» as a quiet header status instead of an empty card (UI v2.1)', () => {
    const { element, text } = render({
      forecast: financialPlanFixture({ firstNegativeCashDate: null }),
    });
    expect(element.querySelector('.dash-cell--risk')).toBeNull();
    expect(element.querySelector('.dashboard__status')?.textContent).toContain('Предупреждений нет');
    expect(text).toContain('Обзор');
  });

  it('clamps the budget bar at 100 % but keeps the exact percent and the overspend', () => {
    const { element, text } = render({
      budget: executionFixture({ limit: '4000', budgetedActual: '4800', remaining: '-800', actual: '4900' }, { unbudgeted: { actual: '100' } }),
    });
    const bar = element.querySelector('.dash-cell--budget [role="progressbar"]');
    expect(bar?.getAttribute('aria-valuenow')).toBe('100');
    expect(bar?.getAttribute('aria-valuetext')).toContain('120%');
    expect(text).toContain('120% лимита');
    expect(text).toContain('перерасход -800 USD');
    expect(text).toMatch(/Вне бюджета\s*100 USD/);
  });

  it('does not divide by a zero budget limit', () => {
    const { element, text } = render({ budget: executionFixture({ limit: '0', budgetedActual: '0', remaining: '0', actual: '50' }, { unbudgeted: { actual: '50' } }) });
    expect(element.querySelector('.dash-cell--budget [role="progressbar"]')).toBeNull();
    expect(text).toContain('Лимиты не заданы');
    expect(text).toMatch(/Вне бюджета\s*50 USD/);
  });

  it('handles the block slot intents: the budget currency switch and a retry after an error', () => {
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    take('/reporting/free-funds').flush(freeFundsFixture());
    take('/reporting/upcoming-payments').flush(upcomingFixture());
    take('/reporting/debts-summary').flush(debtsFixture());
    take('/reporting/financial-plan').flush(financialPlanFixture());
    take('/wallets').flush({ data: [{ id: 'w-1', name: 'Основной', displayCurrencyId: 'c-usd', isPrimary: true, currentBalance: { amount: '1234.56', currencyId: 'c-usd' } }], pagination: { nextCursor: null, hasMore: false } });
    take('/currencies').flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }, { id: 'c-eur', code: 'EUR', name: 'Euro' }], pagination: { nextCursor: null, hasMore: false } });
    take('/operation-types/tree').flush(emptyPage);
    const budgets = {
      data: [
        { id: 'b-usd', month: '2026-11', currencyId: 'c-usd', limits: [], createdAt: '', updatedAt: '' },
        { id: 'b-eur', month: '2026-11', currencyId: 'c-eur', limits: [], createdAt: '', updatedAt: '' },
      ],
      pagination: { nextCursor: null, hasMore: false },
    };
    take('/budgets').flush(budgets);
    take('/budgets/b-usd/execution').flush(executionFixture({ limit: '4000', budgetedActual: '1000', remaining: '3000', actual: '1000' }));
    take('/funds').flush(null, { status: 500, statusText: 'Server Error' });
    take('/reporting/spending-plans').flush({ asOf: '2026-12-07', items: [] });
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    const eur = [...element.querySelectorAll<HTMLButtonElement>('.dash-cell--budget .segmented__item')].find((button) => button.textContent?.trim() === 'EUR');
    expect(eur).toBeDefined();
    eur!.click();
    take('/budgets').flush(budgets);
    take('/budgets/b-eur/execution').flush(executionFixture({ limit: '100', budgetedActual: '10', remaining: '90', actual: '10' }));

    const retry = element.querySelector<HTMLButtonElement>('.dash-cell--funds app-error-state button');
    expect(retry).not.toBeNull();
    retry!.click();
    take('/funds').flush(emptyPage);
    fixture.detectChanges();
    expect(element.querySelector('.dash-cell--funds')?.textContent).toContain('Активных фондов нет');
  });

  describe('spending plan widget (#67)', () => {
    const report = (items: SpendingPlansReport['items']): SpendingPlansReport => ({ asOf: '2026-12-07', items });

    afterEach(() => localStorage.removeItem(DASHBOARD_SPENDING_PLAN_KEY));

    it('is left out without active plans', () => {
      const { element } = render({ spending: report([spendingSummary({ id: 'done', status: 'Completed' })]) });
      expect(element.querySelector('.dash-cell--spending')).toBeNull();
      expect(element.querySelector('.dash-grid--spending')).toBeNull();
    });

    it('shows the card while loading instead of leaving it out', () => {
      const { element } = render({ spending: 'pending' });
      expect(element.querySelector('.dash-cell--spending app-loading-state')).not.toBeNull();
      expect(element.querySelector('.dash-grid--spending')).not.toBeNull();
    });

    it('shows a loading failure with «Повторить» instead of leaving the card out', () => {
      const { element } = render({ spending: 'error' });
      const cell = element.querySelector('.dash-cell--spending')!;
      expect(cell.querySelector('app-error-state')).not.toBeNull();
      expect(cell.textContent).toContain('Повторить');
    });

    it('shows the first active plan in the server order: remainder, today\'s average limit, signed deviation and a link to the detail', () => {
      const { element } = render({
        spending: report([
          spendingSummary({ id: 'early', name: 'Неделя', endDate: '2026-12-31' }, { remaining: '-15', deviationToDate: '-15' }),
          spendingSummary({ id: 'late', name: 'Отпуск', endDate: '2026-12-10' }),
        ]),
      });
      const cell = element.querySelector('.dash-cell--spending')!;
      const text = (cell.textContent ?? '').replace(/\s+/g, ' ');
      expect(text).toContain('Неделя');
      expect(text).toContain('в среднем на день, включая сегодня');
      expect(text).toContain('\u221215 USD');
      expect(text).toContain('перерасход');
      expect(cell.querySelector('a[href="/planning/spending/early"]')).not.toBeNull();
      expect(cell.querySelectorAll('.segmented__item')).toHaveLength(2);
    });

    it('remembers the chosen plan', () => {
      const { element, fixture } = render({
        spending: report([spendingSummary({ id: 'a', name: 'Первый', endDate: '2026-12-10' }), spendingSummary({ id: 'b', name: 'Второй', endDate: '2026-12-20' })]),
      });
      const second = [...element.querySelectorAll<HTMLButtonElement>('.dash-cell--spending .segmented__item')].find((button) => button.textContent?.includes('Второй'))!;
      second.click();
      fixture.detectChanges();
      expect(localStorage.getItem(DASHBOARD_SPENDING_PLAN_KEY)).toBe('b');
      expect(element.querySelector('.dash-cell--spending a[href="/planning/spending/b"]')).not.toBeNull();
    });
  });

  describe('wallet context menu of «Кошельки» (issue #65 §2)', () => {
    function openMenu(element: HTMLElement, fixture: ReturnType<typeof render>['fixture']): HTMLElement {
      const row = element.querySelector<HTMLElement>('app-dashboard-wallets [data-wallet-id="w-1"]')!;
      const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 15, clientY: 20 });
      (row.firstElementChild ?? row).dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
      fixture.detectChanges();
      return element.querySelector<HTMLElement>('app-context-menu[data-wallet-context-menu="w-1"]')!;
    }
    const item = (menu: HTMLElement, label: string) =>
      Array.from(menu.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')).find((el) => el.querySelector('.app-context-menu__label')?.textContent?.trim() === label)!;

    it('right click on a wallet row opens the same six actions; the primary wallet cannot be archived', () => {
      const { fixture, element } = render();
      const menu = openMenu(element, fixture);
      expect(menu).not.toBeNull();
      const labels = Array.from(menu.querySelectorAll('[role="menuitem"] .app-context-menu__label')).map((el) => el.textContent?.trim());
      expect(labels).toEqual(['Добавить трату', 'Добавить доход', 'Изменить остаток', 'Добавить счёт', 'История', 'Архивировать']);
      expect(item(menu, 'Архивировать').getAttribute('aria-disabled')).toBe('true');
    });

    it.each([
      ['Добавить доход', ['/operations'], { create: 'operation', kind: 'Income', walletId: 'w-1' }],
      ['История', ['/operations'], { walletId: 'w-1' }],
      ['Добавить счёт', ['/wallets'], { walletAction: 'add-account', walletId: 'w-1' }],
    ])('«%s» leads to the existing form / command with this wallet', (label, path, queryParams) => {
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      const { fixture, element } = render();
      item(openMenu(element, fixture), label).click();
      fixture.detectChanges();
      expect(navigate).toHaveBeenCalledWith(path, { queryParams });
    });
  });
});

import { ToastService } from '@shared/ui/toast/toast.service';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { DailyFinance } from '../../../../data-access/reporting/daily-finance.models';
import { dailyFinanceFixture, operationFixture, usd } from '../../dashboard.testing';
import { BusinessDateService } from '../../../../data-access/settings/business-date.service';
import { setBusinessTimeZone } from '@shared/ui/date-input/calendar-date';
import { DASHBOARD_SECTION_LINKS, DashboardComponent, FOREGROUND_REFRESH_MIN_AGE_MS } from './dashboard-page.component';

const api = environment.apiBaseUrl;
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const primaryWallet = {
  id: 'w-1',
  name: 'Основной',
  displayCurrencyId: 'c-usd',
  isPrimary: true,
  isArchived: false,
  currentBalance: { amount: '1234.56', currencyId: 'c-usd' },
};
const partial = (reasons: string[]) => ({ status: 'Partial' as const, reasons });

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
    return httpMock.expectOne((request) => request.url === `${api}${path}` && request.method === 'GET');
  }

  interface Answers {
    daily?: DailyFinance | 'not-found' | 'error';
    wallets?: unknown[];
  }

  /** Issue #137: the page reads no operation list — neither on open nor after a write. */
  function expectNoOperationList(): void {
    httpMock.expectNone((request) => request.url === `${api}/operations` && request.method === 'GET');
  }

  function render(answers: Answers = {}) {
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    const daily = take('/reporting/daily-finance');
    if (answers.daily === 'not-found') {
      daily.flush(null, { status: 404, statusText: 'Not Found' });
    } else if (answers.daily === 'error') {
      daily.flush({ title: 'Сбой', detail: 'Отчёт недоступен' }, { status: 500, statusText: 'Server Error' });
    } else {
      daily.flush(answers.daily ?? dailyFinanceFixture());
    }
    take('/wallets').flush(page(answers.wallets ?? [primaryWallet]));
    take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
    fixture.detectChanges();
    // The type picker of the quick entry (shown with active wallets) loads the operation type reference itself.
    httpMock.match((request) => request.url === `${api}/operation-types/tree`).forEach((request) =>
      request.flush(
        page([
          { id: 'ot-food', name: 'Еда', behaviorKind: 'Expense', isActive: true, parentId: null },
          { id: 'ot-salary', name: 'Зарплата', behaviorKind: 'Income', isActive: true, parentId: null },
        ]),
      ),
    );
    expectNoOperationList();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const metric = (name: string) => (element.querySelector(`[data-metric="${name}"]`)?.textContent ?? '').replace(/\s+/g, ' ').trim();
    return { fixture, element, metric, text: (element.textContent ?? '').replace(/\s+/g, ' ') };
  }

  it('issue #137: no «Последние операции» block, no local «Журнал» link and no operation list request', () => {
    const { element, text } = render();
    expect(text).not.toContain('Последние операции');
    expect(element.querySelector('.dash-cell--recent')).toBeNull();
    expect(element.querySelector('lw-theme-slot[name="dashboard.recent"], app-dashboard-recent')).toBeNull();
    expect([...element.querySelectorAll('a')].some((link) => link.textContent?.trim() === 'Журнал')).toBe(false);
    expect(element.querySelector('a[href="/operations/transfers"]')).toBeNull();
    // The grid holds exactly the remaining cells: balances, daily metrics, quick entry, sections.
    const cells = [...element.querySelectorAll('.dash-grid > .dash-cell')].map((cell) => cell.className.match(/dash-cell--(\w+)/)?.[1]);
    expect(cells).toEqual(['hero', 'daily', 'quick', 'links']);
  });

  it('issue #137: without a primary wallet and with an empty journal — no journal block, quick entry and sections stay', () => {
    const { element, text } = render({ daily: 'not-found', wallets: [{ ...primaryWallet, isPrimary: false }] });
    expect(text).not.toContain('Последние операции');
    const cells = [...element.querySelectorAll('.dash-grid > .dash-cell')].map((cell) => cell.className.match(/dash-cell--(\w+)/)?.[1]);
    expect(cells).toEqual(['hero', 'quick', 'links']);
  });

  it('shows the minimal set of ADR-0020 §3: total and free balance, spending, month-end amounts and the daily limit', () => {
    const { element, metric, text } = render();
    expect(element.querySelector('h1')?.textContent).toBe('Главная');
    // Balances: free (hero) and the total.
    expect(text).toContain('Свободные средства');
    expect(text).toMatch(/1\s600/);
    expect(text).toMatch(/Общий баланс\s*1\s750\.00 USD/);
    // Daily metrics are the server's values as text.
    expect(metric('daily-limit')).toContain('80');
    expect(metric('daily-limit')).toContain('20 дн.');
    expect(metric('spent-today')).toMatch(/100\.00 USD/);
    expect(metric('spent-week')).toMatch(/250\.00 USD/);
    expect(metric('spent-month')).toMatch(/900\.00 USD/);
    expect(metric('free-end')).toContain('Свободно на конец месяца');
    expect(metric('free-end')).toMatch(/1\s200\.00 USD/);
    expect(metric('available')).toContain('Доступно до конца месяца');
    expect(metric('available')).toMatch(/1\s600\.00 USD/);
    expect(element.querySelector('[data-metric="deficit"]')).toBeNull();
    expect(text).not.toContain('Неполно');
  });

  it('leaves the former blocks to their sections: no spending plan widget, no forecast chart, no budget or funds — links instead', () => {
    const { element } = render();
    for (const cell of ['spending', 'forecast', 'budget', 'funds', 'wallets', 'risk', 'payments']) {
      expect(element.querySelector(`.dash-cell--${cell}`), cell).toBeNull();
    }
    expect(element.querySelector('app-forecast-step-chart')).toBeNull();
    const links = [...element.querySelectorAll<HTMLAnchorElement>('.dash-cell--links a[data-link]')];
    expect(links.map((link) => link.getAttribute('href'))).toEqual(DASHBOARD_SECTION_LINKS.map((link) => link.path));
    expect(element.querySelector('a[href="/planning/spending"]')).not.toBeNull();
    expect(element.querySelector('a[href="/dashboard/liquidity"]')).not.toBeNull();
  });

  it('shows the deficit of the mandatory trajectory next to a zero limit and names the limiting day', () => {
    const base = dailyFinanceFixture();
    const { metric } = render({
      daily: dailyFinanceFixture({
        dailyLimit: { amount: usd('0'), coverage: base.dailyLimit.coverage, limitingFactor: 'Trajectory', limitingDate: '2026-12-20', deficit: usd('200.00') },
      }),
    });
    expect(metric('daily-limit')).toContain('ограничение 20 декабря');
    expect(metric('deficit')).toMatch(/Дефицит 200\.00 USD/);
  });

  it('shows «—» and the reasons when the limit cannot be computed (no rate)', () => {
    const base = dailyFinanceFixture();
    const { metric, text } = render({
      daily: dailyFinanceFixture({
        balances: { ...base.balances, freeCoverage: partial(['Счета без курса не учтены']) },
        dailyLimit: { amount: null, coverage: partial(['Счета без курса не учтены']), limitingFactor: null, limitingDate: null, deficit: usd('0') },
      }),
    });
    expect(metric('daily-limit')).toContain('—');
    expect(metric('daily-limit')).toContain('данные неполные');
    expect(text).toContain('Неполно');
    expect(text).toContain('Счета без курса не учтены');
  });

  it('without a primary wallet shows one onboarding message and no daily block, not zeros', () => {
    const { element, text } = render({ daily: 'not-found' });
    expect(text).toContain('Назначьте основной кошелёк');
    expect(element.querySelector('a[href="/wallets"]')).not.toBeNull();
    expect(element.querySelector('.dash-cell--daily')).toBeNull();
    expect(element.querySelector('app-error-state')).toBeNull();
    expect(text).not.toContain('0.00');
  });

  it('shows an error with a retry that reads the metrics again', () => {
    const { element, fixture } = render({ daily: 'error' });
    const retry = element.querySelector<HTMLButtonElement>('.dash-cell--daily app-error-state button');
    expect(retry).not.toBeNull();
    retry!.click();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    fixture.detectChanges();
    expect(element.querySelector('[data-metric="daily-limit"]')?.textContent).toContain('80');
  });

  describe('new business date and foreground (release blocker #99, fake clock)', () => {
    let visibility: DocumentVisibilityState = 'visible';

    beforeEach(() => {
      vi.useFakeTimers();
      visibility = 'visible';
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => visibility });
    });

    afterEach(() => {
      delete (document as { visibilityState?: unknown }).visibilityState;
      vi.useRealTimers();
      setBusinessTimeZone('UTC');
    });

    /** The user's zone from the server settings, as after login. */
    function zone(timeZoneId: string): void {
      TestBed.inject(BusinessDateService).load().subscribe();
      httpMock
        .expectOne(`${api}/settings`)
        .flush({ timeZoneId, timeZoneIsDefault: false, businessDate: '2026-12-31', updatedAt: '2026-12-01T00:00:00Z' });
    }

    function setVisibility(state: DocumentVisibilityState): void {
      visibility = state;
      document.dispatchEvent(new Event('visibilitychange'));
      // BusinessDateService re-reads the saved zone on the foreground: the same zone.
      httpMock.match(`${api}/settings`).forEach((request) =>
        request.flush({ timeZoneId: 'Europe/Belgrade', timeZoneIsDefault: false, businessDate: '2027-01-01', updatedAt: '2026-12-01T00:00:00Z' }),
      );
    }

    const dailyRequests = () => httpMock.match((request) => request.url === `${api}/reporting/daily-finance`);
    const header = (element: HTMLElement) => element.querySelector('.dashboard__date')?.textContent ?? '';

    const newYear = dailyFinanceFixture({
      asOf: '2027-01-01',
      monthEnd: '2027-01-31',
      daysLeft: 31,
      spending: { ...dailyFinanceFixture().spending, weekStart: '2026-12-28', monthStart: '2027-01-01' },
    });
    const lastDay = dailyFinanceFixture({
      asOf: '2026-12-31',
      monthEnd: '2026-12-31',
      daysLeft: 1,
      spending: { ...dailyFinanceFixture().spending, weekStart: '2026-12-28', monthStart: '2026-12-01' },
    });

    it('reads the metrics again at midnight of the zone (month, year, ISO week end) and the header follows the server asOf', () => {
      vi.setSystemTime(new Date('2026-12-31T22:58:00Z')); // 23:58 in Belgrade
      zone('Europe/Belgrade');
      const { element, fixture } = render({ daily: lastDay });
      expect(header(element)).toContain('31 декабря 2026');

      vi.advanceTimersByTime(60_000);
      fixture.detectChanges();
      expect(dailyRequests()).toHaveLength(0);

      vi.advanceTimersByTime(60_000 + 10); // 00:00 in Belgrade, 23:00Z
      fixture.detectChanges();
      const [request] = dailyRequests();
      expect(request).toBeDefined();
      fixture.detectChanges();
      expect(header(element)).toContain('31 декабря 2026'); // the shown metrics are still of the 31st

      request.flush(newYear);
      fixture.detectChanges();
      expect(header(element)).toContain('1 января 2027');
      expect(element.textContent).toContain('с 28 декабря');
      expect(dailyRequests()).toHaveLength(0);
    });

    it('rolls over on the DST night (Belgrade, 2026-10-25: midnight is 22:00Z), once', () => {
      vi.setSystemTime(new Date('2026-10-24T21:30:00Z'));
      zone('Europe/Belgrade');
      const { element, fixture } = render({ daily: dailyFinanceFixture({ asOf: '2026-10-24', monthEnd: '2026-10-31', daysLeft: 8 }) });
      expect(header(element)).toContain('24 октября 2026');

      vi.advanceTimersByTime(30 * 60_000 + 10);
      fixture.detectChanges();
      const requests = dailyRequests();
      expect(requests).toHaveLength(1);
      requests[0].flush(dailyFinanceFixture({ asOf: '2026-10-25', monthEnd: '2026-10-31', daysLeft: 7 }));
      fixture.detectChanges();
      expect(header(element)).toContain('25 октября 2026');

      vi.advanceTimersByTime(23 * 3_600_000);
      fixture.detectChanges();
      expect(dailyRequests()).toHaveLength(0); // 25 October has 25 hours in Belgrade: still the same day
    });

    it('a rollover in a hidden tab waits for the foreground: one read, not two', () => {
      vi.setSystemTime(new Date('2026-12-31T22:58:00Z'));
      zone('Europe/Belgrade');
      const { element, fixture } = render({ daily: lastDay });

      setVisibility('hidden');
      vi.advanceTimersByTime(5 * 60_000);
      fixture.detectChanges();
      expect(dailyRequests()).toHaveLength(0);

      setVisibility('visible');
      fixture.detectChanges();
      const requests = dailyRequests();
      expect(requests).toHaveLength(1);
      requests[0].flush(newYear);
      fixture.detectChanges();
      expect(header(element)).toContain('1 января 2027');
    });

    it('back in the foreground on the same date reads again only when the last read is old enough', () => {
      vi.setSystemTime(new Date('2026-12-12T10:00:00Z'));
      zone('Europe/Belgrade');
      const { fixture } = render();

      setVisibility('hidden');
      vi.advanceTimersByTime(10_000);
      setVisibility('visible');
      fixture.detectChanges();
      expect(dailyRequests()).toHaveLength(0);

      setVisibility('hidden');
      vi.advanceTimersByTime(FOREGROUND_REFRESH_MIN_AGE_MS);
      setVisibility('visible');
      fixture.detectChanges();
      const requests = dailyRequests();
      expect(requests).toHaveLength(1);
      requests[0].flush(dailyFinanceFixture());
    });

    it('a late answer of a cancelled read never replaces the new date', () => {
      vi.setSystemTime(new Date('2026-12-31T22:58:00Z'));
      zone('Europe/Belgrade');
      const { element, fixture } = render({ daily: lastDay });

      setVisibility('hidden');
      vi.advanceTimersByTime(FOREGROUND_REFRESH_MIN_AGE_MS);
      setVisibility('visible'); // 22:59Z: the same date, an old read — read again
      fixture.detectChanges();
      const [stale] = dailyRequests();

      vi.advanceTimersByTime(60_000 + 10); // midnight in Belgrade while the read is in flight
      fixture.detectChanges();
      expect(stale.cancelled).toBe(true);
      const [fresh] = dailyRequests();
      fresh.flush(newYear);
      fixture.detectChanges();
      expect(header(element)).toContain('1 января 2027');
    });
  });

  it('quick entry left open across midnight books on the new business date', () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    try {
      vi.setSystemTime(new Date('2026-12-12T23:59:30Z'));
      const { element, fixture } = render();
      const quick = element.querySelector('.dash-cell--quick') as HTMLElement;
      const amount = quick.querySelector<HTMLInputElement>('input[name="quick-amount"]')!;
      amount.value = '5';
      amount.dispatchEvent(new Event('input'));
      const component = fixture.debugElement.query((node) => node.name === 'app-dashboard-quick-entry').componentInstance;
      component.form.controls.operationTypeId.setValue('ot-food');
      fixture.detectChanges();

      vi.setSystemTime(new Date('2026-12-13T00:00:30Z'));
      quick.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

      const post = httpMock.expectOne((request) => request.url === `${api}/operations` && request.method === 'POST');
      expect(post.request.body.operationDate).toBe('2026-12-13');
      post.flush(operationFixture('new'));
      take('/reporting/daily-finance').flush(dailyFinanceFixture());
      take('/wallets').flush(page([primaryWallet]));
    } finally {
      vi.useRealTimers();
    }
  });

  it('quick entry books an expense today in the primary wallet currency, then refreshes the metrics from the server', () => {
    const { element, fixture } = render();
    const quick = element.querySelector('.dash-cell--quick') as HTMLElement;
    expect(quick.textContent).toContain('Быстрая запись');
    const fullForm = [...quick.querySelectorAll('a')].find((link) => link.textContent?.includes('Полная форма'));
    expect(fullForm?.getAttribute('href')).toContain('create=operation');
    expect(fullForm?.getAttribute('href')).toContain('kind=Expense');

    const amount = quick.querySelector<HTMLInputElement>('input[name="quick-amount"]')!;
    amount.value = '5';
    amount.dispatchEvent(new Event('input'));
    const component = fixture.debugElement.query((node) => node.name === 'app-dashboard-quick-entry').componentInstance;
    component.form.controls.operationTypeId.setValue('ot-food');
    fixture.detectChanges();
    quick.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

    const post = httpMock.expectOne((request) => request.url === `${api}/operations` && request.method === 'POST');
    expect(post.request.body).toEqual({
      walletId: 'w-1',
      operationTypeId: 'ot-food',
      amount: '5',
      operationDate: fixture.componentInstance['facade'].today,
      currencyId: 'c-usd',
    });
    post.flush(operationFixture('new'));

    const base = dailyFinanceFixture();
    take('/reporting/daily-finance').flush(dailyFinanceFixture({ dailyLimit: { ...base.dailyLimit, amount: usd('75') } }));
    take('/wallets').flush(page([primaryWallet]));
    expectNoOperationList();
    fixture.detectChanges();
    expect(element.querySelector('[data-metric="daily-limit"]')?.textContent).toContain('75');
    expect(element.textContent).not.toContain('Последние операции');
    expect(amount.value).toBe('');
    // #135: the success goes to the app-wide toast layer, not into the page (no hidden duplicate status either).
    expect(TestBed.inject(ToastService).toasts().map((toast) => [toast.message, toast.tone])).toEqual([['Операция добавлена', 'success']]);
    expect(element.textContent).not.toContain('Операция добавлена');
  });

  it('keeps the quick form filled and shows the server error when the write fails', () => {
    const { element, fixture } = render();
    const quick = element.querySelector('.dash-cell--quick') as HTMLElement;
    const amount = quick.querySelector<HTMLInputElement>('input[name="quick-amount"]')!;
    amount.value = '5';
    amount.dispatchEvent(new Event('input'));
    fixture.debugElement.query((node) => node.name === 'app-dashboard-quick-entry').componentInstance.form.controls.operationTypeId.setValue('ot-food');
    quick.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    httpMock
      .expectOne((request) => request.url === `${api}/operations` && request.method === 'POST')
      .flush({ title: 'Ошибка', detail: 'Кошелёк в архиве' }, { status: 422, statusText: 'Unprocessable' });
    fixture.detectChanges();
    expect(quick.querySelector('[role="alert"]')?.textContent).toContain('Кошелёк в архиве');
    expect(amount.value).toBe('5');
  });

  describe('issue #162: the «Стало» composition', () => {
    const cellsOf = (element: HTMLElement) =>
      [...element.querySelectorAll('.dash-grid > .dash-cell')].map((cell) => cell.className.match(/dash-cell--(\w+)/)?.[1]);

    it('normal state: balances, daily metrics, one quick form and the links strip, no layout modifier', () => {
      const { element } = render();
      const grid = element.querySelector('.dash-grid')!;
      expect(cellsOf(element)).toEqual(['hero', 'daily', 'quick', 'links']);
      expect(grid.classList.contains('dash-grid--no-primary')).toBe(false);
      expect(grid.classList.contains('dash-grid--no-quick')).toBe(false);
      expect(element.querySelectorAll('.dash-cell--quick form')).toHaveLength(1);
      // The slot contracts stay: the balances card and the daily metrics are theme slots.
      expect(element.querySelector('lw-theme-slot[name="dashboard.position"]')).not.toBeNull();
      expect(element.querySelector('.dash-cell--daily lw-theme-slot[name="dashboard.daily"]')).not.toBeNull();
    });

    it('the strip holds all eight sections in the former order', () => {
      const { element } = render();
      const labels = [...element.querySelectorAll('.dash-cell--links a[data-link]')].map((link) => link.textContent?.trim());
      expect(labels).toEqual([
        'Свободные средства и платежи',
        'Прогноз',
        'Календарь платежей',
        'Кошельки',
        'Бюджеты',
        'Планы расходов',
        'Фонды',
        'Кредиты',
      ]);
    });

    it('without a primary wallet keeps the setup message beside the quick form', () => {
      const { element, text } = render({ daily: 'not-found', wallets: [{ ...primaryWallet, isPrimary: false }] });
      const grid = element.querySelector('.dash-grid')!;
      expect(grid.classList.contains('dash-grid--no-primary')).toBe(true);
      expect(grid.classList.contains('dash-grid--no-quick')).toBe(false);
      expect(text).toContain('Назначьте основной кошелёк');
      expect(cellsOf(element)).toEqual(['hero', 'quick', 'links']);
    });

    it('without active wallets (only archived ones) there is no quick cell and no empty column', () => {
      const { element } = render({ daily: 'not-found', wallets: [{ ...primaryWallet, isPrimary: false, isArchived: true }] });
      expect(element.querySelector('.dash-grid')!.classList.contains('dash-grid--no-quick')).toBe(true);
      expect(cellsOf(element)).toEqual(['hero', 'links']);
    });
  });

  it('does not offer the quick form without active wallets', () => {
    const { element } = render({ daily: 'not-found', wallets: [] });
    expect(element.querySelector('.dash-cell--quick')).toBeNull();
    expect(element.textContent).toContain('Создайте первый кошелёк');
  });
});

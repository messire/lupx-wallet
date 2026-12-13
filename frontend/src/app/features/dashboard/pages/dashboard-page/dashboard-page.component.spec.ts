import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { DailyFinance } from '../../../../data-access/reporting/daily-finance.models';
import { RECENT_WINDOWS_DAYS } from '../../dashboard.facade';
import { dailyFinanceFixture, emptyPage, operationFixture, usd } from '../../dashboard.testing';
import { DASHBOARD_SECTION_LINKS, DashboardComponent } from './dashboard-page.component';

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

  function flushRecent(): void {
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }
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
    take('/operation-types/tree').flush(
      page([
        { id: 'ot-food', name: 'Еда', behaviorKind: 'Expense', isActive: true, parentId: null },
        { id: 'ot-salary', name: 'Зарплата', behaviorKind: 'Income', isActive: true, parentId: null },
      ]),
    );
    flushRecent();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const metric = (name: string) => (element.querySelector(`[data-metric="${name}"]`)?.textContent ?? '').replace(/\s+/g, ' ').trim();
    return { fixture, element, metric, text: (element.textContent ?? '').replace(/\s+/g, ' ') };
  }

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
      flushRecent();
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
    flushRecent();
    fixture.detectChanges();
    expect(element.querySelector('[data-metric="daily-limit"]')?.textContent).toContain('75');
    expect(amount.value).toBe('');
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Операция добавлена');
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

  it('does not offer the quick form without active wallets', () => {
    const { element } = render({ daily: 'not-found', wallets: [] });
    expect(element.querySelector('.dash-cell--quick')).toBeNull();
    expect(element.textContent).toContain('Создайте первый кошелёк');
  });
});

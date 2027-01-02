import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { ThemeService } from '../../../../core/theme/theme.service';
import { TEST_DUSK_ID, provideTestThemes } from '../../../../core/theme/theme.testing';
import { FIXTURE_EUR, FIXTURE_USD, FIXTURE_WALLET, decemberFinancialPlan } from '../../../../data-access/reporting/financial-plan.testing';
import { PlanningOverviewComponent } from './overview-page.component';

const planUrl = `${environment.apiBaseUrl}/reporting/financial-plan`;
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('PlanningOverviewComponent (slot planning.overview)', () => {
  let httpMock: HttpTestingController;

  // jsdom has no HTMLDialogElement.showModal/close (see dialog.component.spec.ts).
  const dialogProto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const original = { showModal: dialogProto['showModal'], close: dialogProto['close'] };
  beforeAll(() => {
    dialogProto['showModal'] = function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    };
    dialogProto['close'] = function (this: HTMLDialogElement) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    };
  });
  afterAll(() => Object.assign(dialogProto, original));

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [PlanningOverviewComponent],
      providers: [provideTestThemes(), provideRouter([{ path: 'planning', component: PlanningOverviewComponent }]), provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.clear();
  });

  async function open(url = '/planning?month=2026-12') {
    await TestBed.inject(Router).navigateByUrl(url);
    const fixture = TestBed.createComponent(PlanningOverviewComponent);
    fixture.detectChanges();
    httpMock.match((req) => req.url.endsWith('/currencies')).forEach((req) =>
      req.flush(page([{ id: FIXTURE_USD, code: 'USD', name: 'Доллар' }, { id: FIXTURE_EUR, code: 'EUR', name: 'Евро' }])),
    );
    httpMock.match((req) => req.url.endsWith('/wallets')).forEach((req) =>
      req.flush(page([{ id: FIXTURE_WALLET, name: 'Основной', isArchived: false }])),
    );
    return fixture;
  }

  const planRequests = (): TestRequest[] => httpMock.match((req) => req.url === planUrl);
  const text = (root: HTMLElement) => root.textContent?.replace(/\s+/g, ' ') ?? '';
  const card = (root: HTMLElement, id: string) => root.querySelector<HTMLElement>(`[data-card="${id}"]`)!;
  const toggle = (root: HTMLElement) => root.querySelector<HTMLButtonElement>('[data-overview-details-toggle]')!;
  /** #164: the eight groups are behind the collapsed «Расчёт и исполнение». */
  const expand = (fixture: { nativeElement: HTMLElement; detectChanges(): void }) => {
    toggle(fixture.nativeElement).click();
    fixture.detectChanges();
  };

  it('asks for the month and shows the server totals: 4000 / 1815 / +2185, cash gap 27.12', async () => {
    const fixture = await open();
    const [req] = planRequests();
    expect(req.request.params.get('from')).toBe('2026-12-01');
    expect(req.request.params.get('to')).toBe('2026-12-31');
    expect(fixture.nativeElement.querySelector('app-loading-state')).not.toBeNull();

    req.flush(decemberFinancialPlan());
    fixture.detectChanges();
    expand(fixture);
    const root: HTMLElement = fixture.nativeElement;
    expect(text(card(root, 'planned'))).toContain('4 000 USD');
    expect(text(card(root, 'planned'))).toContain('1 815 USD');
    expect(text(card(root, 'planned'))).toContain('+2 185 USD');
    expect(root.querySelector('h1')?.textContent).toContain('Финансовый план');
    // UX-05: the end of the period follows «Запланировано».
    expect([...root.querySelectorAll('[data-card]')].map((element) => element.getAttribute('data-card')).slice(0, 2)).toEqual(['planned', 'end']);
    expect(text(card(root, 'gap'))).toContain('с 27.12.2026');
    expect(text(root)).toContain('Доступные счета');
    expect(root.querySelector('app-plan-trajectory-chart svg[role="img"]')?.getAttribute('aria-label')).toContain('Кассовый разрыв с 27.12.2026');
    expect(root.querySelector('a[href^="/planning/plan"]')).not.toBeNull();
  });

  it('an error shows the error state with retry, not zeros', async () => {
    const fixture = await open();
    planRequests()[0].flush({ title: 'Нет основного кошелька' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('app-error-state')).not.toBeNull();
    expect(root.querySelector('[data-card]')).toBeNull();

    (root.querySelector('app-error-state button') as HTMLButtonElement).click();
    planRequests()[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    expect(root.querySelector('[data-summary="free-now"]')).not.toBeNull();
    expand(fixture);
    expect(root.querySelector('[data-card="planned"]')).not.toBeNull();
  });

  // ------------------------------------------------------------------------------------------------ #142 (ADR-0031)

  const rateKey = `rate:${FIXTURE_EUR}:${FIXTURE_USD}:latest`;
  const issue = (root: HTMLElement) => root.querySelector<HTMLElement>(`[data-issue="${rateKey}"]`);
  const click = (root: HTMLElement, selector: string) => (root.querySelector(selector) as HTMLElement).click();

  /** 350 EUR of the account «Основной» are left out of cash and free at the end: no last rate EUR → USD. */
  function planWithoutRate() {
    const plan = decemberFinancialPlan();
    const reason = { code: 'RateMissing', kind: 'RateMissing' as const, scope: 'Metric' as const, text: 'Счета без курса не учтены', exclusionIds: [1], rateCurrencyId: null, planId: null, entryId: null };
    plan.totals.coverage = plan.totals.coverage.map((entry) =>
      entry.metric === 'CashBalance' || entry.metric === 'FreeBalance' ? { ...entry, status: 'Partial', reasons: [reason.text], details: [reason] } : entry,
    );
    plan.exclusions = [
      {
        id: 1,
        reasonCode: 'RateMissing',
        rate: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, basis: 'Latest', date: null },
        sourceType: 'Account',
        walletId: FIXTURE_WALLET,
        accountId: 'a-1',
        amount: { amount: '350', currencyId: FIXTURE_EUR },
        valuationDate: '2026-12-06',
        reason: 'Нет курса EUR → USD',
        metrics: ['CashBalance', 'FreeBalance'],
      },
    ];
    return plan;
  }

  it('#142: the current month without exclusions shows no warning, no «Неполно» and no card badge', async () => {
    const fixture = await open();
    planRequests()[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[data-issue]')).toBeNull();
    expect(root.querySelector('.notice--warning')).toBeNull();
    expect(root.querySelector('[data-card-note]')).toBeNull();
    expect(text(root).toLowerCase()).not.toContain('неполно');
  });

  it('#142: a missing rate is explained once — the account, its amount, both amounts it affects — with the actions', async () => {
    const fixture = await open();
    planRequests()[0].flush(planWithoutRate());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    // #164: the missing rate and the amount left out are visible while the details are collapsed.
    expect(text(root.querySelector('[data-summary="free-end"]')!)).toContain('не учтено 350 EUR — нет курса EUR → USD');
    expand(fixture);
    expect(root.querySelectorAll('[data-issue]')).toHaveLength(1);
    expect(text(issue(root)!)).toContain('Нет курса EUR → USD');
    expect(text(issue(root)!)).toContain('Затронуто: Деньги на 31.12.2026, Свободно на 31.12.2026');
    expect(text(issue(root)!)).toContain('Счёт «Основной · EUR»350 EUR');
    expect(text(card(root, 'end'))).toContain('Деньги, Свободно: не учтено 350 EUR — нет курса EUR → USD');
    expect(card(root, 'planned').querySelector('[data-card-note]')).toBeNull();
    expect(text(root).toLowerCase()).not.toContain('неполно');
  });

  it('#142: «Обновить курсы» without a result keeps the explanation and the actions and says what happened; the query stays', async () => {
    const fixture = await open('/planning?month=2026-12&period=3&scope=AllWallets');
    const [first] = planRequests();
    first.flush(planWithoutRate());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    click(root, '[data-issue-action="refresh-rates"]');
    fixture.detectChanges();
    expect(issue(root)!.getAttribute('aria-busy')).toBe('true');
    const refresh = httpMock.expectOne(`${environment.apiBaseUrl}/exchange-rates/refresh`);
    expect(refresh.request.method).toBe('POST');
    refresh.flush({ lastSuccessfulUpdate: '2026-12-06T10:00:00Z', rates: [] });
    fixture.detectChanges();

    // The recalculation runs with the same period, currency and wallets.
    const [again] = planRequests();
    expect(again.request.params.toString()).toBe(first.request.params.toString());
    expect(again.request.params.get('scope')).toBe('AllWallets');
    expect(root.querySelector('[data-issue-status]')).toBeNull();
    again.flush(planWithoutRate());
    fixture.detectChanges();

    expect(text(issue(root)!)).toContain('Нет курса EUR → USD');
    expect(text(root.querySelector('[data-issue-status]') as HTMLElement)).toContain('Курсы обновлены, курса EUR → USD в источнике нет');
    expect(issue(root)!.getAttribute('aria-busy')).toBe('false');
    expect(root.querySelector('[data-issue-action="refresh-rates"]')).not.toBeNull();
    expect(root.querySelector('[data-issue-action="enter-rate"]')).not.toBeNull();
    expect(TestBed.inject(Router).url).toBe('/planning?month=2026-12&period=3&scope=AllWallets');
  });

  it('#142: a failed refresh keeps the issue and shows the error; nothing is recalculated', async () => {
    const fixture = await open();
    planRequests()[0].flush(planWithoutRate());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    click(root, '[data-issue-action="refresh-rates"]');
    httpMock.expectOne(`${environment.apiBaseUrl}/exchange-rates/refresh`).flush({ title: 'Источник курсов недоступен' }, { status: 502, statusText: 'Bad Gateway' });
    fixture.detectChanges();
    expect(planRequests()).toHaveLength(0);
    expect(text(root.querySelector('[data-issue-status]') as HTMLElement)).toContain('Источник курсов недоступен');
    expect(root.querySelector('[data-issue-action="refresh-rates"]')).not.toBeNull();
  });

  it('#142: «Указать вручную» saves the rate of exactly this pair (no invented date) and the recalculation removes the fixed reason', async () => {
    const fixture = await open();
    planRequests()[0].flush(planWithoutRate());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    click(root, '[data-issue-action="enter-rate"]');
    fixture.detectChanges();
    const dialog = root.querySelector('[data-manual-rate]') as HTMLElement;
    expect(text(dialog)).toContain('1 EUR =');
    expect(text(dialog)).toContain('Последний известный курс');
    const input = dialog.querySelector('[data-manual-rate-input]') as HTMLInputElement;
    input.value = '1,08';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    click(root, '[data-manual-rate-save] button');
    fixture.detectChanges();

    const save = httpMock.expectOne(`${environment.apiBaseUrl}/exchange-rates/manual`);
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, rate: '1.08', date: null });
    save.flush({ fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, rate: '1.08', date: null, stored: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, rate: '1.08', isManual: true } });
    fixture.detectChanges();
    expect(root.querySelector('[data-manual-rate]')).toBeNull();

    planRequests()[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    expect(root.querySelector('[data-issue]')).toBeNull();
    expect(root.querySelector('[data-card-note]')).toBeNull();
    expect(root.querySelector('[data-issue-status]')).toBeNull();
  });

  it('#142: a refused manual rate stays in the dialog with the server reason; the explanation stays on the page', async () => {
    const fixture = await open();
    planRequests()[0].flush(planWithoutRate());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    click(root, '[data-issue-action="enter-rate"]');
    fixture.detectChanges();
    const input = root.querySelector('[data-manual-rate-input]') as HTMLInputElement;
    input.value = '1.08';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    click(root, '[data-manual-rate-save] button');
    httpMock
      .expectOne(`${environment.apiBaseUrl}/exchange-rates/manual`)
      .flush({ title: 'Курс нельзя сохранить', detail: 'Нет курса ни одной из валют к основной' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(text(root.querySelector('[data-manual-rate-error]') as HTMLElement)).toContain('Нет курса ни одной из валют к основной');
    expect(planRequests()).toHaveLength(0);
    expect(issue(root)).not.toBeNull();
  });

  it('the period is the Обзор own `period` param: one request on entry, the matrix horizon does not change it', async () => {
    const fixture = await open('/planning?month=2026-12&horizon=6&period=3');
    const entry = planRequests();
    expect(entry).toHaveLength(1);
    expect(entry[0].request.params.get('to')).toBe('2027-02-28');
    entry[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    const month = Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('[aria-label="Период"] button')).find((button) => button.textContent?.includes('Месяц'))!;
    month.click();
    await TestBed.inject(Router).navigated;
    await new Promise((resolve) => setTimeout(resolve));
    expect(TestBed.inject(Router).url).not.toContain('period=');
    expect(TestBed.inject(Router).url).toContain('horizon=6');
    const [monthReq] = planRequests();
    expect(monthReq.request.params.get('to')).toBe('2026-12-31');
    monthReq.flush(decemberFinancialPlan());
  });

  it('a matrix horizon in the URL without `period` opens the month', async () => {
    await open('/planning?month=2026-12&horizon=6');
    const requests = planRequests();
    expect(requests).toHaveLength(1);
    expect(requests[0].request.params.get('to')).toBe('2026-12-31');
    requests[0].flush(decemberFinancialPlan());
  });

  it('a chosen period survives leaving the Обзор and coming back (Обзор 3 мес → Календарь → Обзор)', async () => {
    const fixture = await open('/planning?month=2026-12');
    planRequests()[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    const three = Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('[aria-label="Период"] button')).find((button) => button.textContent?.includes('3'))!;
    three.click();
    await TestBed.inject(Router).navigated;
    await new Promise((resolve) => setTimeout(resolve));
    const url = TestBed.inject(Router).url;
    expect(url).toContain('period=3');
    httpMock.match(() => true).forEach((req) => req.flush(decemberFinancialPlan()));
    fixture.destroy();

    const again = await open(url);
    const [req] = planRequests();
    expect(req.request.params.get('to')).toBe('2027-02-28');
    req.flush(decemberFinancialPlan());
    again.detectChanges();
  });

  it('a theme without its own renderer gets the default one', async () => {
    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    const fixture = await open();
    planRequests()[0].flush(decemberFinancialPlan());
    fixture.detectChanges();
    expand(fixture);
    expect(fixture.nativeElement.querySelector('app-planning-overview-view [data-card="planned"]')).not.toBeNull();
  });

  // ------------------------------------------------------------------------------------------------ #164

  it('#164: the summary and the risks while collapsed; the toggle opens the eight groups without a request and keeps them on a theme change', async () => {
    const fixture = await open();
    const plan = decemberFinancialPlan();
    plan.totals.balances.minFree = { amount: { amount: '-1015', currencyId: FIXTURE_USD }, date: '2026-12-20' };
    planRequests()[0].flush(plan);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    expect([...root.querySelectorAll('[data-summary]')].map((element) => element.getAttribute('data-summary'))).toEqual(['free-now', 'net-flow', 'free-end', 'min-free']);
    expect(text(root.querySelector('[data-summary="min-free"]')!)).toContain('-1 015 USD');
    expect(text(root.querySelector('[data-summary="min-free"]')!)).toContain('20.12.2026');
    expect(text(root.querySelector('[data-alert="cash-gap"]')!)).toContain('Кассовый разрывс 27.12.2026 · минимум денег -615 USD');
    expect(root.querySelector('[data-card]')).toBeNull();
    expect(toggle(root).getAttribute('aria-expanded')).toBe('false');
    expect(text(toggle(root))).toContain('Расчёт и исполнение · 8 разделов');
    expect(root.querySelector('app-plan-trajectory-chart')).not.toBeNull();

    expand(fixture);
    expect(toggle(root).getAttribute('aria-expanded')).toBe('true');
    expect(toggle(root).getAttribute('aria-controls')).toBe('overview-details');
    expect(root.querySelectorAll('#overview-details [data-card]')).toHaveLength(8);
    expect(planRequests()).toHaveLength(0);

    TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelectorAll('[data-card]')).toHaveLength(8);
    expect(toggle(root).getAttribute('aria-expanded')).toBe('true');
    expect(planRequests()).toHaveLength(0);

    expand(fixture);
    expect(root.querySelector('[data-card]')).toBeNull();
    expect(planRequests()).toHaveLength(0);
  });
});

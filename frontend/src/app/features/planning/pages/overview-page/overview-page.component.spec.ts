import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { ThemeService } from '../../../../core/theme/theme.service';
import { TEST_DUSK_ID, provideTestThemes } from '../../../../core/theme/theme.testing';
import { FIXTURE_EUR, FIXTURE_USD, FIXTURE_WALLET, decemberFinancialPlan } from '../../../../data-access/reporting/financial-plan.testing';
import { PlanningOverviewComponent } from './overview-page.component';

const planUrl = `${environment.apiBaseUrl}/reporting/financial-plan`;
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('PlanningOverviewComponent (slot planning.overview)', () => {
  let httpMock: HttpTestingController;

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

  it('asks for the month and shows the server totals: 4000 / 1815 / +2185, cash gap 27.12', async () => {
    const fixture = await open();
    const [req] = planRequests();
    expect(req.request.params.get('from')).toBe('2026-12-01');
    expect(req.request.params.get('to')).toBe('2026-12-31');
    expect(fixture.nativeElement.querySelector('app-loading-state')).not.toBeNull();

    req.flush(decemberFinancialPlan());
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(text(card(root, 'planned'))).toContain('4 000 USD');
    expect(text(card(root, 'planned'))).toContain('1 815 USD');
    expect(text(card(root, 'planned'))).toContain('+2 185 USD');
    expect(root.querySelector('h1')?.textContent).toContain('Финансовый план');
    // UX-05: the end of the period follows «Запланировано».
    expect([...root.querySelectorAll('[data-card]')].map((element) => element.getAttribute('data-card')).slice(0, 2)).toEqual(['planned', 'end']);
    expect(text(card(root, 'gap'))).toContain('с 27.12.2026');
    expect(text(root)).toContain('Кошельки «в общей сумме»');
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
    expect(root.querySelector('[data-card="planned"]')).not.toBeNull();
  });

  it('Partial coverage and exclusions are short warnings with the source amount', async () => {
    const fixture = await open();
    const plan = decemberFinancialPlan();
    plan.totals.coverage = plan.totals.coverage.map((entry) => (entry.metric === 'Forecast' ? { ...entry, status: 'Partial', reasons: [] } : entry));
    plan.exclusions = [
      {
        sourceType: 'PlannedOccurrence',
        plannedTransactionId: 'p-x',
        occurrenceDate: '2026-12-02',
        amount: { amount: '800', currencyId: 'c-xxx', currencyCode: 'XXX' },
        valuationDate: null,
        reason: 'Нет курса',
        metrics: ['Forecast'],
      },
    ];
    planRequests()[0].flush(plan);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const notice = root.querySelector('.notice--warning')!;
    expect(text(notice as HTMLElement)).toContain('Прогноз: неполно');
    expect(text(notice as HTMLElement)).toContain('800 XXX · нет курса');
    expect(text(card(root, 'expected'))).toContain('неполно');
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
    expect(fixture.nativeElement.querySelector('app-planning-overview-view [data-card="planned"]')).not.toBeNull();
  });
});

import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { DailyFinance } from '../../../../data-access/reporting/daily-finance.models';
import { DashboardFacade } from '../../dashboard.facade';
import { dailyFinanceFixture } from '../../dashboard.testing';
import { FinancialSummaryComponent } from './financial-summary.component';

const api = environment.apiBaseUrl;
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const currencies = [
  { id: 'c-usd', code: 'USD', name: 'US Dollar' },
  { id: 'c-eur', code: 'EUR', name: 'Euro' },
  { id: 'c-rsd', code: 'RSD', name: 'Dinar' },
  { id: 'c-rub', code: 'RUB', name: 'Ruble' },
];
const complete = { status: 'Complete' as const, reasons: [] as string[] };

/** The report as the server returns it (Money without a code): free, total, cash, reserved in one currency. */
function report(currencyId: string, values: { free: string; total: string; cash: string; reserved: string }, overrides: Partial<DailyFinance> = {}): DailyFinance {
  const m = (amount: string) => ({ amount, currencyId });
  const base = dailyFinanceFixture();
  return {
    ...base,
    currencyId,
    balances: {
      total: m(values.total),
      totalCoverage: complete,
      cash: m(values.cash),
      reserved: m(values.reserved),
      free: m(values.free),
      deficit: m('0'),
      freeCoverage: complete,
    },
    dailyLimit: { ...base.dailyLimit, amount: m('80') },
    conversion: { reportCurrencyId: 'c-usd', status: currencyId === 'c-usd' ? 'Native' : 'Converted', reasons: [] },
    ...overrides,
  };
}

const usdReport = report('c-usd', { free: '1600.00', total: '1750.00', cash: '1700.00', reserved: '100.00' });
const eurReport = report('c-eur', { free: '1280.00', total: '1400.00', cash: '1360.00', reserved: '80.00' });
const rsdReport = report('c-rsd', { free: '160000.00', total: '175000.00', cash: '170000.00', reserved: '10000.00' });

describe('FinancialSummaryComponent — the USD | EUR | RSD switch (#138)', () => {
  let httpMock: HttpTestingController;
  let fixture: ComponentFixture<FinancialSummaryComponent>;
  let facade: DashboardFacade;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [FinancialSummaryComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), DashboardFacade],
    });
    httpMock = TestBed.inject(HttpTestingController);
    facade = TestBed.inject(DashboardFacade);
  });

  afterEach(() => httpMock.verify());

  const text = () => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  const compact = () => text().replace(/\s/g, '');
  const buttons = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('.segmented-choice__item'));
  const pressed = () => buttons().filter((button) => button.getAttribute('aria-pressed') === 'true').map((button) => button.textContent?.trim());
  const click = (code: string) => {
    buttons().find((button) => button.textContent?.trim().startsWith(code))!.click();
    fixture.detectChanges();
  };
  const reportRequest = () => httpMock.expectOne((request) => request.url === `${api}/reporting/daily-finance` && !request.params.has('currencyId'));
  const cardRequest = (currencyId: string): TestRequest =>
    httpMock.expectOne((request) => request.url === `${api}/reporting/daily-finance` && request.params.get('currencyId') === currencyId);
  const noCardRequest = () => httpMock.expectNone((request) => request.url === `${api}/reporting/daily-finance` && request.params.has('currencyId'));

  function open(daily: DailyFinance = usdReport, activeCurrencies = currencies): void {
    fixture = TestBed.createComponent(FinancialSummaryComponent);
    facade.loadAll();
    reportRequest().flush(daily);
    httpMock.expectOne(`${api}/wallets?limit=100`).flush(page([]));
    httpMock.expectOne(`${api}/currencies?limit=100`).flush(page(activeCurrencies));
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
  }

  it('shows three adjacent options in the order USD | EUR | RSD, the report currency active, without another request', () => {
    open();

    expect(buttons().map((button) => button.textContent?.trim())).toEqual(['USD', 'EUR', 'RSD']);
    expect(pressed()).toEqual(['USD']);
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="group"]')?.getAttribute('aria-label')).toBe('Валюта карточки');
    expect(compact()).toContain('1600.00USD');
    noCardRequest();
  });

  it('by default selects the report currency when it is in the list (RSD) and USD otherwise (RUB)', () => {
    open(report('c-rsd', { free: '1', total: '1', cash: '1', reserved: '0' }, { conversion: { reportCurrencyId: 'c-rsd', status: 'Native', reasons: [] } }));
    expect(pressed()).toEqual(['RSD']);
    noCardRequest();
  });

  it('a report currency outside the list (RUB) starts in USD: the card reads its own report in USD', () => {
    open(report('c-rub', { free: '100000', total: '100000', cash: '100000', reserved: '0' }, { conversion: { reportCurrencyId: 'c-rub', status: 'Native', reasons: [] } }));
    expect(pressed()).toEqual(['USD']);
    expect(text()).not.toContain('RUB');
    cardRequest('c-usd').flush(report('c-usd', { free: '1000.00', total: '1000.00', cash: '1000.00', reserved: '0' }, {
      conversion: { reportCurrencyId: 'c-rub', status: 'Converted', reasons: [] },
    }));
    fixture.detectChanges();
    expect(compact()).toContain('1000.00USD');
  });

  it('USD → EUR → RSD → USD: every amount comes from the server in that currency, USD again is the report itself, the daily limit is untouched', () => {
    open();

    click('EUR');
    expect(pressed()).toEqual(['EUR']);
    // No old numbers with the new code while the EUR report is read.
    expect(compact()).not.toContain('1600.00');
    expect(text()).toContain('Загрузка сводки');
    cardRequest('c-eur').flush(eurReport);
    fixture.detectChanges();
    expect(compact()).toContain('1280.00EUR');
    expect(compact()).toContain('1400.00EUR'); // total
    expect(compact()).toContain('80.00EUR'); // reserved, legend
    // Every amount of the card is in EUR (the switch itself still names USD).
    expect((fixture.nativeElement as HTMLElement).querySelector('.hero')?.textContent).not.toContain('USD');

    click('RSD');
    cardRequest('c-rsd').flush(rsdReport);
    fixture.detectChanges();
    expect(compact()).toContain('160000.00RSD');

    click('USD');
    noCardRequest();
    expect(compact()).toContain('1600.00USD');
    expect(compact()).toContain('1750.00USD');

    // The page's report (the daily limit and the other blocks) was never replaced by the card's numbers.
    expect(facade.daily.value().data).toBe(usdReport);
    expect(facade.daily.value().data?.dailyLimit.amount).toEqual({ amount: '80', currencyId: 'c-usd' });
  });

  it('fast clicks: the last choice wins and a late answer of an older one is never shown', () => {
    open();

    click('EUR');
    const eur = cardRequest('c-eur');
    click('RSD');
    expect(eur.cancelled).toBe(true);
    cardRequest('c-rsd').flush(rsdReport);
    fixture.detectChanges();
    expect(pressed()).toEqual(['RSD']);
    expect(compact()).toContain('160000.00RSD');
    expect(compact()).not.toContain('1280');
  });

  it('a currency without a rate is unavailable with the reason and no numbers', () => {
    open();

    click('EUR');
    cardRequest('c-eur').flush({ ...eurReport, conversion: { reportCurrencyId: 'c-usd', status: 'RateMissing', reasons: ['Нет курса USD → EUR'] } });
    fixture.detectChanges();

    expect(text()).toContain('EUR недоступна: Нет курса USD → EUR');
    expect(compact()).not.toContain('1280');
    expect(compact()).not.toContain('1600');
    const eurButton = buttons().find((button) => button.textContent?.trim().startsWith('EUR'))!;
    expect(eurButton.getAttribute('aria-pressed')).toBe('true');
    expect(eurButton.getAttribute('title')).toBe('Нет курса USD → EUR');
    expect(eurButton.classList).toContain('segmented-choice__item--unavailable');
  });

  it('a currency the user has not added to the active ones is unavailable without a request; the report currency still works', () => {
    // Rates are loaded for the active currencies only (ADR-0004): a user with USD wallets alone has neither EUR nor RSD.
    open(usdReport, [currencies[0]]);

    expect(pressed()).toEqual(['USD']);
    expect(compact()).toContain('1600.00USD');
    const option = (code: string) => buttons().find((button) => button.textContent?.trim().startsWith(code))!;
    expect(option('EUR').getAttribute('title')).toBe('не добавлена в активные валюты');
    expect(option('RSD').classList).toContain('segmented-choice__item--unavailable');
    expect(option('USD').classList).not.toContain('segmented-choice__item--unavailable');

    click('EUR');
    TestBed.tick();
    fixture.detectChanges();

    noCardRequest();
    expect(option('EUR').getAttribute('aria-pressed')).toBe('true');
    expect(text()).toContain('EUR недоступна: не добавлена в активные валюты');
    expect(compact()).not.toContain('1600');

    click('USD');
    TestBed.tick();
    fixture.detectChanges();
    expect(compact()).toContain('1600.00USD');
    expect(text()).not.toContain('EUR недоступна');
    noCardRequest();
  });

  it('keeps the partial-sum warnings and the rate date of the converted answer; a negative free balance stays negative', () => {
    open();

    click('EUR');
    cardRequest('c-eur').flush({
      ...eurReport,
      balances: { ...eurReport.balances, free: { amount: '-220.00', currencyId: 'c-eur' }, freeCoverage: { status: 'Partial', reasons: ['Счета без курса не учтены'] } },
      ratesAsOfDate: '2026-12-11',
    });
    fixture.detectChanges();

    expect(text()).toContain('Сумма неполная');
    expect(text()).toContain('Свободно — Счета без курса не учтены');
    expect(text()).toContain('Курсы на 11 дек');
    expect((fixture.nativeElement as HTMLElement).querySelector('.hero__amount')?.classList).toContain('amount--negative');
  });

  it('after a write the report and then the card in the selected currency are read again', () => {
    open();
    click('EUR');
    cardRequest('c-eur').flush(eurReport);
    fixture.detectChanges();

    facade.refreshAfterWrite();
    reportRequest().flush(report('c-usd', { free: '1500.00', total: '1650.00', cash: '1600.00', reserved: '100.00' }));
    httpMock.expectOne(`${api}/wallets?limit=100`).flush(page([]));
    TestBed.tick();
    fixture.detectChanges();
    // The EUR numbers stay (marked as updating) until the new EUR answer, never USD numbers with EUR.
    expect(compact()).toContain('1280.00EUR');
    cardRequest('c-eur').flush(report('c-eur', { free: '1200.00', total: '1320.00', cash: '1280.00', reserved: '80.00' }));
    fixture.detectChanges();
    expect(compact()).toContain('1200.00EUR');
    expect(pressed()).toEqual(['EUR']);
  });

  it('a failed card request shows the error with a retry that reads the card again', () => {
    open();
    click('EUR');
    cardRequest('c-eur').flush({ detail: 'Сбой' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(text()).toContain('Сбой');

    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('app-error-state button')!.click();
    cardRequest('c-eur').flush(eurReport);
    fixture.detectChanges();
    expect(compact()).toContain('1280.00EUR');
  });
  it('a failed refresh of the page report is shown on the converted card with a retry, not as an endless update', () => {
    open();
    click('EUR');
    cardRequest('c-eur').flush(eurReport);
    fixture.detectChanges();

    facade.refreshAfterWrite();
    reportRequest().flush({ detail: 'Сбой отчёта' }, { status: 500, statusText: 'Server Error' });
    httpMock.expectOne(`${api}/wallets?limit=100`).flush(page([]));
    TestBed.tick();
    fixture.detectChanges();
    noCardRequest();
    expect(text()).toContain('обновить не удалось');
    expect(compact()).toContain('1280.00EUR');

    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.stale__retry')!.click();
    reportRequest().flush(usdReport);
    TestBed.tick();
    fixture.detectChanges();
    httpMock.match((request) => request.url === `${api}/reporting/daily-finance` && request.params.get('currencyId') === 'c-eur').forEach((request) => request.flush(eurReport));
    fixture.detectChanges();
    expect(text()).not.toContain('обновить не удалось');
    expect(compact()).toContain('1280.00EUR');
  });
});

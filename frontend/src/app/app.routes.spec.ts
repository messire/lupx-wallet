import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { of, throwError } from 'rxjs';
import { routes } from './app.routes';
import { ProdCopyApiService } from './data-access/maintenance/prod-copy-api.service';
import { BusinessDateService } from './data-access/settings/business-date.service';
import { provideSettingsApiStub } from './data-access/settings/business-date.testing';
import { SettingsApiService } from './data-access/settings/settings-api.service';
import { setBusinessTimeZone } from '@shared/ui/date-input/calendar-date';

/** Old v0.4 paths keep working (docs/design/v2/07, acceptance A02): redirect + query params preserved. */
describe('app routes — v0.4 compatibility', () => {
  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'test-token');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting(), provideSettingsApiStub()],
    });
  });

  const cases: [string, string][] = [
    ['/', '/dashboard'],
    ['/transfers', '/operations/transfers'],
    ['/budgets', '/planning/budgets'],
    ['/debts', '/funds'],
    ['/debts?debtId=d-1', '/funds?fundId=d-1&from=debt'],
    ['/obligations/debts', '/funds'],
    ['/obligations/debts?debtId=d-1', '/funds?fundId=d-1&from=debt'],
    ['/loans', '/obligations/loans'],
    ['/obligations', '/obligations/loans'],
    ['/obligations/creditors', '/obligations/creditors'],
    ['/free-funds', '/dashboard/liquidity'],
    ['/balance-history', '/analytics/balance'],
    ['/reporting', '/analytics/total'],
    ['/exchange-rates', '/settings/exchange-rates'],
    ['/reference-data', '/settings/reference-data'],
    ['/settings', '/settings/appearance'],
    ['/settings/time-zone', '/settings/time-zone'],
    ['/audit?entityType=Wallet&entityId=42', '/settings/audit?entityType=Wallet&entityId=42'],
    ['/wallets', '/wallets'],
    ['/operations?create=none', '/operations?create=none'],
    ['/funds', '/funds'],
  ];

  for (const [from, to] of cases) {
    it(`${from} → ${to}`, async () => {
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(from);
      expect(TestBed.inject(Router).url).toBe(to);
    });
  }

  it('sends an anonymous user to /login', async () => {
    localStorage.clear();
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/dashboard');
    expect(TestBed.inject(Router).url).toBe('/login');
  });
});

/**
 * «Планирование» as one workspace — every row of the route table of ADR-0017 §11. Redirects keep (or convert) the
 * query params and replace the old URL in the history (the router never commits the old path).
 */
describe('app routes — «Планирование» (ADR-0017 §11)', () => {
  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'test-token');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting(), provideSettingsApiStub()],
    });
  });

  const cases: [string, string, string][] = [
    // Row 1: /planning is the Обзор now; the calendar moved to /planning/calendar; shared params stay.
    ['Обзор — вход в «Планирование»', '/planning', '/planning'],
    ['Обзор с общими параметрами', '/planning?month=2026-12&currencyId=c-1&scope=Wallets&walletIds=w-1&walletIds=w-2', '/planning?month=2026-12&currencyId=c-1&scope=Wallets&walletIds=w-1&walletIds=w-2'],
    ['Календарь', '/planning/calendar?month=2026-12&scope=AllWallets', '/planning/calendar?month=2026-12&scope=AllWallets'],
    ['Финансовый план', '/planning/plan?month=2026-12&horizon=6', '/planning/plan?month=2026-12&horizon=6'],
    ['Планы', '/planning/plans', '/planning/plans'],
    ['Планы расходов (#67)', '/planning/spending', '/planning/spending'],
    ['план расходов (#67)', '/planning/spending/sp-1', '/planning/spending/sp-1'],
    // Row 2: /planning?planId=X → /planning/plans?planId=X, other params too.
    ['план по ссылке', '/planning?planId=p-1', '/planning/plans?planId=p-1'],
    ['план по ссылке с общими параметрами', '/planning?planId=p-1&month=2026-12', '/planning/plans?planId=p-1&month=2026-12'],
    // Rows 3–4: budgets.
    ['Бюджеты', '/planning/budgets?month=2026-12', '/planning/budgets?month=2026-12'],
    ['старые Бюджеты', '/budgets?month=2026-12', '/planning/budgets?month=2026-12'],
    // Rows 5–6: the forecast left «Аналитика»: months → the Обзор `period` (3, 6, 12; 1 — the month), the rest kept.
    ['прогноз на 6 месяцев', '/analytics/forecast?months=6', '/planning?period=6'],
    ['прогноз: прочие параметры сохраняются', '/analytics/forecast?months=12&currencyId=c-1', '/planning?currencyId=c-1&period=12'],
    ['прогноз: недопустимый горизонт отбрасывается', '/analytics/forecast?months=5&currencyId=c-1', '/planning?currencyId=c-1'],
    ['прогноз на 1 месяц — Обзор месяца', '/analytics/forecast?months=1', '/planning'],
    ['прогноз без параметров', '/analytics/forecast', '/planning'],
    // Row 7: v0.4 /forecast through the same chain.
    ['v0.4 прогноз', '/forecast', '/planning'],
    ['v0.4 прогноз с горизонтом', '/forecast?months=3', '/planning?period=3'],
    // Row 8: /analytics leads to «История баланса».
    ['Аналитика', '/analytics', '/analytics/balance'],
    // Rows 9–10: unchanged.
    ['кредит по ссылке', '/obligations/loans?loanId=l-1&action=pay', '/obligations/loans?loanId=l-1&action=pay'],
    ['главная', '/dashboard', '/dashboard'],
    ['свободные средства', '/dashboard/liquidity', '/dashboard/liquidity'],
  ];

  for (const [name, from, to] of cases) {
    it(`${name}: ${from} → ${to}`, async () => {
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(from);
      expect(TestBed.inject(Router).url).toBe(to);
    });
  }

  it('«Календарь» and «Планы» share one page instance (filters and loaded data survive the switch)', async () => {
    const harness = await RouterTestingHarness.create();
    const calendar = await harness.navigateByUrl('/planning/calendar');
    const plans = await harness.navigateByUrl('/planning/plans');
    expect(calendar).toBeTruthy();
    expect(plans).toBe(calendar);
  });
});

/** «Настройки → Стенд» only where the backend offers /maintenance/prod-copy (staging, ADR-0016). */
describe('app routes — «Стенд»', () => {
  function setUp(available: boolean): void {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'test-token');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideSettingsApiStub(),
        { provide: ProdCopyApiService, useValue: { isAvailable: () => of(available) } },
      ],
    });
  }

  it('opens on the staging stand', async () => {
    setUp(true);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/stand');
    expect(TestBed.inject(Router).url).toBe('/settings/stand');
  });

  it('leads to «Оформление» where the route is absent (production)', async () => {
    setUp(false);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/stand');
    expect(TestBed.inject(Router).url).toBe('/settings/appearance');
  });
});

/** «Планы расходов» is its own tab of «Планирование» (#67, ADR-0019 §11), with the list and the detail of a plan. */
describe('app routes — «Планы расходов»', () => {
  const planning = routes.flatMap((route) => route.children ?? []).find((route) => route.path === 'planning')!;

  it('is a tab of «Планирование» between «Планы» and «Бюджеты»', () => {
    const tabs = (planning.data?.['tabs'] as { path: string; label: string }[]).map((tab) => tab.label);
    expect(tabs.slice(tabs.indexOf('Планы'), tabs.indexOf('Бюджеты') + 1)).toEqual(['Планы', 'Планы расходов', 'Бюджеты']);
  });

  it('routes the list and the detail', () => {
    const paths = (planning.children ?? []).map((route) => route.path);
    expect(paths).toContain('spending');
    expect(paths).toContain('spending/:id');
  });
});

/** The business date (ADR-0020 §1): the settings are loaded before the first authenticated page; «Часовой пояс» tab. */
describe('app routes — business date and «Часовой пояс»', () => {
  function setUp(settingsApi: Partial<SettingsApiService>): void {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'test-token');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting(), { provide: SettingsApiService, useValue: settingsApi }],
    });
  }

  afterEach(() => setBusinessTimeZone('UTC'));

  it('«Часовой пояс» is its own settings tab right after «Оформление»', () => {
    const settings = routes.flatMap((route) => route.children ?? []).find((route) => route.path === 'settings')!;
    const tabs = settings.data?.['tabs'] as { path: string; label: string }[];
    expect(tabs.slice(0, 2)).toEqual([
      { path: 'appearance', label: 'Оформление' },
      { path: 'time-zone', label: 'Часовой пояс' },
    ]);
  });

  it('loads the user zone before the page is created', async () => {
    setUp({ getSettings: () => of({ timeZoneId: 'Europe/Belgrade', timeZoneIsDefault: false, businessDate: '2026-12-13', updatedAt: '' }) });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/appearance');
    expect(TestBed.inject(BusinessDateService).timeZoneId()).toBe('Europe/Belgrade');
  });

  it('a failed settings request does not block the app: the business date stays UTC', async () => {
    setUp({ getSettings: () => throwError(() => new Error('offline')) });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/appearance');
    expect(TestBed.inject(Router).url).toBe('/settings/appearance');
    expect(TestBed.inject(BusinessDateService).timeZoneId()).toBe('UTC');
  });
});

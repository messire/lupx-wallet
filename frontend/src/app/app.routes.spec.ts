import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { of } from 'rxjs';
import { routes } from './app.routes';
import { ProdCopyApiService } from './data-access/maintenance/prod-copy-api.service';

/** Old v0.4 paths keep working (docs/design/v2/07, acceptance A02): redirect + query params preserved. */
describe('app routes — v0.4 compatibility', () => {
  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('lupexwallet.auth.token', 'test-token');
    localStorage.setItem('lupexwallet.auth.expiresAt', new Date(Date.now() + 3_600_000).toISOString());
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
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
    ['/forecast', '/analytics/forecast'],
    ['/balance-history', '/analytics/balance'],
    ['/reporting', '/analytics/total'],
    ['/exchange-rates', '/settings/exchange-rates'],
    ['/reference-data', '/settings/reference-data'],
    ['/settings', '/settings/appearance'],
    ['/audit?entityType=Wallet&entityId=42', '/settings/audit?entityType=Wallet&entityId=42'],
    ['/wallets', '/wallets'],
    ['/operations?create=none', '/operations?create=none'],
    ['/planning', '/planning'],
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

import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it } from 'vitest';
import { ProdCopyApiService } from '../../data-access/maintenance/prod-copy-api.service';
import { SectionLayoutComponent, SectionTab } from './section-layout.component';

@Component({ standalone: true, template: 'page' })
class StubPageComponent {}

const TABS: SectionTab[] = [
  { path: '', label: 'Операции' },
  { path: 'transfers', label: 'Переводы' },
];

describe('SectionLayoutComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          {
            path: 'operations',
            component: SectionLayoutComponent,
            data: { title: 'Операции', tabs: TABS },
            children: [
              { path: '', component: StubPageComponent },
              { path: 'transfers', component: StubPageComponent },
            ],
          },
        ]),
      ],
    });
  });

  function activeTabs(harness: RouterTestingHarness): string[] {
    const links = Array.from(harness.routeNativeElement!.querySelectorAll<HTMLAnchorElement>('.section-tabs__tab'));
    return links.filter((a) => a.getAttribute('aria-current') === 'page').map((a) => a.textContent!.trim());
  }

  it('marks the default tab as current', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/operations');
    expect(activeTabs(harness)).toEqual(['Операции']);
  });

  it('keeps the default tab current when the URL has query params (applied filters, deep links)', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/operations?walletId=x&dateFrom=2026-11-01');
    expect(activeTabs(harness)).toEqual(['Операции']);
  });

  it('marks a nested tab as current with query params and not the default tab', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/operations/transfers?walletId=x');
    expect(activeTabs(harness)).toEqual(['Переводы']);
  });
});

describe('SectionLayoutComponent — shared query params (ADR-0017 §11)', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          {
            path: 'planning',
            component: SectionLayoutComponent,
            data: { title: 'Планирование', tabs: [{ path: '', label: 'Обзор' }, { path: 'calendar', label: 'Календарь' }], sharedQueryParams: ['month', 'walletIds'] },
            children: [
              { path: '', component: StubPageComponent },
              { path: 'calendar', component: StubPageComponent },
            ],
          },
        ]),
      ],
    });
  });

  it('tab links carry the shared params (repeated ones too) and drop the others', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/planning?month=2026-12&walletIds=a&walletIds=b&planId=p-1');
    const hrefs = Array.from(harness.routeNativeElement!.querySelectorAll<HTMLAnchorElement>('.section-tabs__tab')).map((a) =>
      a.getAttribute('href'),
    );
    expect(hrefs).toEqual(['/planning?month=2026-12&walletIds=a&walletIds=b', '/planning/calendar?month=2026-12&walletIds=a&walletIds=b']);
  });
});

describe('SectionLayoutComponent — tab only on the staging stand (ADR-0016)', () => {
  const SETTINGS: SectionTab[] = [
    { path: 'appearance', label: 'Оформление' },
    { path: 'audit', label: 'Аудит' },
    { path: 'stand', label: 'Стенд', requires: 'prodCopy' },
  ];

  function setUp(available: boolean): void {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        { provide: ProdCopyApiService, useValue: { isAvailable: () => of(available) } },
        provideRouter([
          {
            path: 'settings',
            component: SectionLayoutComponent,
            data: { title: 'Настройки', tabs: SETTINGS },
            children: [
              { path: 'appearance', component: StubPageComponent },
              { path: 'audit', component: StubPageComponent },
              { path: 'stand', component: StubPageComponent },
            ],
          },
        ]),
      ],
    });
  }

  async function labels(): Promise<string[]> {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/appearance');
    return Array.from(harness.routeNativeElement!.querySelectorAll('.section-tabs__tab')).map((a) => a.textContent!.trim());
  }

  it('hides «Стенд» where the backend has no prod-copy route (production)', async () => {
    setUp(false);
    expect(await labels()).toEqual(['Оформление', 'Аудит']);
  });

  it('shows «Стенд» on the staging stand', async () => {
    setUp(true);
    expect(await labels()).toEqual(['Оформление', 'Аудит', 'Стенд']);
  });
});

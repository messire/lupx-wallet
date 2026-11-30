import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { beforeEach, describe, expect, it } from 'vitest';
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

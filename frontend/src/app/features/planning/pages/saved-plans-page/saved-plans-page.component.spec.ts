import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlansPageComponent } from './saved-plans-page.component';

const api = environment.apiBaseUrl;

describe('SavedPlansPageComponent — create (#116)', () => {
  let fixture: ComponentFixture<SavedPlansPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let navigate: { mock: { calls: unknown[][] } };

  beforeEach(() => {
    restoreDialog = stubNativeDialog();
    TestBed.configureTestingModule({
      imports: [SavedPlansPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: '**', children: [] }])],
    });
    httpMock = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(SavedPlansPageComponent);
    fixture.detectChanges();
    httpMock.expectOne((request) => request.url === `${api}/currencies`).flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: { nextCursor: null, hasMore: false } });
    httpMock.expectOne(`${api}/financial-plans`).flush([]);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
    httpMock.verify();
  });

  function fill(): void {
    const page = fixture.componentInstance;
    page.openCreate();
    page.form.setValue({ name: 'План 2027', fromMonth: '2027-01', toMonth: '2027-12', currencyId: 'c-usd', scope: 'SpendableIncluded' });
    page.create();
  }

  it('opens a created (empty) plan in the editor', () => {
    fill();
    httpMock.expectOne((request) => request.url === `${api}/financial-plans` && request.method === 'POST').flush(savedPlanFixture({ id: 'fp-new', isEmpty: true }));
    expect(navigate.mock.calls).toEqual([[['/planning/saved', 'fp-new'], { queryParams: { tab: 'editor' } }]]);
  });

  it('a 409 overlap names the conflicting plan and its months with a link to it; the form stays open', () => {
    fill();
    httpMock.expectOne((request) => request.url === `${api}/financial-plans` && request.method === 'POST').flush(
      {
        type: 'https://lupexwallet/errors/financial-plan-period-overlap',
        title: 'Пересечение периодов',
        detail: 'Период пересекается с другим планом',
        conflicts: [{ planId: 'fp-old', name: 'Год', from: '2026-12-01', to: '2027-11-30', months: ['2027-01', '2027-02', '2027-11'] }],
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const overlap = element.querySelector('[data-overlap]');
    expect(overlap?.textContent).toContain('«Год»');
    expect(overlap?.textContent).toContain('январь 2027');
    expect(overlap?.textContent).toContain('ноябрь 2027');
    expect(element.querySelector('[data-overlap-open]')?.getAttribute('href')).toBe('/planning/saved/fp-old');
    expect(fixture.componentInstance.createOpen()).toBe(true);
    expect(navigate.mock.calls).toEqual([]);
  });
});

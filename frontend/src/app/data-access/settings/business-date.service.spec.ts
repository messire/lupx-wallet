import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { getBusinessTimeZone, setBusinessTimeZone, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { BusinessDateService } from './business-date.service';
import { UserSettings } from './settings-api.models';

const url = `${environment.apiBaseUrl}/settings`;
const settings = (timeZoneId: string, timeZoneIsDefault = false): UserSettings => ({
  timeZoneId,
  timeZoneIsDefault,
  businessDate: '2026-12-12',
  updatedAt: '2026-12-12T10:00:00Z',
});

describe('BusinessDateService (ADR-0020 §1)', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    TestBed.resetTestingModule();
    vi.useRealTimers();
    setBusinessTimeZone('UTC');
  });

  it('is UTC (the server default) until the settings are loaded', () => {
    vi.setSystemTime(new Date('2026-12-12T23:30:00Z'));
    const service = TestBed.inject(BusinessDateService);
    expect(service.timeZoneId()).toBe('UTC');
    expect(service.timeZoneIsDefault()).toBe(true);
    expect(service.today()).toBe('2026-12-12');
  });

  it('loads the settings once and applies the zone to today() and to the plain helper', () => {
    vi.setSystemTime(new Date('2026-12-12T23:30:00Z'));
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    service.load().subscribe();
    http.expectOne(url).flush(settings('Europe/Belgrade'));
    service.load().subscribe();
    http.expectNone(url);

    expect(service.timeZoneId()).toBe('Europe/Belgrade');
    expect(service.timeZoneIsDefault()).toBe(false);
    expect(service.today()).toBe('2026-12-13');
    expect(getBusinessTimeZone()).toBe('Europe/Belgrade');
    expect(todayIsoDate()).toBe('2026-12-13');
  });

  it('keeps the default flag of the migration (UTC, not chosen)', () => {
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('UTC', true));
    expect(service.timeZoneId()).toBe('UTC');
    expect(service.timeZoneIsDefault()).toBe(true);
  });

  it('a zone change (PATCH) propagates to today() and the helper at once', () => {
    vi.setSystemTime(new Date('2026-12-12T20:30:00Z'));
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('UTC', true));
    expect(service.today()).toBe('2026-12-12');

    service.updateTimeZone('Asia/Tokyo').subscribe();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ timeZoneId: 'Asia/Tokyo' });
    request.flush(settings('Asia/Tokyo'));

    expect(service.today()).toBe('2026-12-13');
    expect(todayIsoDate()).toBe('2026-12-13');
  });

  it('a rejected zone (400) changes nothing', () => {
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('Europe/Belgrade'));
    let failed = false;
    service.updateTimeZone('Mars/Olympus').subscribe({ error: () => (failed = true) });
    http.expectOne(url).flush({ title: 'Неизвестный часовой пояс' }, { status: 400, statusText: 'Bad Request' });
    expect(failed).toBe(true);
    expect(service.timeZoneId()).toBe('Europe/Belgrade');
  });

  it('rolls over at midnight of the zone while the page stays open', () => {
    vi.setSystemTime(new Date('2026-12-12T22:58:00Z'));
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('Europe/Belgrade'));
    expect(service.today()).toBe('2026-12-12');

    vi.advanceTimersByTime(60_000);
    expect(service.today()).toBe('2026-12-12');
    vi.advanceTimersByTime(60_000 + 10);
    expect(service.today()).toBe('2026-12-13');
  });

  it('rolls over on the DST night too (Belgrade, 2026-10-25: midnight is 22:00Z)', () => {
    vi.setSystemTime(new Date('2026-10-24T21:30:00Z'));
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('Europe/Belgrade'));
    expect(service.today()).toBe('2026-10-24');
    vi.advanceTimersByTime(30 * 60_000 + 10);
    expect(service.today()).toBe('2026-10-25');
  });

  it('re-checks the day when the tab becomes visible (a device asleep over midnight)', () => {
    vi.setSystemTime(new Date('2026-12-12T12:00:00Z'));
    const service = TestBed.inject(BusinessDateService);
    expect(service.today()).toBe('2026-12-12');
    vi.setSystemTime(new Date('2026-12-13T08:00:00Z'));
    document.dispatchEvent(new Event('visibilitychange'));
    expect(service.today()).toBe('2026-12-13');
  });
  it('re-reads the settings when the tab becomes visible: a zone changed in another tab is picked up', () => {
    vi.setSystemTime(new Date('2026-12-13T00:30:00Z'));
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('UTC'));
    expect(service.today()).toBe('2026-12-13');

    document.dispatchEvent(new Event('visibilitychange'));
    document.dispatchEvent(new Event('visibilitychange'));
    http.expectOne(url).flush(settings('America/New_York'));

    expect(service.timeZoneId()).toBe('America/New_York');
    expect(service.today()).toBe('2026-12-12');
    expect(todayIsoDate()).toBe('2026-12-12');
  });

  it('a failed re-read keeps the loaded zone', () => {
    const service = TestBed.inject(BusinessDateService);
    service.load().subscribe();
    http.expectOne(url).flush(settings('Europe/Belgrade'));
    document.dispatchEvent(new Event('visibilitychange'));
    http.expectOne(url).flush(null, { status: 500, statusText: 'Server Error' });
    expect(service.timeZoneId()).toBe('Europe/Belgrade');
  });
});

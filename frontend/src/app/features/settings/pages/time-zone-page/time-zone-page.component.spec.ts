import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { UserSettings } from '../../../../data-access/settings/settings-api.models';
import { useTimeZone } from '@shared/testing/time-zone.testing';
import { setBusinessTimeZone, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { TimeZonePageComponent } from './time-zone-page.component';

const url = `${environment.apiBaseUrl}/settings`;
const settings = (timeZoneId: string, timeZoneIsDefault = false): UserSettings => ({
  timeZoneId,
  timeZoneIsDefault,
  businessDate: '2026-12-12',
  updatedAt: '2026-12-12T10:00:00Z',
});

describe('TimeZonePageComponent (Настройки → Часовой пояс, ADR-0020 §1)', () => {
  let http: HttpTestingController;
  let restoreTz: () => void;

  beforeEach(() => {
    // The browser runs in Belgrade; the instant is 23:30Z — 12.12 in UTC, 13.12 in Belgrade.
    restoreTz = useTimeZone('Europe/Belgrade');
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-12T23:30:00Z'));
    TestBed.configureTestingModule({ imports: [TimeZonePageComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    TestBed.resetTestingModule();
    vi.useRealTimers();
    restoreTz();
    setBusinessTimeZone('UTC');
  });

  function render(loaded: UserSettings): { fixture: ComponentFixture<TimeZonePageComponent>; el: HTMLElement } {
    const fixture = TestBed.createComponent(TimeZonePageComponent);
    fixture.detectChanges();
    http.expectOne(url).flush(loaded);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  const text = (el: HTMLElement, selector: string) => el.querySelector(selector)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;

  it('the migration default: shows «UTC — установлен по умолчанию», the UTC business date and offers the browser zone', () => {
    const { el } = render(settings('UTC', true));
    expect(text(el, '[data-time-zone-default]')).toBe('UTC — установлен по умолчанию');
    expect(text(el, '[data-business-date]')).toBe('Сегодня: 12.12.2026');
    expect(text(el, '[data-time-zone-browser]')).toBe('Использовать Europe/Belgrade');
    expect((el.querySelector('[data-time-zone-select] input') as HTMLInputElement).value).toBe('UTC — UTC+00:00');
  });

  it('nothing is saved automatically: only the click on the browser zone sends PATCH', () => {
    const { fixture, el } = render(settings('UTC', true));
    http.expectNone(url);
    (el.querySelector('[data-time-zone-browser] button') as HTMLButtonElement).click();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ timeZoneId: 'Europe/Belgrade' });
    request.flush(settings('Europe/Belgrade'));
    fixture.detectChanges();

    expect(el.querySelector('[data-time-zone-default]')).toBeNull();
    expect(el.querySelector('[data-time-zone-browser]')).toBeNull();
    expect(text(el, '[data-business-date]')).toBe('Сегодня: 13.12.2026');
    expect(todayIsoDate()).toBe('2026-12-13');
  });

  it('a chosen zone: no default label and no suggestion when it is the browser zone', () => {
    const { el } = render(settings('Europe/Belgrade'));
    expect(el.querySelector('[data-time-zone-default]')).toBeNull();
    expect(el.querySelector('[data-time-zone-browser]')).toBeNull();
    expect(text(el, '[data-business-date]')).toBe('Сегодня: 13.12.2026');
  });

  it('saves a zone picked in the list', () => {
    const { fixture, el } = render(settings('Europe/Belgrade'));
    const save = () => el.querySelector('[data-time-zone-save] button') as HTMLButtonElement;
    expect(save().disabled).toBe(true);

    fixture.componentInstance.zone.setValue('Asia/Tokyo');
    fixture.detectChanges();
    expect(save().disabled).toBe(false);
    save().click();
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({ timeZoneId: 'Asia/Tokyo' });
    request.flush(settings('Asia/Tokyo'));
    fixture.detectChanges();

    expect(text(el, '[data-business-date]')).toBe('Сегодня: 13.12.2026');
    expect(text(el, '[data-time-zone-browser]')).toBe('Использовать Europe/Belgrade');
    expect(save().disabled).toBe(true);
  });

  it('shows the server 400 and keeps the stored zone', () => {
    const { fixture, el } = render(settings('UTC', true));
    fixture.componentInstance.zone.setValue('Asia/Tokyo');
    fixture.detectChanges();
    (el.querySelector('[data-time-zone-save] button') as HTMLButtonElement).click();
    http
      .expectOne(url)
      .flush({ title: 'Ошибка валидации', detail: 'Неизвестный часовой пояс: Asia/Tokyo.', status: 400 }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(text(el, '[role="alert"]')).toBe('Неизвестный часовой пояс: Asia/Tokyo.');
    expect(text(el, '[data-time-zone-default]')).toBe('UTC — установлен по умолчанию');
    expect(text(el, '[data-business-date]')).toBe('Сегодня: 12.12.2026');
  });

  it('a failed load shows the error with a retry', () => {
    const fixture = TestBed.createComponent(TimeZonePageComponent);
    fixture.detectChanges();
    http.expectOne(url).flush({ title: 'Сервер недоступен' }, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Сервер недоступен');
    expect(el.querySelector('[data-time-zone-select]')).toBeNull();
  });
});

import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { StandPageComponent } from './stand-page.component';

const URL = `${environment.apiBaseUrl}/maintenance/prod-copy`;

describe('StandPageComponent (ADR-0016)', () => {
  let http: HttpTestingController;
  // jsdom has no HTMLDialogElement.showModal/close (see dialog.component.spec.ts).
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const original = { showModal: proto['showModal'], close: proto['close'] };

  beforeAll(() => {
    proto['showModal'] = function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    };
    proto['close'] = function (this: HTMLDialogElement) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    };
  });

  afterAll(() => {
    proto['showModal'] = original.showModal;
    proto['close'] = original.close;
  });

  beforeEach(() => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [StandPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function render() {
    const fixture = TestBed.createComponent(StandPageComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('copies only after confirmation and reports the result', () => {
    const fixture = render();
    const el = fixture.nativeElement as HTMLElement;

    const start = [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Скопировать с прода'))!;
    start.click();
    fixture.detectChanges();
    http.expectNone((req) => req.method === 'POST');
    expect(fixture.componentInstance.confirmOpen()).toBe(true);

    const confirm = [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Заменить')!;
    confirm.click();
    const post = http.expectOne((req) => req.method === 'POST' && req.url === URL);
    post.flush({
      startedAt: '2026-12-06T15:00:00Z',
      finishedAt: '2026-12-06T15:00:05Z',
      tables: [
        { schema: 'wallets', table: 'wallets', rows: 5 },
        { schema: 'operations', table: 'transactions', rows: 120 },
        { schema: 'audit', table: 'audit_entries', rows: 0 },
      ],
      appliedMigrations: ['planning: 20261204180000_ExecutionAmountFromFacts'],
    });
    fixture.detectChanges();

    expect(fixture.componentInstance.confirmOpen()).toBe(false);
    expect(el.textContent).toContain('Данные заменены: 125 строк, миграций применено: 1.');
  });

  it('keeps the dialog open with the server message on failure', () => {
    const fixture = render();

    fixture.componentInstance.askConfirmation();
    fixture.componentInstance.copy();
    http
      .expectOne((req) => req.method === 'POST')
      .flush(
        { type: 'https://lupexwallet/errors/prod-copy-not-possible', title: 'Копирование невозможно', status: 409, detail: 'Стенд старше прода.' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();

    expect(fixture.componentInstance.confirmOpen()).toBe(true);
    expect(fixture.componentInstance.error()).toContain('Стенд старше прода.');
  });
});

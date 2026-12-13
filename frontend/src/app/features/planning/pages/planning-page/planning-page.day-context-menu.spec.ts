import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { setBusinessTimeZone, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { BusinessDateService } from '../../../../data-access/settings/business-date.service';
import { useTimeZone } from '@shared/testing/time-zone.testing';
import { FUTURE_DAY_REASON, dayContextMenuEntries, dayContextRoute } from '../../day-context-menu';
import { PlanningComponent } from './planning-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

const occurrence = (date: string) => ({
  plannedTransactionId: 'p-1',
  occurrenceDate: date,
  effectiveDate: date,
  operationTypeId: 't-rent',
  direction: 'Expense',
  plannedAmount: { amount: '1000', currencyId: 'c-rub' },
  executedAmount: { amount: '0', currencyId: 'c-rub' },
  expectedAmount: { amount: '1000', currencyId: 'c-rub' },
  status: 'Expected',
  isOverdue: false,
  isMoved: false,
  isAmountChanged: false,
  executions: [],
});

/** Issue #65 §3: «Добавить трату» / «Добавить доход» on a day of «Планирование → Календарь». */
describe('PlanningComponent — day context menu', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({ imports: [PlanningComponent, HttpClientTestingModule], providers: [provideRouter([])] }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    TestBed.resetTestingModule();
    restoreDialog();
  });

  /** A past month (October 2025: its grid starts on 2025-09-29 and ends on 2025-11-02), or the given one. */
  async function render(month = '2025-10', occurrences: unknown[] = []): Promise<ComponentFixture<PlanningComponent>> {
    await TestBed.inject(Router).navigateByUrl(`/?month=${month}`);
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.componentInstance.setView('month');
    fixture.detectChanges();
    httpMock
      .match((req) => /\/(currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    httpMock.match((req) => req.url === `${api}/planned-transactions`).forEach((req) => req.flush(page([])));
    httpMock.match((req) => req.url === `${api}/reporting/upcoming-payments`).forEach((req) => req.flush({ items: [] }));
    httpMock.expectOne((req) => req.url === `${api}/planned-occurrences`).flush({ from: `${month}-01`, to: `${month}-28`, data: occurrences });
    httpMock.match((req) => req.url === `${api}/loans`).forEach((req) => req.flush(page([])));
    fixture.detectChanges();
    return fixture;
  }

  const cell = (fixture: ComponentFixture<unknown>, date: string) =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`.month__grid [data-date="${date}"]`)!;
  const menu = (fixture: ComponentFixture<unknown>) => (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('app-context-menu');
  const items = (fixture: ComponentFixture<unknown>) => Array.from(menu(fixture)!.querySelectorAll<HTMLButtonElement>('[role="menuitem"]'));

  function rightClick(fixture: ComponentFixture<PlanningComponent>, date: string): MouseEvent {
    const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 5, clientY: 5 });
    cell(fixture, date).dispatchEvent(event);
    fixture.detectChanges();
    return event;
  }

  it('right click on an empty day: only «Добавить трату» and «Добавить доход», no system menu', async () => {
    const fixture = await render();
    const event = rightClick(fixture, '2025-10-12');
    expect(event.defaultPrevented).toBe(true);
    expect(menu(fixture)?.getAttribute('data-day-context-menu')).toBe('2025-10-12');
    expect(items(fixture).map((item) => item.textContent?.trim())).toEqual(['Добавить трату', 'Добавить доход']);
    expect(menu(fixture)!.querySelectorAll('[role="separator"]').length).toBe(0);
  });

  it.each([
    ['2025-09-29', 'Добавить трату', 'Expense'],
    ['2025-11-01', 'Добавить доход', 'Income'],
    ['2025-10-31', 'Добавить трату', 'Expense'],
  ])('a day %s (adjacent months and month boundaries) opens the regular form with exactly that date', async (date, label, kind) => {
    const fixture = await render();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    rightClick(fixture, date);
    items(fixture)
      .find((item) => item.textContent?.trim() === label)!
      .click();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(['/operations'], { queryParams: { create: 'operation', kind, date } });
    expect(menu(fixture)).toBeNull();
  });

  it('a day after today: both items are disabled with the reason, nothing is opened', async () => {
    const future = new Date();
    future.setDate(1);
    future.setMonth(future.getMonth() + 2);
    const month = `${future.getFullYear()}-${String(future.getMonth() + 1).padStart(2, '0')}`;
    const fixture = await render(month);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    rightClick(fixture, `${month}-15`);
    const [expense, income] = items(fixture);
    expect(expense.getAttribute('aria-disabled')).toBe('true');
    expect(income.getAttribute('aria-disabled')).toBe('true');
    expect(expense.textContent).toContain(FUTURE_DAY_REASON);
    expense.click();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('the «future» limit is the business date (UTC by default), not the browser day: at 05:30 in a UTC+9 browser D+1 is still future', async () => {
    const restoreTz = useTimeZone('Asia/Tokyo');
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-07T20:30:00Z'));
    try {
      const fixture = await render('2026-12');
      rightClick(fixture, '2026-12-08');
      expect(items(fixture).every((item) => item.getAttribute('aria-disabled') === 'true')).toBe(true);
      fixture.componentInstance.dayContextMenu.set(null);
      fixture.detectChanges();
      rightClick(fixture, '2026-12-07');
      expect(items(fixture).some((item) => item.getAttribute('aria-disabled') === 'true')).toBe(false);
    } finally {
      restoreTz();
    }
  });

  it('the «future» limit follows the user zone of the settings (ADR-0020 §1): Asia/Tokyo at 20:30Z — D+1 is today', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-07T20:30:00Z'));
    const businessDate = TestBed.inject(BusinessDateService);
    businessDate.updateTimeZone('Asia/Tokyo').subscribe();
    httpMock.expectOne(`${api}/settings`).flush({ timeZoneId: 'Asia/Tokyo', timeZoneIsDefault: false, businessDate: '2026-12-08', updatedAt: '2026-12-07T20:30:00Z' });
    try {
      const fixture = await render('2026-12');
      rightClick(fixture, '2026-12-08');
      expect(items(fixture).some((item) => item.getAttribute('aria-disabled') === 'true')).toBe(false);
      fixture.componentInstance.dayContextMenu.set(null);
      fixture.detectChanges();
      rightClick(fixture, '2026-12-09');
      expect(items(fixture).every((item) => item.getAttribute('aria-disabled') === 'true')).toBe(true);
    } finally {
      setBusinessTimeZone('UTC');
    }
  });

  it('today is allowed', () => {
    const today = todayIsoDate();
    expect(dayContextMenuEntries(today, today).every((entry) => !('disabled' in entry) || !entry.disabled)).toBe(true);
    expect(dayContextMenuEntries('2026-12-08', '2026-12-07').every((entry) => 'disabled' in entry && entry.disabled)).toBe(true);
    expect(dayContextRoute('add-income', '2026-01-31').queryParams).toEqual({ create: 'operation', kind: 'Income', date: '2026-01-31' });
  });

  it('Shift+F10 on the focused day opens the menu; Escape returns focus to the day', async () => {
    const fixture = await render();
    const day = cell(fixture, '2025-10-03');
    day.focus();
    const key = new KeyboardEvent('keydown', { key: 'F10', shiftKey: true, bubbles: true, cancelable: true });
    day.dispatchEvent(key);
    fixture.detectChanges();
    expect(key.defaultPrevented).toBe(true);
    expect(menu(fixture)?.getAttribute('data-day-context-menu')).toBe('2025-10-03');
    await fixture.whenStable();
    menu(fixture)!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    fixture.detectChanges();
    expect(menu(fixture)).toBeNull();
    expect(document.activeElement).toBe(day);
  });

  it('touch long press on a day opens the menu and its click does not select the day; a move cancels it', async () => {
    const fixture = await render();
    vi.useFakeTimers();
    const day = cell(fixture, '2025-10-20');
    const touch = (type: string, x: number) => new PointerEvent(type, { bubbles: true, pointerId: 3, pointerType: 'touch', clientX: x, clientY: 10 });
    day.dispatchEvent(touch('pointerdown', 10));
    day.dispatchEvent(touch('pointermove', 40));
    vi.advanceTimersByTime(600);
    expect(fixture.componentInstance.dayContextMenu()).toBeNull();

    day.dispatchEvent(touch('pointerdown', 10));
    vi.advanceTimersByTime(500);
    fixture.detectChanges();
    expect(fixture.componentInstance.dayContextMenu()?.date).toBe('2025-10-20');
    const selectedBefore = fixture.componentInstance.selectedDate();
    day.click();
    expect(fixture.componentInstance.selectedDate()).toBe(selectedBefore);
    day.dispatchEvent(touch('pointerup', 10));
    vi.runAllTimers();
  });

  it('keeps the regular calendar actions: a click selects the day, a long press on a draggable chip drags it', async () => {
    const fixture = await render('2025-10', [occurrence('2025-10-05')]);
    cell(fixture, '2025-10-12').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedDate()).toBe('2025-10-12');
    expect(menu(fixture)).toBeNull();

    vi.useFakeTimers();
    const chip = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('.chip--draggable')!;
    chip.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerId: 4, pointerType: 'touch', clientX: 10, clientY: 10 }));
    vi.advanceTimersByTime(600);
    expect(fixture.componentInstance.drag()).not.toBeNull();
    expect(fixture.componentInstance.dayContextMenu()).toBeNull();
    // The browser's contextmenu of that press does not open the day menu during the drag.
    chip.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
    expect(fixture.componentInstance.dayContextMenu()).toBeNull();
    fixture.componentInstance.onChipPointerCancel();
  });
});

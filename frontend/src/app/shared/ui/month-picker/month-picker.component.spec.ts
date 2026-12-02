import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { todayIsoDate } from '../date-input/calendar-date';
import { MonthPickerComponent, yearPageStart } from './month-picker.component';

@Component({
  standalone: true,
  imports: [MonthPickerComponent],
  template: `<app-month-picker [month]="month()" (monthChange)="changes.push($event); month.set($event)" />`,
})
class HostComponent {
  readonly month = signal('2026-12');
  readonly changes: string[] = [];
}

describe('MonthPickerComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [HostComponent] }).compileComponents();
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const trigger = () => root().querySelector('.app-month-picker__trigger') as HTMLButtonElement;
  const panel = () => root().querySelector('[role="dialog"]') as HTMLElement | null;
  const title = () => root().querySelector('.app-month-picker__title') as HTMLElement;
  const cells = () => Array.from(root().querySelectorAll<HTMLButtonElement>('.app-month-picker__cell'));
  const cell = (text: string) => cells().find((button) => button.textContent?.trim() === text) as HTMLButtonElement;
  const nav = (label: string) => root().querySelector(`.app-month-picker__nav[aria-label="${label}"]`) as HTMLButtonElement;

  function click(element: HTMLElement): void {
    element.click();
    fixture.detectChanges();
  }

  function key(element: HTMLElement, keyName: string): void {
    element.dispatchEvent(new KeyboardEvent('keydown', { key: keyName, bubbles: true }));
    fixture.detectChanges();
  }

  it('shows the month as a label and opens the months of its year', () => {
    expect(trigger().textContent).toContain('Декабрь 2026');
    expect(trigger().getAttribute('aria-expanded')).toBe('false');

    click(trigger());

    expect(panel()).not.toBeNull();
    expect(trigger().getAttribute('aria-expanded')).toBe('true');
    expect(title().textContent?.trim()).toBe('2026');
    expect(cells()).toHaveLength(12);
    expect(cell('Декабрь').getAttribute('aria-pressed')).toBe('true');
    expect(cell('Декабрь').getAttribute('tabindex')).toBe('0');
  });

  it('chooses a month of another year with the year arrows and closes', () => {
    click(trigger());
    click(nav('Следующий год'));
    click(nav('Следующий год'));
    expect(title().textContent?.trim()).toBe('2028');
    expect(cells().some((button) => button.getAttribute('aria-pressed') === 'true')).toBe(false);

    click(cell('Март'));

    expect(host.changes).toEqual(['2028-03']);
    expect(panel()).toBeNull();
    expect(trigger().textContent).toContain('Март 2028');
  });

  it('jumps several years at once through the year grid', () => {
    click(trigger());
    click(title());

    expect(cells()).toHaveLength(12);
    expect(cells()[0].textContent?.trim()).toBe(String(yearPageStart(2026)));
    expect(cell('2026').getAttribute('aria-pressed')).toBe('true');

    click(nav('Следующие годы'));
    click(cell(String(yearPageStart(2026) + 12 + 5)));
    const year = yearPageStart(2026) + 17;
    expect(title().textContent?.trim()).toBe(String(year));

    click(cell('Июль'));
    expect(host.changes).toEqual([`${year}-07`]);
  });

  it('does not emit when the selected month is chosen again', () => {
    click(trigger());
    click(cell('Декабрь'));
    expect(host.changes).toEqual([]);
    expect(panel()).toBeNull();
  });

  it('marks the current month with aria-current', () => {
    host.month.set(todayIsoDate().slice(0, 7));
    fixture.detectChanges();
    click(trigger());
    const current = cells().filter((button) => button.getAttribute('aria-current') === 'date');
    expect(current).toHaveLength(1);
  });

  it('moves with the arrow keys across the year boundary and chooses with Enter', () => {
    click(trigger());
    const grid = root().querySelector('.app-month-picker__grid') as HTMLElement;

    key(grid, 'ArrowRight'); // Декабрь 2026 → Январь 2027
    expect(title().textContent?.trim()).toBe('2027');
    expect(cell('Январь').getAttribute('tabindex')).toBe('0');

    key(grid, 'ArrowDown'); // → Апрель 2027
    key(grid, 'PageDown'); // → 2028
    key(grid, 'Enter');

    expect(host.changes).toEqual(['2028-04']);
  });

  it('closes on Escape without a change', () => {
    click(trigger());
    key(panel() as HTMLElement, 'Escape');
    expect(panel()).toBeNull();
    expect(host.changes).toEqual([]);
  });

  it('closes on a click outside', () => {
    click(trigger());
    document.body.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    fixture.detectChanges();
    expect(panel()).toBeNull();
  });

  it('aligns year pages to multiples of 12', () => {
    expect(yearPageStart(2026)).toBe(2016);
    expect(yearPageStart(2028)).toBe(2028);
    expect(yearPageStart(2039)).toBe(2028);
  });
});

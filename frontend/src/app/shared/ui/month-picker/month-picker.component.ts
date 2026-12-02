import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { AnchoredPanelDirective } from '../popover/anchored-panel.directive';
import { MONTH_NAMES, formatMonthLabel, todayIsoDate } from '../date-input/calendar-date';

/** Years shown at once in the year view (4 rows × 3). */
export const YEARS_PER_PAGE = 12;

type PickerView = 'months' | 'years';

let nextId = 0;

/**
 * Month switcher label that opens a month/year picker (ui-kit §5, calendar of «Планирование»).
 *
 * The trigger shows the month as "Декабрь 2026"; a click opens an anchored panel with a 3×4 grid of the months
 * of one year and «‹ 2026 ›» to change the year. A click on the year switches to a grid of 12 years, so a
 * distant month is a few clicks away instead of many presses of «‹/›» on the page.
 *
 * The value is `yyyy-MM`; choosing a month emits `monthChange` and closes the panel. Keyboard in a grid:
 * arrows move by one cell / one row, Home/End — to the first/last cell, PageUp/PageDown — by a year
 * (in the year view — by a page), Enter/Space choose, Escape closes and returns focus to the trigger.
 */
@Component({
  selector: 'app-month-picker',
  standalone: true,
  imports: [AnchoredPanelDirective],
  templateUrl: './month-picker.component.html',
  styleUrl: './month-picker.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MonthPickerComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly grid = viewChild<ElementRef<HTMLElement>>('grid');

  /** Selected month, `yyyy-MM`. */
  readonly month = input.required<string>();
  /** Accessible name of the trigger; the current month is appended to it. */
  readonly ariaLabel = input('Выбрать месяц');
  readonly monthChange = output<string>();

  readonly panelId = `app-month-picker-panel-${nextId++}`;
  readonly monthNames = MONTH_NAMES;
  readonly monthNumbers = Array.from({ length: 12 }, (_, index) => index + 1);

  readonly isOpen = signal(false);
  readonly view = signal<PickerView>('months');
  /** Year of the month grid. */
  readonly year = signal(0);
  /** Cell holding keyboard focus: a month number (1–12) in the month view, a year in the year view. */
  readonly active = signal(0);
  readonly currentMonth = signal(todayIsoDate().slice(0, 7));

  readonly label = computed(() => formatMonthLabel(this.month()));
  readonly selectedYear = computed(() => Number(this.month().slice(0, 4)));
  readonly selectedMonthNumber = computed(() => Number(this.month().slice(5, 7)));
  readonly currentYear = computed(() => Number(this.currentMonth().slice(0, 4)));
  /** First year of the page in the year view; pages are aligned so that years don't jump between pages. */
  readonly pageStart = computed(() => yearPageStart(this.view() === 'years' ? this.active() : this.year()));
  readonly years = computed(() => Array.from({ length: YEARS_PER_PAGE }, (_, index) => this.pageStart() + index));
  readonly title = computed(() =>
    this.view() === 'months' ? String(this.year()) : `${this.pageStart()} – ${this.pageStart() + YEARS_PER_PAGE - 1}`,
  );
  readonly triggerElement = computed(() => this.trigger().nativeElement);

  // ---- Open / close ----

  toggle(): void {
    if (this.isOpen()) {
      this.close(true);
    } else {
      this.open();
    }
  }

  open(): void {
    this.currentMonth.set(todayIsoDate().slice(0, 7));
    this.view.set('months');
    this.year.set(this.selectedYear());
    this.active.set(this.selectedMonthNumber());
    this.isOpen.set(true);
    this.focusActiveLater();
  }

  close(returnFocus: boolean): void {
    this.isOpen.set(false);
    if (returnFocus) {
      this.trigger().nativeElement.focus();
    }
  }

  // ---- Navigation ----

  /** «‹/›»: a year in the month view, a page of years in the year view. */
  step(direction: -1 | 1): void {
    if (this.view() === 'months') {
      this.year.update((year) => year + direction);
    } else {
      this.active.update((year) => year + direction * YEARS_PER_PAGE);
    }
  }

  showYears(): void {
    this.view.set('years');
    this.active.set(this.year());
    this.focusActiveLater();
  }

  chooseYear(year: number): void {
    this.year.set(year);
    this.view.set('months');
    this.active.set(year === this.selectedYear() ? this.selectedMonthNumber() : 1);
    this.focusActiveLater();
  }

  chooseMonth(monthNumber: number): void {
    const value = `${String(this.year()).padStart(4, '0')}-${String(monthNumber).padStart(2, '0')}`;
    this.close(true);
    if (value !== this.month()) {
      this.monthChange.emit(value);
    }
  }

  onGridKeydown(event: KeyboardEvent): void {
    const isMonths = this.view() === 'months';
    const pageSize = isMonths ? 12 : YEARS_PER_PAGE;
    const first = isMonths ? 1 : this.pageStart();
    const index = this.active() - first;
    let next: number | null = null;
    switch (event.key) {
      case 'ArrowLeft':
        next = index - 1;
        break;
      case 'ArrowRight':
        next = index + 1;
        break;
      case 'ArrowUp':
        next = index - 3;
        break;
      case 'ArrowDown':
        next = index + 3;
        break;
      case 'Home':
        next = 0;
        break;
      case 'End':
        next = pageSize - 1;
        break;
      case 'PageUp':
      case 'PageDown':
        event.preventDefault();
        this.step(event.key === 'PageUp' ? -1 : 1);
        this.focusActiveLater();
        return;
      case 'Enter':
      case ' ':
        event.preventDefault();
        if (isMonths) {
          this.chooseMonth(this.active());
        } else {
          this.chooseYear(this.active());
        }
        return;
      default:
        return;
    }
    event.preventDefault();
    if (isMonths) {
      // Moving past December/January goes to the next/previous year, as in the day grid of `app-date-input`.
      const yearShift = Math.floor(next / 12);
      this.year.update((year) => year + yearShift);
      this.active.set((((next % 12) + 12) % 12) + 1);
    } else {
      this.active.set(first + next);
    }
    this.focusActiveLater();
  }

  onPanelKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close(true);
    }
  }

  onPanelFocusout(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (next && !this.host.nativeElement.contains(next)) {
      this.close(false);
    }
  }

  @HostListener('document:mousedown', ['$event'])
  onDocumentMousedown(event: MouseEvent): void {
    if (this.isOpen() && !this.host.nativeElement.contains(event.target as Node)) {
      this.close(false);
    }
  }

  // ---- View helpers ----

  isSelectedMonth(monthNumber: number): boolean {
    return this.year() === this.selectedYear() && monthNumber === this.selectedMonthNumber();
  }

  isCurrentMonth(monthNumber: number): boolean {
    return `${this.year()}-${String(monthNumber).padStart(2, '0')}` === this.currentMonth();
  }

  monthAriaLabel(monthNumber: number): string {
    return `${MONTH_NAMES[monthNumber - 1]} ${this.year()}`;
  }

  private focusActiveLater(): void {
    afterNextRender(() => this.grid()?.nativeElement.querySelector<HTMLElement>('[data-active="true"]')?.focus(), {
      injector: this.injector,
    });
  }
}

/** First year of the 12-year page that contains `year` (pages start at multiples of 12: …, 2016, 2028, …). */
export function yearPageStart(year: number): number {
  return Math.floor(year / YEARS_PER_PAGE) * YEARS_PER_PAGE;
}

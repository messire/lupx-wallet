import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { hexPoints } from './cs-hex';

/** The server forecast day as the view models carry it (structural: themes do not import data-access). */
export interface TimeMapDay {
  readonly date: string;
  readonly expectedBalance: { readonly amount: string };
  readonly isNegative: boolean;
  readonly movements: readonly { readonly kind: string }[];
}

export type TimeMapTone = 'income' | 'expense' | 'loan' | 'mixed';

/** A numbered route point: a server day with planned movements (plan, not fact). */
export interface TimeMapMarker {
  readonly n: number;
  readonly date: string;
  /** «05.12». */
  readonly dateText: string;
  readonly tone: TimeMapTone;
  readonly count: number;
}

const MAX_MARKERS = 12;

/** Days with movements numbered 1…N in date order (at most 12) — the same numbering for the map and its legend. */
export function timeMapMarkers(days: readonly TimeMapDay[]): readonly TimeMapMarker[] {
  return days
    .filter((day) => day.movements.length > 0)
    .slice(0, MAX_MARKERS)
    .map((day, index) => ({ n: index + 1, date: day.date, dateText: shortDate(day.date), tone: toneOf(day.movements), count: day.movements.length }));
}

/** `yyyy-MM-dd` → `dd.MM`. */
export function shortDate(iso: string): string {
  return `${iso.slice(8, 10)}.${iso.slice(5, 7)}`;
}

function toneOf(movements: readonly { readonly kind: string }[]): TimeMapTone {
  const kinds = new Set(movements.map((movement) => movement.kind));
  if (kinds.size > 1) {
    return 'mixed';
  }
  const [kind] = kinds;
  return kind === 'PlannedIncome' ? 'income' : kind === 'LoanPayment' ? 'loan' : 'expense';
}

function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

function addDays(iso: string, days: number): string {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

function plot(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

const LEFT = 64;
const RIGHT = 16;
const BOTTOM = 26;

/**
 * «Карта времени» (themes/cyber-strategy.md): the server forecast as a step line (the balance holds until the next
 * server point — no interpolation), the zero and minimum levels, negative periods hatched, today and the end point,
 * and numbered hex route points on the days with planned movements. Plot coordinates only: every label is a server
 * string (formatted) or a text of the view model. The forecast is a plan, not a fact. A visually hidden list repeats
 * the points for assistive technology.
 */
@Component({
  selector: 'cs-time-map, app-forecast-chart',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './cs-time-map.component.scss',
  templateUrl: './cs-time-map.component.html',
})
export class CsTimeMapComponent {
  readonly days = input.required<readonly TimeMapDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly { readonly from: string; readonly to: string }[]>([]);
  readonly currencyCode = input('');
  /** Ready text of the minimum («Минимум 9 814,60 USD · 21.12»), drawn on the minimum level; null — no level. */
  readonly minText = input<string | null>(null);
  /** Ready text of the end point («30.12 · 14 720,40 USD»). */
  readonly endText = input<string | null>(null);
  readonly markers = input(true);
  /** Plot height, px. */
  readonly height = input(250);
  readonly ariaLabel = input('Прогноз баланса');

  /** Drawn at the real pixel width of the host (measured), so labels keep their size on phones. */
  readonly W = signal(1000);
  readonly LEFT = LEFT;

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      if (typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => {
        const width = Math.round(host.getBoundingClientRect().width);
        if (width > 200) {
          this.W.set(width);
        }
      });
      observer.observe(host);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  readonly geometry = computed(() => {
    const days = this.days();
    if (days.length === 0) {
      return null;
    }
    const markers = this.markers() ? timeMapMarkers(days) : [];
    // Markers closer than 24 px take the second lane so their numbers never overlap.
    const lanes: number[] = [];
    {
      const W0 = this.W();
      const span0 = Math.max(1, daysBetween(this.from(), this.to()));
      let prevX = -Infinity;
      let prevLane = 1;
      for (const marker of markers) {
        const mx = LEFT + ((W0 - LEFT - RIGHT) * Math.min(span0, Math.max(0, daysBetween(this.from(), marker.date)))) / span0;
        const lane = mx - prevX < 24 ? 1 - prevLane : 0;
        lanes.push(lane);
        if (lane === 0 || mx - prevX >= 24) {
          prevX = mx;
        }
        prevLane = lane;
        prevX = mx;
      }
    }
    const twoLanes = lanes.includes(1);
    const top = markers.length > 0 ? (twoLanes ? 70 : 44) : 16;
    const H = this.height();
    const bottom = H - BOTTOM;
    const from = this.from();
    const span = Math.max(1, daysBetween(from, this.to()));
    const W = this.W();
    const width = W - LEFT - RIGHT;
    const values = days.map((day) => plot(day.expectedBalance.amount));
    const max = Math.max(0, ...values);
    const min = Math.min(0, ...values);
    const range = max - min || 1;
    const r1 = (value: number) => Number(value.toFixed(1));
    const x = (date: string) => r1(LEFT + Math.min(width, Math.max(0, (daysBetween(from, date) / span) * width)));
    const y = (value: number) => r1(top + ((max - value) / range) * (bottom - top));

    const points = days.map((day, index) => ({ x: x(day.date), y: y(values[index]), date: day.date }));
    let line = `M ${points[0].x} ${points[0].y}`;
    for (const point of points.slice(1)) {
      line += ` H ${point.x} V ${point.y}`;
    }
    const endX = LEFT + width;
    line += ` H ${endX}`;
    const zeroY = y(0);
    const area = `${line} V ${zeroY} H ${points[0].x} Z`;
    const dayWidth = width / span;
    const negatives = this.negativePeriods().map((period) => {
      const start = x(period.from);
      const end = Math.min(endX, x(period.to) + dayWidth);
      return { x: start, width: r1(Math.max(2, end - start)) };
    });

    const maxIndex = values.indexOf(Math.max(...values));
    const minIndex = values.indexOf(Math.min(...values));
    const code = this.currencyCode();
    const yLabels = [
      { y: y(values[maxIndex]), text: formatAmount(days[maxIndex].expectedBalance.amount, code || null) },
      ...(minIndex !== maxIndex ? [{ y: y(values[minIndex]), text: formatAmount(days[minIndex].expectedBalance.amount, code || null) }] : []),
    ];
    const showZero = min < 0 || zeroY < bottom - 4;

    const ticks = W < 600 ? 3 : 6;
    const xLabels = Array.from({ length: ticks + 1 }, (_, i) => {
      const date = addDays(from, Math.round((span * i) / ticks));
      return { x: x(date), text: shortDate(date), anchor: i === 0 ? 'start' : i === ticks ? 'end' : 'middle' };
    });

    const last = points[points.length - 1];
    const markerShapes = markers.map((marker, index) => {
      const mx = x(marker.date);
      const point = points.find((p) => p.date === marker.date)!;
      const cy = 18 + lanes[index] * 26;
      return { ...marker, x: mx, lineTo: point.y, cy, hex: hexPoints(mx, cy, 10) };
    });

    return {
      H,
      top,
      bottom,
      line,
      area,
      zeroY,
      showZero,
      negatives,
      yLabels,
      xLabels,
      todayX: points[0].x,
      end: { x: endX, y: last.y },
      minY: y(values[minIndex]),
      minNegative: values[minIndex] < 0,
      markers: markerShapes,
      endX,
    };
  });

  /** Accessible alternative: every server point with its formatted balance. */
  readonly rows = computed(() =>
    this.days().map((day) => ({
      date: shortDate(day.date),
      balance: formatAmount(day.expectedBalance.amount, this.currencyCode() || null),
      negative: day.isNegative,
    })),
  );
}

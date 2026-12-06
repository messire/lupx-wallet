import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal } from '@angular/core';

/** The server forecast point as the view models carry it (structurally a `ForecastDay`). Plot coordinates only. */
export interface SeaChartDay {
  readonly date: string;
  readonly expectedBalance: { readonly amount: string };
  readonly isNegative: boolean;
}

export interface SeaChartLabel {
  /** Italic caption («Сегодня, 30.11», «Минимум по прогнозу · 21.12»). */
  readonly title: string;
  /** Exact server amount text — labels never come from plot numbers. */
  readonly value: string;
}

interface Point {
  readonly x: number;
  readonly y: number;
}

interface PlacedLabel extends SeaChartLabel {
  readonly x: number;
  readonly y: number;
  readonly anchor: 'start' | 'end';
}

const PAD = { left: 26, right: 26, top: 36, bottom: 30 };

function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

function plotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

const r1 = (value: number) => Math.round(value * 10) / 10;

/**
 * Corsair «морская карта» of a balance forecast (docs/design/v3/themes/corsair.md): the course is the server's expected
 * balance held until the next server point (a dashed step line, no interpolation), the ship is today, the reef and the
 * shoal line mark the minimum, the flag the end of the horizon, red hatching the negative periods. Labels are the
 * view model's texts. It is a plan, not a fact — the caption says so. The SVG has one accessible summary (`ariaLabel`).
 * The drawing follows the measured width of the host so captions keep their size on phones.
 */
@Component({
  selector: 'crs-sea-chart',
  standalone: true,
  templateUrl: './sea-chart.component.html',
  styleUrl: './sea-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsSeaChartComponent {
  private static nextId = 0;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly days = input.required<readonly SeaChartDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly { readonly from: string; readonly to: string }[]>([]);
  readonly start = input<SeaChartLabel | null>(null);
  readonly min = input<SeaChartLabel | null>(null);
  readonly end = input<SeaChartLabel | null>(null);
  readonly fromText = input('');
  readonly toText = input('');
  readonly ariaLabel = input.required<string>();
  /** Height on wide screens, px. */
  readonly tall = input(false);

  readonly uid = `cs-sea-${CsSeaChartComponent.nextId++}`;
  readonly width = signal(720);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const element = this.host.nativeElement;
      const measure = () => {
        const measured = Math.round(element.getBoundingClientRect().width);
        if (measured > 0) this.width.set(Math.max(280, Math.min(1100, measured)));
      };
      measure();
      if (typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver(measure);
      observer.observe(element);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  readonly compact = computed(() => this.width() < 520);
  readonly height = computed(() => (this.compact() ? 230 : this.tall() ? 330 : Math.max(250, Math.min(300, Math.round(this.width() * 0.4)))));

  readonly geometry = computed(() => {
    const days = this.days();
    const W = this.width();
    const H = this.height();
    if (days.length === 0) return null;
    const span = Math.max(1, daysBetween(this.from(), this.to()));
    const plotW = W - PAD.left - PAD.right;
    const values = days.map((day) => plotValue(day.expectedBalance.amount));
    const hasNegative = values.some((value) => value < 0);
    let max = Math.max(...values);
    let min = Math.min(...values, hasNegative ? 0 : Math.min(...values));
    if (max === min) {
      const pad = Math.abs(max) * 0.1 || 1;
      max += pad;
      min -= pad;
    }
    const x = (date: string) => r1(PAD.left + Math.min(1, Math.max(0, daysBetween(this.from(), date) / span)) * plotW);
    const y = (value: number) => r1(PAD.top + ((max - value) / (max - min)) * (H - PAD.top - PAD.bottom));

    const points: Point[] = days.map((day, index) => ({ x: x(day.date), y: y(values[index]) }));
    let course = `M ${points[0].x} ${points[0].y}`;
    for (const point of points.slice(1)) course += ` H ${point.x} V ${point.y}`;
    const endX = W - PAD.right;
    course += ` H ${endX}`;
    const floor = H - PAD.bottom + 6;
    const depth = `${course} V ${floor} H ${points[0].x} Z`;

    const minIndex = values.indexOf(Math.min(...values));
    const reef = points[minIndex];
    const last = points[points.length - 1];
    const dayWidth = plotW / span;
    const negative = this.negativePeriods().map((period) => {
      const start = x(period.from);
      const finish = Math.min(endX, x(period.to) + dayWidth);
      return { x: start, width: r1(Math.max(2, finish - start)) };
    });
    const zeroY = hasNegative ? y(0) : null;

    const waypoints = points.slice(1);
    const labels: PlacedLabel[] = [];
    const start = this.start();
    if (start) {
      const below = points[0].y < H * 0.6;
      labels.push({ ...start, x: points[0].x + 14, y: below ? points[0].y + 16 : points[0].y - 28, anchor: 'start' });
    }
    const minLabel = this.min();
    if (minLabel && minIndex > 0) {
      const right = reef.x > W * 0.55;
      labels.push({ ...minLabel, x: right ? reef.x - 14 : reef.x + 14, y: Math.max(PAD.top, reef.y - 34), anchor: right ? 'end' : 'start' });
    }
    const end = this.end();
    if (end) {
      const above = last.y - 42 > PAD.top - 10;
      labels.push({ ...end, x: endX - 4, y: above ? last.y - 42 : last.y + 16, anchor: 'end' });
    }

    const roseX = r1(W * (this.compact() ? 0.62 : 0.3));
    const roseY = r1(H * 0.6);
    const roseR = this.compact() ? 14 : 20;
    const rhumbs = Array.from({ length: 16 }, (_, k) => {
      const angle = (k * Math.PI) / 8;
      return { x2: r1(roseX + Math.cos(angle) * W), y2: r1(roseY + Math.sin(angle) * W) };
    });
    const land1 = `M${W - 150} 0 C${W - 140} 18 ${W - 120} 22 ${W - 96} 18 S${W - 60} 34 ${W - 36} 26 S${W - 10} 30 ${W} 22 V0Z`;
    const land2 = `M0 ${H - 20} C30 ${H - 30} 52 ${H - 18} 80 ${H - 24} S120 ${H - 8} 150 ${H} H0Z`;
    const waves = [0.32, 0.6, 0.78].map((f, k) => `M${r1(W * (0.18 + k * 0.23))} ${r1(H * f)} q6 -5 12 0 t12 0 t12 0`);

    return {
      W,
      H,
      course,
      depth,
      waypoints,
      ship: points[0],
      reef: minIndex > 0 ? reef : null,
      flag: { x: endX, y: last.y },
      shoalY: reef.y,
      plotLeft: PAD.left,
      plotWidth: plotW,
      floor,
      negative,
      zeroY,
      labels,
      rose: { x: roseX, y: roseY, r: roseR },
      rhumbs,
      land1,
      land2,
      waves,
    };
  });
}

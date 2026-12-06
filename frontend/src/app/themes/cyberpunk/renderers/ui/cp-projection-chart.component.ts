import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';

/** A server forecast day as the chart needs it (structurally the reporting `ForecastDay`). */
export interface CpChartDay {
  readonly date: string;
  readonly expectedBalance: { readonly amount: string };
  readonly netChange: { readonly amount: string };
  readonly isNegative: boolean;
}

/** A labelled point of the projection; texts are the view model's server strings, never plot numbers. */
export interface CpChartMark {
  readonly date: string;
  readonly text: string;
  readonly caption: string;
  readonly tone: 'start' | 'min' | 'end';
}

const WIDTH = 600;
const PAD_Y = 14;

function dayIndex(iso: string): number {
  const [y, m, d] = iso.split('-').map(Number);
  return Math.round(Date.UTC(y, m - 1, d) / 86_400_000);
}

function formatDate(iso: string): string {
  const [y, m, d] = iso.split('-');
  return `${d}.${m}.${y}`;
}

/**
 * Cyberpunk «проекция» — a step chart of the server forecast points (the balance holds until the next point, no
 * interpolation), with labelled start / minimum / end marks, a zero line and negative periods. Plot numbers are
 * coordinates only; every label is a server string. The forecast is a plan, not a fact: the caption says so.
 * Accessible alternative: the `aria-label` summary and the per-day table under a disclosure.
 *
 * Selector `app-forecast-chart[cp-projection]` keeps the `app-forecast-chart` element of the `analytics.forecast`
 * DOM contract without the feature's own component.
 */
@Component({
  selector: 'lw-cp-projection, app-forecast-chart[cp-projection]',
  standalone: true,
  templateUrl: './cp-projection-chart.component.html',
  styleUrl: './cp-projection-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CpProjectionChartComponent {
  readonly days = input.required<readonly CpChartDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly { readonly from: string; readonly to: string }[]>([]);
  readonly currencyCode = input('');
  readonly marks = input<readonly CpChartMark[]>([]);
  /** Plot height, px. */
  readonly height = input(180);
  /** Show the per-day table disclosure. */
  readonly table = input(true);

  protected readonly width = WIDTH;
  protected readonly formatDate = formatDate;
  protected readonly formatAmount = formatAmount;

  readonly geometry = computed(() => {
    const days = this.days();
    if (days.length === 0) {
      return null;
    }
    const height = this.height();
    const start = dayIndex(this.from());
    const span = Math.max(1, dayIndex(this.to()) - start);
    const values = days.map((day) => Number(day.expectedBalance.amount) || 0);
    const max = Math.max(0, ...values);
    const min = Math.min(0, ...values);
    const range = max - min || 1;
    const x = (iso: string) => Math.min(WIDTH, Math.max(0, ((dayIndex(iso) - start) / span) * WIDTH));
    const y = (value: number) => PAD_Y + ((max - value) / range) * (height - 2 * PAD_Y);
    const r = (value: number) => Number(value.toFixed(1));

    const points = days.map((day, i) => ({ x: r(x(day.date)), y: r(y(values[i])), date: day.date, negative: day.isNegative }));
    let line = `M ${points[0].x} ${points[0].y}`;
    for (const point of points.slice(1)) {
      line += ` H ${point.x} V ${point.y}`;
    }
    line += ` H ${WIDTH}`;
    const zeroY = r(y(0));
    const area = `${line} V ${height} H ${points[0].x} Z`;
    const dayWidth = WIDTH / span;
    const negatives = this.negativePeriods().map((period) => {
      const left = x(period.from);
      const right = Math.min(WIDTH, x(period.to) + dayWidth);
      return { x: r(left), width: r(Math.max(2, right - left)) };
    });
    const marks = this.marks().map((mark) => {
      const at = points.find((point) => point.date === mark.date) ?? (mark.tone === 'end' ? points[points.length - 1] : mark.tone === 'start' ? points[0] : null);
      const markX = mark.tone === 'end' ? WIDTH : at ? at.x : x(mark.date);
      return { ...mark, left: (markX / WIDTH) * 100, top: at ? (at.y / height) * 100 : 50, label: true };
    });
    // The minimum label wins: a start/end label that would overlap it keeps only its dot (the value stays in the readouts).
    const minMark = marks.find((mark) => mark.tone === 'min');
    if (minMark) {
      for (const mark of marks) {
        if (mark !== minMark && Math.abs(mark.left - minMark.left) < 22) mark.label = false;
      }
    }
    return { height, line, area, zeroY, negatives, points, marks, showZero: min < 0 };
  });

  readonly summary = computed(() => {
    const code = this.currencyCode();
    const marks = this.marks()
      .map((mark) => `${mark.caption} ${mark.text}`)
      .join(', ');
    const negative = this.negativePeriods().length > 0 ? ' Есть периоды с отрицательным остатком.' : '';
    return `Прогноз ожидаемого остатка${code ? ' в ' + code : ''} с ${formatDate(this.from())} по ${formatDate(this.to())}${marks ? ': ' + marks : ''}.${negative} Это план, не факт.`;
  });
}

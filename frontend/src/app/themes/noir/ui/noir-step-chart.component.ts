import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { DashboardForecastChartViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';

type ChartDay = DashboardForecastChartViewModel['days'][number];
type ChartPeriod = DashboardForecastChartViewModel['negativePeriods'][number];

const W = 600;

function dayIndex(date: string): number {
  const [y, m, d] = date.split('-').map(Number);
  return Math.round(Date.UTC(y, m - 1, d) / 86_400_000);
}

function plot(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

interface ChartGeometry {
  readonly line: string;
  readonly area: string;
  readonly zeroY: number | null;
  readonly negative: readonly { readonly x: number; readonly w: number }[];
  readonly min: { readonly x: number; readonly y: number; readonly label: string; readonly anchor: 'start' | 'end' };
  readonly start: { readonly x: number; readonly y: number; readonly label: string };
  readonly end: { readonly x: number; readonly y: number; readonly label: string };
  readonly vLines: readonly number[];
  readonly showStart: boolean;
}

/**
 * Ink step chart on graph paper (Noir «графики — ступенчатая линия на миллиметровке, минимум обведён красным»).
 * The server forecast is plotted as given: the balance holds until the next server point (no interpolation); plot
 * numbers are coordinates only — every label is the server amount string (formatAmount, ADR-0005). A forecast is a
 * plan, not a fact: the area is hatched, never filled solid.
 */
@Component({
  selector: 'nr-step-chart',
  standalone: true,
  template: `
    @if (geometry(); as g) {
      <svg class="nr-chart" [attr.viewBox]="'0 0 ' + W + ' ' + height()" preserveAspectRatio="none" role="img" [attr.aria-label]="label()">
        <defs>
          <pattern [attr.id]="hatchId" width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <line x1="0" y1="0" x2="0" y2="5" stroke="#1a1816" stroke-width="1.1" opacity=".32" />
          </pattern>
          <pattern [attr.id]="redHatchId" width="5" height="5" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <line x1="0" y1="0" x2="0" y2="5" stroke="#9e1f19" stroke-width="1.4" opacity=".45" />
          </pattern>
        </defs>
        @for (x of g.vLines; track x) {
          <line class="nr-chart__grid" [attr.x1]="x" [attr.x2]="x" y1="0" [attr.y2]="height()" />
        }
        @for (area of g.negative; track area.x) {
          <rect [attr.x]="area.x" y="0" [attr.width]="area.w" [attr.height]="height()" [attr.fill]="'url(#' + redHatchId + ')'" />
        }
        <path [attr.d]="g.area" [attr.fill]="'url(#' + hatchId + ')'" />
        @if (g.zeroY !== null) {
          <line class="nr-chart__zero" x1="0" [attr.x2]="W" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
        }
        <path class="nr-chart__line" [attr.d]="g.line" />
        <circle class="nr-chart__dot" [attr.cx]="g.start.x" [attr.cy]="g.start.y" r="3" />
        <ellipse class="nr-chart__min" [attr.cx]="g.min.x" [attr.cy]="g.min.y" rx="15" ry="9" />
      </svg>
      @if (showLabels()) {
        @if (g.showStart) {<span class="nr-chart__lbl nr-chart__lbl--start" [style.top.%]="pct(g.start.y)">{{ g.start.label }}</span>}
        <span
          class="nr-chart__lbl nr-chart__lbl--min"
          [class.is-end]="g.min.anchor === 'end'"
          [style.left.%]="(g.min.x / W) * 100"
          [style.top.%]="pct(g.min.y)"
          >минимум {{ g.min.label }}</span
        >
      }
    }
  `,
  styles: `
    :host {
      position: relative;
      display: block;
      background-image:
        linear-gradient(rgba(26, 24, 22, 0.06) 1px, transparent 1px),
        linear-gradient(90deg, rgba(26, 24, 22, 0.06) 1px, transparent 1px);
      background-size: 20px 20px;
      border: 1px solid var(--nr-rule, #c9bfa9);
    }
    .nr-chart {
      display: block;
      width: 100%;
      height: var(--nr-chart-h, 160px);
      overflow: visible;
    }
    .nr-chart__grid {
      stroke: #c9bfa9;
      stroke-width: 1;
      vector-effect: non-scaling-stroke;
    }
    .nr-chart__zero {
      stroke: #9e1f19;
      stroke-width: 1;
      stroke-dasharray: 4 3;
      vector-effect: non-scaling-stroke;
    }
    .nr-chart__line {
      fill: none;
      stroke: #1a1816;
      stroke-width: 1.8;
      vector-effect: non-scaling-stroke;
    }
    .nr-chart__dot {
      fill: #1a1816;
    }
    .nr-chart__min {
      fill: none;
      stroke: #9e1f19;
      stroke-width: 1.8;
      vector-effect: non-scaling-stroke;
    }
    .nr-chart__lbl {
      position: absolute;
      transform: translateY(-130%);
      padding: 0 3px;
      background: rgba(239, 233, 220, 0.85);
      font: 400 10.5px/1.2 var(--nr-font-type, monospace);
      color: #1a1816;
      white-space: nowrap;
      pointer-events: none;
    }
    .nr-chart__lbl--start {
      left: 4px;
    }
    .nr-chart__lbl--min {
      transform: translate(-100%, -50%);
      margin-left: -20px;
      font: italic 400 12.5px/1.2 var(--nr-font-head, serif);
      color: #9e1f19;
    }
    .nr-chart__lbl--min:not(.is-end) {
      transform: translate(0, -50%);
      margin-left: 20px;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirStepChartComponent {
  private static seq = 0;
  protected readonly W = W;
  protected readonly hatchId = `nr-hatch-${++NoirStepChartComponent.seq}`;
  protected readonly redHatchId = `nr-rhatch-${NoirStepChartComponent.seq}`;

  readonly days = input.required<readonly ChartDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly ChartPeriod[]>([]);
  readonly currencyCode = input<string | null>(null);
  readonly height = input(160);
  readonly showLabels = input(true);
  /** Accessible summary (texts of the view model). */
  readonly label = input('График ожидаемого остатка');

  protected pct(y: number): number {
    return (y / this.height()) * 100;
  }

  protected readonly geometry = computed<ChartGeometry | null>(() => {
    const days = this.days();
    if (days.length === 0) {
      return null;
    }
    const h = this.height();
    const pad = 16;
    const first = dayIndex(this.from());
    const span = Math.max(1, dayIndex(this.to()) - first);
    const x = (date: string) => Math.min(W, Math.max(0, ((dayIndex(date) - first) / span) * W));
    const values = days.map((day) => plot(day.expectedBalance.amount));
    const hasNegative = values.some((value) => value < 0);
    const max = Math.max(...values);
    const min = hasNegative ? Math.min(...values) : Math.min(...values) - (max - Math.min(...values)) * 0.25;
    const top = Math.max(max, hasNegative ? 0 : max);
    const range = top - min || 1;
    const y = (value: number) => Number((pad + ((top - value) / range) * (h - 2 * pad)).toFixed(1));
    const points = days.map((day, index) => ({ x: Number(x(day.date).toFixed(1)), y: y(values[index]) }));

    let line = `M ${points[0].x} ${points[0].y}`;
    for (const point of points.slice(1)) {
      line += ` H ${point.x} V ${point.y}`;
    }
    line += ` H ${W}`;
    const area = `${line} V ${h} H ${points[0].x} Z`;
    const dayW = W / span;
    const negative = this.negativePeriods().map((period) => {
      const start = x(period.from);
      return { x: start, w: Math.max(2, Math.min(W, x(period.to) + dayW) - start) };
    });
    const minIndex = values.indexOf(Math.min(...values));
    const code = this.currencyCode();
    const minPoint = points[minIndex];
    const lastValueIndex = values.length - 1;
    const vLines = Array.from({ length: 5 }, (_, i) => Math.round(((i + 1) * W) / 6));
    return {
      line,
      area,
      zeroY: hasNegative ? y(0) : null,
      negative,
      min: {
        // A step holds the value until the next point: circle the middle of the lowest step.
        x: Math.min(W - 16, (minPoint.x + (points[minIndex + 1]?.x ?? W)) / 2),
        y: minPoint.y,
        label: `${formatAmount(days[minIndex].expectedBalance.amount, code)}${code ? ' ' + code : ''}`,
        anchor: minPoint.x > W * 0.55 ? 'end' : 'start',
      },
      start: { x: points[0].x, y: points[0].y, label: `${formatAmount(days[0].expectedBalance.amount, code)}${code ? ' ' + code : ''}` },
      end: { x: W, y: points[lastValueIndex].y, label: formatAmount(days[lastValueIndex].expectedBalance.amount, code) },
      vLines,
      showStart: Math.abs(points[0].y - minPoint.y) > 24 || minPoint.x - points[0].x > 180,
    };
  });
}

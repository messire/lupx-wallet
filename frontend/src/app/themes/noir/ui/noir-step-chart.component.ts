import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { StepChartDay, StepChartPeriod, domainFittedAbove, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';

/** A server point (forecast day, a day of the financial plan trajectory): only the date and the expected balance. */
type ChartDay = StepChartDay;
type ChartPeriod = StepChartPeriod;

const W = 600;

interface ChartGeometry {
  readonly line: string;
  readonly area: string;
  readonly zeroY: number | null;
  readonly negative: readonly { readonly x: number; readonly w: number }[];
  readonly min: { readonly x: number; readonly y: number; readonly label: string; readonly anchor: 'start' | 'end' } | null;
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
/** The circled minimum: the middle of the lowest step; its label goes to the side with more room (never past the chart). */
function minMark(point: { x: number; y: number }, nextX: number, label: string) {
  const x = Math.min(W - 16, (point.x + nextX) / 2);
  return { x, y: point.y, label, anchor: x > W * 0.5 ? ('end' as const) : ('start' as const) };
}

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
        @if (g.min; as m) {
          <ellipse class="nr-chart__min" [attr.cx]="m.x" [attr.cy]="m.y" rx="15" ry="9" />
        }
      </svg>
      @if (showLabels()) {
        @if (g.showStart) {<span class="nr-chart__lbl nr-chart__lbl--start" [style.top.%]="pct(g.start.y)">{{ g.start.label }}</span>}
        @if (g.min; as m) {
          <span
            class="nr-chart__lbl nr-chart__lbl--min"
            [class.is-end]="m.anchor === 'end'"
            [style.left.%]="(m.x / W) * 100"
            [style.top.%]="pct(m.y)"
            >минимум {{ m.label }}</span
          >
        }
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
      /* A label never widens the page (the chart holds labels of any length). */
      overflow-x: clip;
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
  /** Server `minBalanceDate`: the only place of the circled minimum (none without it). */
  readonly minDate = input<string | null>(null);
  readonly height = input(160);
  readonly showLabels = input(true);
  /** Accessible summary (texts of the view model). */
  readonly label = input('График ожидаемого остатка');

  protected pct(y: number): number {
    return (y / this.height()) * 100;
  }

  protected readonly geometry = computed<ChartGeometry | null>(() => {
    const days = this.days();
    const h = this.height();
    const chart = stepChartGeometry(
      { days, from: this.from(), to: this.to(), negativePeriods: this.negativePeriods(), minBalanceDate: this.minDate() },
      { width: W, height: h, padTop: 16, padBottom: 16, domain: domainFittedAbove(0.25, true) },
    );
    if (!chart) {
      return null;
    }
    const points = chart.points;
    const code = this.currencyCode();
    const withCode = (amount: string) => `${formatAmount(amount, code)}${code ? ' ' + code : ''}`;
    // The minimum is the server's `minBalanceDate` only (none without it).
    const minPoint = chart.minPoint;
    const last = points[points.length - 1];
    const vLines = Array.from({ length: 5 }, (_, i) => Math.round(((i + 1) * W) / 6));
    return {
      line: chart.linePath,
      area: chart.areaTo(h),
      zeroY: chart.low < 0 ? chart.zeroY : null,
      negative: chart.negativeAreas.map((area) => ({ x: area.x, w: area.width })),
      min: minPoint ? minMark(minPoint, points[minPoint.index + 1]?.x ?? W, withCode(days[minPoint.index].expectedBalance.amount)) : null,
      start: { x: points[0].x, y: points[0].y, label: withCode(days[0].expectedBalance.amount) },
      end: { x: W, y: last.y, label: formatAmount(days[last.index].expectedBalance.amount, code) },
      vLines,
      showStart: !minPoint || Math.abs(points[0].y - minPoint.y) > 24 || minPoint.x - points[0].x > 180,
    };
  });
}

import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { domainFittedAbove, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import { DashboardForecastChartViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';

type ForecastDay = DashboardForecastChartViewModel['days'][number];
type NegativePeriod = DashboardForecastChartViewModel['negativePeriods'][number];

const W = 600;
const PAD_TOP = 14;
const PAD_BOTTOM = 10;

/** «2026-12-21» → «21.12» (text of the server date, no calendar maths). */
export function shortDate(iso: string): string {
  const [, month, day] = iso.split('-');
  return day && month ? `${day}.${month}` : iso;
}

interface Geometry {
  readonly line: string;
  readonly area: string;
  readonly zeroY: number | null;
  readonly negative: readonly { x: number; width: number }[];
  readonly end: { x: number; y: number };
  readonly min: { x: number; y: number; label: string; date: string; anchor: 'start' | 'end' } | null;
  readonly maxLabel: string;
  readonly minLabel: string;
}

/**
 * The oracle's step chart (rpg.md «Аналитика: ступенчатый прогноз с минимумом»): the server forecast as it came —
 * the expected balance holds until the next server day (no interpolation), gold line over a dark fill, the minimum as
 * a diamond, negative periods in red. Labels are server strings; numbers are plot coordinates only. A plan, not a fact.
 */
@Component({
  selector: 'rpg-step-chart',
  standalone: true,
  template: `
    @if (geometry(); as g) {
      <svg class="rpg-chart" [attr.viewBox]="'0 0 ' + width + ' ' + height()" preserveAspectRatio="none" [style.height.px]="height()" role="img" [attr.aria-label]="summary()">
        <defs>
          <linearGradient id="rpg-chart-fill" x1="0" x2="0" y1="0" y2="1">
            <stop offset="0" stop-color="#e0b660" stop-opacity=".22" />
            <stop offset="1" stop-color="#e0b660" stop-opacity="0" />
          </linearGradient>
        </defs>
        @for (y of grid(); track $index) {
          <line class="rpg-chart__grid" x1="0" [attr.x2]="width" [attr.y1]="y" [attr.y2]="y" />
        }
        @for (area of g.negative; track $index) {
          <rect class="rpg-chart__neg" [attr.x]="area.x" y="0" [attr.width]="area.width" [attr.height]="height()" />
        }
        <path class="rpg-chart__area" [attr.d]="g.area" />
        @if (g.zeroY !== null) {
          <line class="rpg-chart__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
        }
        <path class="rpg-chart__line" [attr.d]="g.line" vector-effect="non-scaling-stroke" />
        @if (g.min; as m) {
          <line class="rpg-chart__min-line" [attr.x1]="m.x" [attr.x2]="m.x" y1="0" [attr.y2]="height()" vector-effect="non-scaling-stroke" />
        }
      </svg>
      <div class="rpg-chart__overlay" aria-hidden="true">
        @if (g.min; as m) {
          <span class="rpg-chart__mk" [style.left.%]="(m.x / width) * 100" [style.top.%]="(m.y / height()) * 100"></span>
          <span class="rpg-chart__mk-label" [class.is-end]="m.anchor === 'end'" [style.left.%]="(m.x / width) * 100" [style.top.%]="(m.y / height()) * 100"
            >минимум · {{ m.date }}</span
          >
        }
        <span class="rpg-chart__end" [style.left.%]="(g.end.x / width) * 100" [style.top.%]="(g.end.y / height()) * 100"></span>
      </div>
      <div class="rpg-chart__axis" aria-hidden="true">
        <span>{{ fromText() }}</span>
        <span>{{ toText() }}</span>
      </div>
    }
  `,
  styles: `
    :host {
      position: relative;
      display: block;
    }
    .rpg-chart {
      display: block;
      width: 100%;
      overflow: visible;
    }
    .rpg-chart__grid {
      stroke: rgba(224, 182, 96, 0.12);
      stroke-dasharray: 2 4;
      vector-effect: non-scaling-stroke;
    }
    .rpg-chart__neg {
      fill: rgba(255, 140, 124, 0.16);
    }
    .rpg-chart__area {
      fill: url(#rpg-chart-fill);
    }
    .rpg-chart__zero {
      stroke: var(--lw-danger);
      stroke-dasharray: 4 4;
      vector-effect: non-scaling-stroke;
    }
    .rpg-chart__line {
      fill: none;
      stroke: var(--rpg-gold-hi);
      stroke-width: 2.2;
    }
    .rpg-chart__min-line {
      stroke: var(--lw-warning);
      stroke-dasharray: 3 3;
      stroke-width: 1;
    }
    .rpg-chart__overlay {
      position: absolute;
      inset: 0 0 22px;
      pointer-events: none;
    }
    .rpg-chart__mk,
    .rpg-chart__end {
      position: absolute;
      width: 10px;
      height: 10px;
      margin: -5px 0 0 -5px;
      transform: rotate(45deg);
      background: var(--lw-warning);
      box-shadow: 0 0 0 1.5px #1a1205;
    }
    .rpg-chart__end {
      border-radius: 50%;
      background: var(--lw-bg);
      box-shadow: inset 0 0 0 2px var(--rpg-gold-hi);
    }
    .rpg-chart__mk-label {
      position: absolute;
      margin: -24px 0 0 8px;
      font-size: 12px;
      font-weight: 700;
      color: var(--lw-warning);
      white-space: nowrap;
      padding: 1px 6px;
      border-radius: 3px;
      background: rgba(11, 12, 24, 0.86);
      box-shadow: inset 0 0 0 1px rgba(244, 189, 82, 0.35);
    }
    .rpg-chart__mk-label.is-end {
      transform: translateX(-100%);
      margin-left: -8px;
    }
    .rpg-chart__axis {
      display: flex;
      justify-content: space-between;
      margin-top: 6px;
      font-size: 12px;
      color: var(--lw-text-muted);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgStepChartComponent {
  readonly days = input.required<readonly ForecastDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly NegativePeriod[]>([]);
  /** Server `minBalanceDate`: the only place of the minimum marker (none without it). */
  readonly minDate = input<string | null>(null);
  readonly currencyCode = input('');
  readonly height = input(180);

  protected readonly width = W;

  readonly fromText = computed(() => shortDate(this.from()));
  readonly toText = computed(() => shortDate(this.to()));

  readonly grid = computed(() => {
    const h = this.height();
    return [0.25, 0.5, 0.75].map((share) => Math.round(h * share));
  });

  readonly geometry = computed<Geometry | null>(() => {
    const days = this.days();
    const h = this.height();
    const chart = stepChartGeometry(
      { days, from: this.from(), to: this.to(), negativePeriods: this.negativePeriods(), minBalanceDate: this.minDate() },
      { width: W, height: h, padTop: PAD_TOP, padBottom: PAD_BOTTOM, domain: domainFittedAbove(0.35) },
    );
    if (!chart) {
      return null;
    }
    const code = this.currencyCode() || null;
    const last = chart.points[chart.points.length - 1];
    // The minimum is the server's date only; not marked when it is today (the start of the line).
    const min = chart.minPoint && chart.minPoint.index > 0 ? chart.minPoint : null;
    return {
      line: chart.linePath,
      area: chart.areaTo(h),
      zeroY: chart.low < 0 ? chart.zeroY : null,
      negative: chart.negativeAreas,
      end: { x: W, y: last.y },
      min: min
        ? { x: min.x, y: min.y, label: formatAmount(days[min.index].expectedBalance.amount, code), date: shortDate(min.date), anchor: min.x > W * 0.7 ? 'end' : 'start' }
        : null,
      maxLabel: formatAmount(days[chart.highest.index].expectedBalance.amount, code),
      minLabel: formatAmount(days[chart.lowest.index].expectedBalance.amount, code),
    };
  });

  readonly summary = computed(() => {
    const g = this.geometry();
    if (!g) {
      return 'Нет данных для графика прогноза';
    }
    const code = this.currencyCode();
    const negative = this.negativePeriods().length > 0 ? ' Есть периоды с отрицательным остатком.' : '';
    return `Прогноз, ступенчатый график ожидаемого остатка с ${this.fromText()} по ${this.toText()}: максимум ${g.maxLabel} ${code}, минимум ${g.minLabel} ${code}.${negative}`;
  });
}

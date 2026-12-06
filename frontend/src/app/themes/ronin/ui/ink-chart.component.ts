import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { daysBetween, inkStepChart } from './ink';

let nextGradientId = 0;

/** Server forecast point as both forecast view models carry it. */
export interface InkChartDay {
  readonly date: string;
  readonly expectedBalance: { readonly amount: string };
  /** Absent in the financial-plan forecast (dashboard.forecast): the column is then not shown. */
  readonly netChange?: { readonly amount: string };
  readonly isNegative: boolean;
}

/** `yyyy-mm-dd` → `dd.mm` (text only). */
export function shortDate(iso: string): string {
  const [, month, day] = iso.split('-');
  return day && month ? `${day}.${month}` : iso;
}

/**
 * Ronin forecast chart: a step line in ink over a light ink wash, the server's minimum (`minBalanceDate`) as a
 * vermilion seal dot with the server's own minimum text, negative periods shaded with shu. A plan, not a fact: the caller labels it so. The SVG
 * is summarised by `summary`; with `table` a per-day table under a disclosure gives the exact amounts.
 */
@Component({
  selector: 'rn-ink-chart',
  standalone: true,
  template: `
    @if (geometry(); as chart) {
      <figure class="ink-chart">
        <div class="ink-chart__plot">
          <svg [attr.viewBox]="'0 0 ' + chart.width + ' ' + chart.height" preserveAspectRatio="none" role="img" [attr.aria-label]="summary()">
            <defs>
              <linearGradient [attr.id]="gradientId" x1="0" x2="0" y1="0" y2="1">
                <stop offset="0" stop-color="#1c1a17" stop-opacity=".16" />
                <stop offset="1" stop-color="#1c1a17" stop-opacity="0" />
              </linearGradient>
            </defs>
            @for (area of chart.negativeAreas; track area.x) {
              <rect class="ink-chart__negative" [attr.x]="area.x" y="0" [attr.width]="area.width" [attr.height]="chart.height" />
            }
            <line class="ink-chart__grid" x1="0" [attr.x2]="chart.width" [attr.y1]="chart.max.y" [attr.y2]="chart.max.y" />
            <line class="ink-chart__grid" x1="0" [attr.x2]="chart.width" [attr.y1]="chart.min.y" [attr.y2]="chart.min.y" />
            @if (chart.zeroY !== null) {
              <line class="ink-chart__zero" x1="0" [attr.x2]="chart.width" [attr.y1]="chart.zeroY" [attr.y2]="chart.zeroY" />
            }
            @if (firstNegativeX(); as negativeX) {
              <line class="ink-chart__first-negative forecast-chart__first-negative" [attr.x1]="negativeX" [attr.x2]="negativeX" y1="0" [attr.y2]="chart.height" />
            }
            <path [attr.d]="chart.wash" [attr.fill]="'url(#' + gradientId + ')'" />
            <path class="ink-chart__line" [attr.d]="chart.line" />
          </svg>
          <!-- The minimum mark is HTML over the plot, so it stays round in the stretched viewBox. -->
          @if (chart.minMark; as mark) {
            <span class="ink-chart__min" [style.left.%]="(mark.x / chart.width) * 100" [style.top.%]="(mark.y / chart.height) * 100" aria-hidden="true">
              <span class="ink-chart__dot"></span>
              <span class="ink-chart__min-label" [class.is-right]="mark.x / chart.width > 0.7" [class.is-left]="mark.x / chart.width < 0.2">минимум {{ minText() }}</span>
            </span>
          }
          <span class="ink-chart__tick" [style.top.%]="(chart.max.y / chart.height) * 100" aria-hidden="true">{{ maxLabel() }}</span>
          @if (chart.max.y !== chart.min.y) {
            <span class="ink-chart__tick" [style.top.%]="(chart.min.y / chart.height) * 100" aria-hidden="true">{{ minLabel() }}</span>
          }
        </div>
        <div class="ink-chart__axis" aria-hidden="true">
          <span>{{ fromLabel() }}</span>
          <span>{{ toLabel() }}</span>
        </div>
        @if (table()) {
          <details class="ink-chart__table">
            <summary>Таблица прогноза</summary>
            <table>
              <caption class="visually-hidden">Ожидаемый остаток по дням с движениями</caption>
              <thead>
                <tr>
                  <th scope="col">Дата</th>
                  @if (hasNetChange()) {
                    <th scope="col">Изменение</th>
                  }
                  <th scope="col">Остаток</th>
                </tr>
              </thead>
              <tbody>
                @for (day of days(); track day.date) {
                  <tr [class.is-negative]="day.isNegative">
                    <th scope="row">{{ short(day.date) }}</th>
                    @if (hasNetChange()) {
                      <td>{{ money(day.netChange?.amount ?? '') }} {{ currencyCode() }}</td>
                    }
                    <td>
                      {{ money(day.expectedBalance.amount) }} {{ currencyCode() }}
                      @if (day.isNegative) {
                        <span class="ink-chart__flag">ниже нуля</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </details>
        }
      </figure>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .ink-chart {
      margin: 0;
    }
    .ink-chart__plot {
      position: relative;
      height: var(--rn-chart-height, 220px);
      margin-right: 64px;
    }
    svg {
      display: block;
      width: 100%;
      height: 100%;
      overflow: visible;
    }
    .ink-chart__grid {
      stroke: var(--rn-line, #d8cfbd);
      stroke-width: 1;
      vector-effect: non-scaling-stroke;
    }
    .ink-chart__zero {
      stroke: var(--rn-shu, #a82c1c);
      stroke-dasharray: 3 4;
      stroke-width: 1;
      vector-effect: non-scaling-stroke;
    }
    .ink-chart__first-negative {
      stroke: var(--rn-shu, #a82c1c);
      stroke-width: 1.5;
      stroke-dasharray: 4 3;
      vector-effect: non-scaling-stroke;
    }
    .ink-chart__negative {
      fill: rgba(168, 44, 28, 0.1);
    }
    .ink-chart__line {
      fill: none;
      stroke: var(--rn-ink, #1c1a17);
      stroke-width: 2.4;
      stroke-linejoin: round;
      stroke-linecap: round;
      vector-effect: non-scaling-stroke;
    }
    .ink-chart__tick {
      position: absolute;
      left: calc(100% + 8px);
      transform: translateY(-50%);
      color: var(--rn-ink-3, #625c52);
      font-size: 11px;
      white-space: nowrap;
      font-variant-numeric: tabular-nums;
    }
    .ink-chart__min {
      position: absolute;
      width: 0;
      height: 0;
    }
    .ink-chart__dot {
      position: absolute;
      left: -6px;
      top: -6px;
      width: 12px;
      height: 12px;
      border-radius: 50%;
      background: var(--rn-shu, #a82c1c);
      box-shadow: 0 0 0 3px var(--rn-sheet, #faf7f0), 0 0 0 4.2px var(--rn-shu, #a82c1c);
    }
    .ink-chart__min-label {
      position: absolute;
      top: 12px;
      left: 0;
      transform: translateX(-50%);
      color: var(--rn-shu, #a82c1c);
      font-size: 11px;
      font-weight: 600;
      white-space: nowrap;
      background: var(--rn-sheet, #faf7f0);
      padding: 0 3px;
    }
    .ink-chart__min-label.is-right {
      transform: translateX(-100%);
    }
    .ink-chart__min-label.is-left {
      transform: none;
    }
    .ink-chart__axis {
      display: flex;
      justify-content: space-between;
      margin: 22px 64px 0 0;
      color: var(--rn-ink-3, #625c52);
      font-size: 11.5px;
    }
    .ink-chart__table {
      margin-top: 8px;
      font-size: 12.5px;
    }
    .ink-chart__table summary {
      cursor: pointer;
      color: var(--rn-ink-2, #47433c);
      text-decoration: underline;
      text-decoration-color: var(--rn-line-ui, #8a8172);
      text-underline-offset: 3px;
      min-height: 32px;
      display: inline-flex;
      align-items: center;
    }
    .ink-chart__table table {
      width: 100%;
      border-collapse: collapse;
    }
    .ink-chart__table th,
    .ink-chart__table td {
      padding: 5px 6px;
      border-bottom: 1px solid var(--rn-line, #d8cfbd);
      text-align: left;
      font-variant-numeric: tabular-nums;
    }
    .ink-chart__table thead th {
      border-bottom: 1.5px solid var(--rn-ink, #1c1a17);
      color: var(--rn-ink-3, #625c52);
      font-size: 11px;
      letter-spacing: 0.1em;
      text-transform: uppercase;
    }
    .is-negative td {
      color: var(--rn-shu, #a82c1c);
    }
    .ink-chart__flag {
      margin-left: 6px;
      font-weight: 600;
    }
    @media (max-width: 767px) {
      .ink-chart__plot {
        margin-right: 54px;
      }
      .ink-chart__axis {
        margin-right: 54px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninInkChartComponent {
  readonly days = input.required<readonly InkChartDay[]>();
  readonly hasNetChange = computed(() => this.days().every((day) => day.netChange));
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly { from: string; to: string }[]>([]);
  readonly currencyCode = input('');
  /** The server's minimum text («6 220.30 USD»), shown at the server's `minDate`. */
  readonly minText = input.required<string>();
  /** Server `minBalanceDate`: the only place of the minimum seal (none without it). */
  readonly minDate = input<string | null>(null);
  readonly summary = input.required<string>();
  readonly table = input(false);
  /** First date below zero (server), marked with a vertical shu line. */
  readonly firstNegativeDate = input<string | null>(null);

  protected readonly gradientId = `rn-wash-${++nextGradientId}`;
  protected readonly geometry = computed(() => inkStepChart(this.days(), this.from(), this.to(), this.negativePeriods(), 600, 200, this.minDate()));
  protected readonly firstNegativeX = computed(() => {
    const date = this.firstNegativeDate();
    const span = daysBetween(this.from(), this.to());
    if (!date || span <= 0) {
      return null;
    }
    return Math.round((Math.min(span, Math.max(0, daysBetween(this.from(), date))) / span) * 600 * 10) / 10 || 0.5;
  });
  protected readonly fromLabel = computed(() => shortDate(this.from()));
  protected readonly toLabel = computed(() => shortDate(this.to()));
  protected readonly maxLabel = computed(() => this.labelAt('max'));
  protected readonly minLabel = computed(() => this.labelAt('min'));

  protected short = shortDate;

  protected money(amount: string): string {
    return formatAmount(amount, this.currencyCode());
  }

  /** Exact server amount of the highest/lowest point (labels never come from plot numbers). */
  private labelAt(which: 'min' | 'max'): string {
    const chart = this.geometry();
    if (!chart) {
      return '';
    }
    const point = chart[which];
    const day = this.days().find((candidate) => candidate.date === point.date);
    return day ? formatAmount(day.expectedBalance.amount, this.currencyCode()) : '';
  }
}

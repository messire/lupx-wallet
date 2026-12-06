import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { NegativePeriod } from '../../../../data-access/reporting/reporting-api.models';
import { DashboardForecastChartDay } from '../../view-models/dashboard-forecast.view-model';
import { formatAmount } from '@shared/money/money';
import { formatDayMonth } from '../../dashboard.models';
import { stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';

export const CHART_WIDTH = 600;
export const CHART_HEIGHT = 180;
const PADDING_Y = 12;

export interface StepChartGeometry {
  /** Horizontal-then-vertical segments only: the balance holds until the next server point (no interpolation). */
  linePath: string;
  /** The same step line closed to the zero line — a decorative fill. */
  areaPath: string;
  zeroY: number;
  negativeAreas: { x: number; width: number }[];
  points: { x: number; y: number; negative: boolean; date: string }[];
  /** Exact server strings of the highest and lowest expected balance (labels never come from plot numbers). */
  maxLabel: string;
  minLabel: string;
}

export { daysBetween } from '@shared/ui/chart/step-chart-geometry';

/**
 * Step-chart geometry of the server forecast points (02-dashboard.md D05) on the shared `step-chart-geometry`:
 * X — actual dates within [from, to], Y — the expected balance at the end of each server day, held flat until the
 * next one. The zero line is always inside the scale. Numbers are plot coordinates only.
 */
export function buildStepChartGeometry(
  days: readonly DashboardForecastChartDay[],
  from: string,
  to: string,
  negativePeriods: readonly NegativePeriod[],
  currencyCode: string | null = null,
): StepChartGeometry | null {
  const chart = stepChartGeometry({ days, from, to, negativePeriods }, { width: CHART_WIDTH, height: CHART_HEIGHT, padTop: PADDING_Y, padBottom: PADDING_Y });
  if (!chart) {
    return null;
  }
  const zeroY = chart.zeroY ?? 0;
  return {
    linePath: chart.linePath,
    areaPath: chart.areaTo(zeroY),
    zeroY,
    negativeAreas: chart.negativeAreas.map((area) => ({ ...area })),
    points: chart.points.map((point) => ({ x: point.x, y: point.y, negative: point.negative, date: point.date })),
    maxLabel: formatAmount(days[chart.highest.index].expectedBalance.amount, currencyCode),
    minLabel: formatAmount(days[chart.lowest.index].expectedBalance.amount, currencyCode),
  };
}

/**
 * Dashboard-local SVG step chart of the 1-month cash-flow forecast (D05). The SVG is described by an aria-label
 * summary; the per-day table under a disclosure is the accessible alternative with exact amounts.
 */
@Component({
  selector: 'app-forecast-step-chart',
  standalone: true,
  templateUrl: './forecast-step-chart.component.html',
  styleUrl: './forecast-step-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForecastStepChartComponent {
  readonly days = input.required<readonly DashboardForecastChartDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly NegativePeriod[]>([]);
  readonly currencyCode = input('');

  protected readonly width = CHART_WIDTH;
  protected readonly height = CHART_HEIGHT;
  protected readonly formatDayMonth = formatDayMonth;
  protected readonly formatAmount = formatAmount;

  readonly geometry = computed(() => buildStepChartGeometry(this.days(), this.from(), this.to(), this.negativePeriods(), this.currencyCode()));

  readonly summary = computed(() => {
    const geometry = this.geometry();
    if (!geometry) {
      return 'Нет данных для графика прогноза';
    }
    const code = this.currencyCode();
    const negative = this.negativePeriods().length > 0 ? ' Есть периоды с отрицательным остатком.' : '';
    return `Ступенчатый график ожидаемого остатка с ${formatDayMonth(this.from())} по ${formatDayMonth(this.to())}: максимум ${geometry.maxLabel} ${code}, минимум ${geometry.minLabel} ${code}.${negative}`;
  });
}

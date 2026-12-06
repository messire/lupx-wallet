import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ForecastDay, NegativePeriod } from '../../../../data-access/reporting/reporting-api.models';
import { formatAmount } from '@shared/money/money';
import { formatDayMonth, toPlotValue } from '../../dashboard.models';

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

/** Whole days between two ISO dates (UTC). */
export function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

/**
 * Step-chart geometry of the server forecast points (02-dashboard.md D05): X — actual dates within [from, to],
 * Y — the expected balance at the end of each server day, held flat until the next one. The zero line is always
 * inside the scale. Numbers are plot coordinates only.
 */
export function buildStepChartGeometry(
  days: readonly ForecastDay[],
  from: string,
  to: string,
  negativePeriods: readonly NegativePeriod[],
  currencyCode: string | null = null,
): StepChartGeometry | null {
  if (days.length === 0) {
    return null;
  }
  const span = Math.max(1, daysBetween(from, to));
  const values = days.map((day) => toPlotValue(day.expectedBalance.amount));
  const max = Math.max(0, ...values);
  const min = Math.min(0, ...values);
  const range = max - min || 1;
  const x = (date: string) => clamp((daysBetween(from, date) / span) * CHART_WIDTH, 0, CHART_WIDTH);
  const y = (value: number) => PADDING_Y + ((max - value) / range) * (CHART_HEIGHT - 2 * PADDING_Y);
  const round = (value: number) => Number(value.toFixed(1));

  const points = days.map((day, index) => ({
    x: round(x(day.date)),
    y: round(y(values[index])),
    negative: day.isNegative,
    date: day.date,
  }));
  let linePath = `M ${points[0].x} ${points[0].y}`;
  for (const point of points.slice(1)) {
    linePath += ` H ${point.x} V ${point.y}`;
  }
  linePath += ` H ${CHART_WIDTH}`;
  const zeroY = round(y(0));
  const areaPath = `${linePath} V ${zeroY} H ${points[0].x} Z`;

  const dayWidth = CHART_WIDTH / span;
  const negativeAreas = negativePeriods.map((period) => {
    const start = x(period.from);
    // `to` is inclusive — the area covers the whole last day.
    const end = Math.min(CHART_WIDTH, x(period.to) + dayWidth);
    return { x: round(start), width: round(Math.max(2, end - start)) };
  });

  const maxDay = days[values.indexOf(Math.max(...values))];
  const minDay = days[values.indexOf(Math.min(...values))];
  return {
    linePath,
    areaPath,
    zeroY,
    negativeAreas,
    points,
    maxLabel: formatAmount(maxDay.expectedBalance.amount, currencyCode),
    minLabel: formatAmount(minDay.expectedBalance.amount, currencyCode),
  };
}

function clamp(value: number, low: number, high: number): number {
  return Math.min(high, Math.max(low, value));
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
  readonly days = input.required<readonly ForecastDay[]>();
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

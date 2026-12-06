import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ForecastDay, NegativePeriod } from '../../../../data-access/reporting/reporting-api.models';
import { formatAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { amountToPlotValue } from '../../reporting.models';

export const CHART_WIDTH = 1000;
export const CHART_HEIGHT = 240;
const PADDING_Y = 16;

export interface ForecastChartGeometry {
  /** Horizontal-then-vertical segments only: the balance holds until the next server day (no interpolation). */
  linePath: string;
  /** The same step line closed to the zero line — a decorative fill. */
  areaPath: string;
  zeroY: number;
  /** Zero line position in % of the chart height (for the HTML axis label next to the SVG). */
  zeroPercent: number;
  negativeAreas: { x: number; width: number }[];
  points: { x: number; y: number; negative: boolean; date: string }[];
  /** Exact server strings of the highest and lowest expected balance (labels never come from plot numbers). */
  maxLabel: string;
  minLabel: string;
  /** Exact labels of the scale edges: the scale always contains zero, so an edge is either an extreme or "0". */
  topLabel: string;
  bottomLabel: string;
  /** Marker of the server's minimum (minBalanceDate) — null when that date is not among the days. */
  minMarker: { x: number; y: number } | null;
  /** X of the first date with a negative balance (server firstNegativeDate), or null. */
  firstNegativeX: number | null;
}

/** Whole days between two ISO dates (UTC, no time-zone drift). */
export function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

/**
 * Step-chart geometry of the expected balance (03 §3.6 «Прогноз», A13): X — server dates within [from, to], Y — the
 * expected balance at the end of each server day, held flat until the next one; the zero line is always inside the
 * scale; negative periods (inclusive `to`) are shaded. Exact amounts stay strings for every label (ADR-0005); numbers
 * are only plot coordinates.
 */
export function buildForecastGeometry(
  days: readonly ForecastDay[],
  from: string,
  to: string,
  negativePeriods: readonly NegativePeriod[],
  markers: { minBalanceDate?: string | null; firstNegativeDate?: string | null } = {},
  currencyCode: string | null = null,
): ForecastChartGeometry | null {
  if (days.length === 0) {
    return null;
  }
  const span = Math.max(1, daysBetween(from, to));
  const values = days.map((day) => amountToPlotValue(day.expectedBalance.amount));
  const max = Math.max(0, ...values);
  const min = Math.min(0, ...values);
  const range = max - min || 1;
  const x = (date: string) => Math.min(CHART_WIDTH, Math.max(0, (daysBetween(from, date) / span) * CHART_WIDTH));
  const y = (value: number) => PADDING_Y + ((max - value) / range) * (CHART_HEIGHT - 2 * PADDING_Y);
  const round = (value: number) => Number(value.toFixed(1));

  const points = days.map((day, index) => ({ x: round(x(day.date)), y: round(y(values[index])), negative: day.isNegative, date: day.date }));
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

  const maxIndex = values.indexOf(Math.max(...values));
  const minIndex = values.indexOf(Math.min(...values));
  const maxLabel = formatAmount(days[maxIndex].expectedBalance.amount, currencyCode);
  const minLabel = formatAmount(days[minIndex].expectedBalance.amount, currencyCode);
  const minPoint = markers.minBalanceDate ? points.find((point) => point.date === markers.minBalanceDate) : undefined;

  return {
    linePath,
    areaPath,
    zeroY,
    zeroPercent: round((zeroY / CHART_HEIGHT) * 100),
    negativeAreas,
    points,
    maxLabel,
    minLabel,
    topLabel: values[maxIndex] > 0 ? maxLabel : '0',
    bottomLabel: values[minIndex] < 0 ? minLabel : '0',
    minMarker: minPoint ? { x: minPoint.x, y: minPoint.y } : null,
    firstNegativeX: markers.firstNegativeDate ? round(x(markers.firstNegativeDate)) : null,
  };
}

/** Middle date of the range for the X axis ("from — middle — to"). */
export function middleDate(from: string, to: string): string {
  const [fy, fm, fd] = from.split('-').map(Number);
  const middle = new Date(Date.UTC(fy, fm - 1, fd) + Math.floor(daysBetween(from, to) / 2) * 86_400_000);
  return middle.toISOString().slice(0, 10);
}

/** Expected balance over the forecast horizon as an SVG step chart (#10); the day table is its text alternative. */
@Component({
  selector: 'app-forecast-chart',
  standalone: true,
  templateUrl: './forecast-chart.component.html',
  styleUrl: './forecast-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForecastChartComponent {
  readonly days = input.required<readonly ForecastDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly NegativePeriod[]>([]);
  readonly currencyCode = input('');
  /** Server minimum date (CashFlowForecast.minBalanceDate) — marked on the line. */
  readonly minBalanceDate = input<string | null>(null);
  /** Server first negative date (CashFlowForecast.firstNegativeDate) — a vertical marker. */
  readonly firstNegativeDate = input<string | null>(null);

  protected readonly width = CHART_WIDTH;
  protected readonly height = CHART_HEIGHT;
  protected readonly formatDate = formatDateText;

  readonly geometry = computed(() =>
    buildForecastGeometry(this.days(), this.from(), this.to(), this.negativePeriods(), {
      minBalanceDate: this.minBalanceDate(),
      firstNegativeDate: this.firstNegativeDate(),
    }, this.currencyCode()),
  );

  readonly middle = computed(() => middleDate(this.from(), this.to()));

  /** The zero label is hidden when it would sit on top of an edge label. */
  readonly showZeroLabel = computed(() => {
    const geometry = this.geometry();
    return !!geometry && geometry.zeroPercent > 12 && geometry.zeroPercent < 88;
  });

  readonly summary = computed(() => {
    const geometry = this.geometry();
    if (!geometry) {
      return 'Нет данных для графика';
    }
    const code = this.currencyCode();
    const negative = this.negativePeriods().length > 0
      ? ` Есть периоды с отрицательным остатком, первый — с ${formatDateText(this.firstNegativeDate() ?? this.negativePeriods()[0].from)}.`
      : ' Отрицательного остатка не ожидается.';
    return `Ступенчатый график ожидаемого остатка с ${formatDateText(this.from())} по ${formatDateText(this.to())}: максимум ${geometry.maxLabel} ${code}, минимум ${geometry.minLabel} ${code}.${negative} Точные значения — в таблице движений ниже.`;
  });
}

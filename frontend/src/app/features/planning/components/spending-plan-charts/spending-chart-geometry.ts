import { plotValue } from '@shared/ui/chart/step-chart-geometry';
import { SpendingChartDayViewModel } from '../../view-models/spending-plan-detail.view-model';

/**
 * Geometry of the four spending plan charts (issue #67, ADR-0019 §11). Server amounts are parsed to numbers ONLY as
 * plot coordinates (ADR-0005, like the forecast charts); nothing shown as text comes from them. One band per day;
 * the Y scale contains zero, except the dynamic limit chart (zoomed to the limits — the zero line is then off-chart).
 */

export const CHART_WIDTH = 1000;
export const CHART_HEIGHT = 160;
const PAD = 8;

export type SpendingChartKind = 'daily' | 'cumulative' | 'dynamic' | 'deviation';

export interface ChartBar {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
  /** `plan` / `actual`; for the deviation chart `saving` / `overspend`. */
  readonly kind: 'plan' | 'actual' | 'saving' | 'overspend';
  readonly state: SpendingChartDayViewModel['state'];
}

export interface SpendingChartGeometry {
  readonly bars: readonly ChartBar[];
  /** Paths of the lines: `a` — the plan/reference/cumulative deviation, `b` — the actual/dynamic. */
  readonly lineA: string;
  readonly lineB: string;
  readonly zeroY: number;
  /** Start X of the future days (hatched), null when there are none. */
  readonly futureX: number | null;
  /** Band of the current day, null when there is none. */
  readonly today: { readonly x: number; readonly width: number } | null;
}

function value(amount: string | null): number | null {
  return amount === null ? null : plotValue(amount);
}

/** A polyline through the band centres; a null value breaks the line. */
function path(points: readonly (readonly [number, number] | null)[]): string {
  let d = '';
  let open = false;
  for (const point of points) {
    if (!point) {
      open = false;
      continue;
    }
    d += `${open ? 'L' : 'M'} ${point[0].toFixed(1)} ${point[1].toFixed(1)} `;
    open = true;
  }
  return d.trim();
}

export function spendingChartGeometry(kind: SpendingChartKind, days: readonly SpendingChartDayViewModel[], dailyLimit: string): SpendingChartGeometry | null {
  if (days.length === 0) {
    return null;
  }
  const limit = plotValue(dailyLimit);
  const series: (number | null)[] = [];
  for (const day of days) {
    switch (kind) {
      case 'daily':
        series.push(value(day.plan), value(day.actual));
        break;
      case 'cumulative':
        series.push(value(day.plannedCumulative), value(day.actualCumulative));
        break;
      case 'dynamic':
        series.push(value(day.dynamicLimit), limit);
        break;
      case 'deviation':
        series.push(value(day.dailyDeviation), value(day.cumulativeDeviation));
        break;
    }
  }
  const numbers = series.filter((item): item is number => item !== null && Number.isFinite(item));
  // The limits stay near the original one: their chart is zoomed to the values (with air), the others contain zero.
  const fitted = kind === 'dynamic';
  const min = Math.min(...numbers);
  const max = Math.max(...numbers);
  const air = fitted ? Math.max((max - min) * 0.25, Math.abs(max) * 0.05, 1) : 0;
  const low = fitted ? min - air : Math.min(0, min);
  const high = fitted ? max + air : Math.max(0, max);
  const span = high - low || 1;
  const y = (amount: number) => PAD + ((high - amount) / span) * (CHART_HEIGHT - 2 * PAD);
  const band = CHART_WIDTH / days.length;
  const centre = (index: number) => index * band + band / 2;
  const zeroY = y(0);

  const bars: ChartBar[] = [];
  const bar = (index: number, amount: number | null, offset: number, width: number, kindOf: ChartBar['kind'], state: ChartBar['state']) => {
    if (amount === null) {
      return;
    }
    const top = Math.min(y(amount), zeroY);
    bars.push({ x: index * band + offset, y: top, width, height: Math.max(Math.abs(y(amount) - zeroY), amount === 0 ? 0 : 1), kind: kindOf, state });
  };

  let lineA = '';
  let lineB = '';
  switch (kind) {
    case 'daily': {
      const width = Math.max(band * 0.36, 0.5);
      days.forEach((day, index) => {
        bar(index, value(day.plan), band * 0.12, width, 'plan', day.state);
        bar(index, value(day.actual), band * 0.52, width, 'actual', day.state);
      });
      break;
    }
    case 'cumulative':
      lineA = path(days.map((day, index) => [centre(index), y(plotValue(day.plannedCumulative))]));
      lineB = path(days.map((day, index) => (day.actualCumulative === null ? null : [centre(index), y(plotValue(day.actualCumulative))])));
      break;
    case 'dynamic':
      lineA = `M 0 ${y(limit).toFixed(1)} L ${CHART_WIDTH} ${y(limit).toFixed(1)}`;
      lineB = path(days.map((day, index) => (day.dynamicLimit === null ? null : [centre(index), y(plotValue(day.dynamicLimit))])));
      break;
    case 'deviation': {
      const width = Math.max(band * 0.6, 0.5);
      days.forEach((day, index) => {
        const amount = value(day.dailyDeviation);
        bar(index, amount, band * 0.2, width, amount !== null && amount < 0 ? 'overspend' : 'saving', day.state);
      });
      lineA = path(days.map((day, index) => (day.cumulativeDeviation === null ? null : [centre(index), y(plotValue(day.cumulativeDeviation))])));
      break;
    }
  }

  const futureIndex = days.findIndex((day) => day.state === 'Future');
  const todayIndex = days.findIndex((day) => day.state === 'Current');
  return {
    bars,
    lineA,
    lineB,
    zeroY,
    futureX: futureIndex < 0 ? null : futureIndex * band,
    today: todayIndex < 0 ? null : { x: todayIndex * band, width: band },
  };
}

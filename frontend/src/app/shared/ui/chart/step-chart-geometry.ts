/**
 * Geometry of the expected-balance step chart (forecast), shared by the default renderers and every theme chart
 * (review RECOMMENDED-2, CRITICAL-5). Pure functions, no Angular.
 *
 * Rules (ADR-0005, issue #53 §1): the server forecast is plotted as it came — the balance holds until the next server
 * day (horizontal then vertical segments, no interpolation). Amounts are parsed to numbers ONLY as plot coordinates;
 * no label, sum or comparison shown to the user comes from them. The minimum is the server's `minBalanceDate` — the
 * client never searches for it; a chart without that date shows no minimum marker. Scale edges (lowest/highest plotted
 * value) are geometry, not a financial figure.
 */

/** A server forecast day (structurally `ForecastDay`). */
export interface StepChartDay {
  readonly date: string;
  readonly expectedBalance: { readonly amount: string };
  readonly isNegative?: boolean;
}

/** A server negative period, `to` inclusive (structurally `NegativePeriod`). */
export interface StepChartPeriod {
  readonly from: string;
  readonly to: string;
}

export interface StepChartData {
  readonly days: readonly StepChartDay[];
  readonly from: string;
  readonly to: string;
  readonly negativePeriods?: readonly StepChartPeriod[];
  /** Server `minBalanceDate`; the minimum marker is placed only on this date. */
  readonly minBalanceDate?: string | null;
  /** Server `firstNegativeDate`. */
  readonly firstNegativeDate?: string | null;
}

/** Value domain `[low, high]` of the Y scale from the plotted extremes. */
export type StepChartDomain = (min: number, max: number) => readonly [low: number, high: number];

/** The scale always contains zero (default renderers). */
export const DOMAIN_WITH_ZERO: StepChartDomain = (min, max) => [Math.min(0, min), Math.max(0, max)];

/**
 * Zero only when a value is below it; otherwise the lowest value with `headroom` × range of air below (a theme that
 * zooms into a positive forecast). With negatives the high edge is the max (or 0 when `zeroOnTop`).
 */
export function domainFittedAbove(headroom: number, zeroOnTop = false): StepChartDomain {
  return (min, max) => (min < 0 ? [min, zeroOnTop ? Math.max(0, max) : max] : [min - (max - min) * headroom, max]);
}

export interface StepChartFrame {
  readonly width: number;
  readonly height: number;
  readonly padTop?: number;
  readonly padBottom?: number;
  readonly padLeft?: number;
  readonly padRight?: number;
  /** Default {@link DOMAIN_WITH_ZERO}. */
  readonly domain?: StepChartDomain;
  /** Decimal places of the coordinates (default 1). */
  readonly decimals?: number;
}

export interface StepChartPoint {
  readonly x: number;
  readonly y: number;
  readonly date: string;
  /** Plot coordinate of the server amount — never shown. */
  readonly value: number;
  readonly negative: boolean;
  readonly index: number;
}

export interface StepChartGeometry {
  readonly points: readonly StepChartPoint[];
  /** Domain of the Y scale. */
  readonly low: number;
  readonly high: number;
  /** Plot X of a date (clamped to the frame), Y of a value. */
  readonly x: (date: string) => number;
  readonly y: (value: number) => number;
  /** Left and right edges of the plot area. */
  readonly left: number;
  readonly right: number;
  /** Width of one day. */
  readonly dayWidth: number;
  /** `M x0 y0 H x1 V y1 …` extended flat to the right edge. */
  readonly linePath: string;
  /** The step line closed down (or up) to `baseY` — a decorative fill. */
  readonly areaTo: (baseY: number) => string;
  /** Y of zero when zero is within the domain, else null. */
  readonly zeroY: number | null;
  /** Negative periods as bands (`to` inclusive: the band covers the whole last day; at least 2 px wide). */
  readonly negativeAreas: readonly { readonly x: number; readonly width: number }[];
  /** The point of the server's `minBalanceDate`, or null (no date or not among the days). */
  readonly minPoint: StepChartPoint | null;
  /** X of the server's first negative date, or null. */
  readonly firstNegativeX: number | null;
  /** Points of the highest and lowest plotted values — scale edges only (first one on ties). */
  readonly highest: StepChartPoint;
  readonly lowest: StepChartPoint;
}

/** Whole days between two ISO dates (UTC, no time-zone drift). */
export function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

/** Middle date of the range for the X axis («from — middle — to»). */
export function middleDate(from: string, to: string): string {
  const [fy, fm, fd] = from.split('-').map(Number);
  const middle = new Date(Date.UTC(fy, fm - 1, fd) + Math.floor(daysBetween(from, to) / 2) * 86_400_000);
  return middle.toISOString().slice(0, 10);
}

/** Plot coordinate of a server amount — geometry only, never shown, summed or compared for the user (ADR-0005). */
export function plotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

/** The step chart of the server forecast in the given frame; null without days. */
export function stepChartGeometry(data: StepChartData, frame: StepChartFrame): StepChartGeometry | null {
  const { days, from, to } = data;
  if (days.length === 0) {
    return null;
  }
  const factor = 10 ** (frame.decimals ?? 1);
  const round = (value: number) => Math.round(value * factor) / factor;
  const left = frame.padLeft ?? 0;
  const right = frame.width - (frame.padRight ?? 0);
  const top = frame.padTop ?? 0;
  const bottom = frame.height - (frame.padBottom ?? 0);
  const span = Math.max(1, daysBetween(from, to));
  const values = days.map((day) => plotValue(day.expectedBalance.amount));
  const [low, high] = (frame.domain ?? DOMAIN_WITH_ZERO)(Math.min(...values), Math.max(...values));
  const range = high - low || 1;

  const x = (date: string) => left + Math.min(1, Math.max(0, daysBetween(from, date) / span)) * (right - left);
  const y = (value: number) => top + ((high - value) / range) * (bottom - top);

  const points: StepChartPoint[] = days.map((day, index) => ({
    x: round(x(day.date)),
    y: round(y(values[index])),
    date: day.date,
    value: values[index],
    negative: day.isNegative ?? values[index] < 0,
    index,
  }));
  let linePath = `M ${points[0].x} ${points[0].y}`;
  for (const point of points.slice(1)) {
    linePath += ` H ${point.x} V ${point.y}`;
  }
  linePath += ` H ${round(right)}`;

  const dayWidth = (right - left) / span;
  const negativeAreas = (data.negativePeriods ?? []).map((period) => {
    const start = x(period.from);
    const end = Math.min(right, x(period.to) + dayWidth);
    return { x: round(start), width: round(Math.max(2, end - start)) };
  });

  const highest = points[values.indexOf(Math.max(...values))];
  const lowest = points[values.indexOf(Math.min(...values))];
  const minPoint = data.minBalanceDate ? (points.find((point) => point.date === data.minBalanceDate) ?? null) : null;

  return {
    points,
    low,
    high,
    x: (date) => round(x(date)),
    y: (value) => round(y(value)),
    left,
    right,
    dayWidth,
    linePath,
    areaTo: (baseY) => `${linePath} V ${round(baseY)} H ${points[0].x} Z`,
    zeroY: low <= 0 && high >= 0 ? round(y(0)) : null,
    negativeAreas,
    minPoint,
    firstNegativeX: data.firstNegativeDate ? round(x(data.firstNegativeDate)) : null,
    highest,
    lowest,
  };
}

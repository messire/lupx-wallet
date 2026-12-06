/**
 * Ronin ink geometry (presentation only): brush arcs of the ensō, brush strokes of progress bars, the forecast step
 * line. Every number here is a plot coordinate derived from values the view model already gives (percent widths, the
 * server's forecast points); no money is computed and no label is derived from these numbers.
 */

/** Deterministic pseudo-random sequence (mulberry32) — the same brush shape on every render. */
export function seededRandom(seed: number): () => number {
  let state = seed >>> 0;
  return () => {
    state |= 0;
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** Stable small seed from a string (entity id) so each card keeps its own brush shape. */
export function seedOf(text: string): number {
  let hash = 2166136261;
  for (let index = 0; index < text.length; index++) {
    hash ^= text.charCodeAt(index);
    hash = Math.imul(hash, 16777619);
  }
  return (hash >>> 0) % 100000;
}

const round = (value: number): number => Math.round(value * 10) / 10;

export function clampPercent(value: number): number {
  return Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 0;
}

/**
 * Filled ink arc around (cx, cy) with pressure taper at both ends — one stroke of the ensō.
 * `startDeg` 0 = 12 o'clock, clockwise.
 */
export function brushArcPath(
  cx: number,
  cy: number,
  radius: number,
  startDeg: number,
  sweepDeg: number,
  width: number,
  seed: number,
  taper: { headIn?: number; tailOut?: number } = {},
): string {
  if (sweepDeg <= 0.5) {
    return '';
  }
  const random = seededRandom(seed);
  const steps = Math.max(12, Math.round(sweepDeg / 3));
  const headIn = taper.headIn ?? 0.06;
  const tailOut = taper.tailOut ?? 0.22;
  const outer: [number, number][] = [];
  const inner: [number, number][] = [];
  for (let index = 0; index <= steps; index++) {
    const u = index / steps;
    const angle = ((startDeg + sweepDeg * u - 90) * Math.PI) / 180;
    let pressure = 1;
    if (u < headIn) pressure = 0.45 + 0.55 * (u / headIn);
    if (u > 1 - tailOut) pressure = Math.max(0.12, 1 - 0.88 * ((u - (1 - tailOut)) / tailOut));
    pressure *= 0.9 + random() * 0.16;
    const r = radius * (1 + (random() - 0.5) * 0.012);
    const half = (width * pressure) / 2;
    outer.push([cx + Math.cos(angle) * (r + half), cy + Math.sin(angle) * (r + half)]);
    inner.push([cx + Math.cos(angle) * (r - half * 0.8), cy + Math.sin(angle) * (r - half * 0.8)]);
  }
  const points = outer.concat(inner.reverse());
  return 'M' + points.map(([x, y]) => `${round(x)} ${round(y)}`).join('L') + 'Z';
}

export type InkTone = 'ink' | 'usu' | 'shu' | 'pine';

export interface InkSegment {
  /** 0–100, plot only. */
  readonly percent: number;
  readonly tone: InkTone;
}

/** Arcs of an ensō ring: the segments one after another, 342° = a full ring that keeps its open gap. */
export function ensoArcs(segments: readonly InkSegment[], size: number, seed: number): { d: string; tone: InkTone }[] {
  const centre = size / 2;
  const radius = size * 0.38;
  const width = size * 0.1;
  const arcs: { d: string; tone: InkTone }[] = [];
  let start = 0;
  segments.forEach((segment, index) => {
    const sweep = clampPercent(segment.percent) * 3.42;
    const next = segments[index + 1];
    const last = !next || clampPercent(next.percent) <= 0;
    const d = brushArcPath(centre, centre, radius, start + 6, sweep, width, seed + index * 11, {
      headIn: index ? 0.02 : 0.06,
      tailOut: last ? 0.22 : 0.02,
    });
    if (d) {
      arcs.push({ d, tone: segment.tone });
    }
    start += sweep;
  });
  return arcs;
}

/** The faint full ensō under the arcs (the track). */
export function ensoTrack(size: number, seed: number): string {
  const centre = size / 2;
  return brushArcPath(centre, centre, size * 0.38, 4, 346, size * 0.092, seed + 99, { headIn: 0.03, tailOut: 0.12 });
}

/** Horizontal brush stroke segments on a 200×12 viewBox (progress bars). */
export function brushStrokes(segments: readonly InkSegment[], seed: number): { d: string; tone: InkTone }[] {
  const width = 200;
  const random = seededRandom(seed);
  const edge = (x0: number, x1: number, y: number, amplitude: number): [number, number][] => {
    const points: [number, number][] = [];
    const steps = Math.max(2, Math.round((x1 - x0) / 14));
    for (let index = 0; index <= steps; index++) {
      points.push([x0 + ((x1 - x0) * index) / steps, y + (random() - 0.5) * amplitude]);
    }
    return points;
  };
  const shape = (x0: number, x1: number, first: boolean): string => {
    if (x1 - x0 < 0.4) {
      return '';
    }
    const top = edge(x0, x1, 2.6, 0.9);
    const bottom = edge(x0, x1, 9.4, 0.9).reverse();
    let d = `M${round(x0 + (first ? 2 : 0))} ${round(top[0][1] + (first ? 1.2 : 0))}`;
    top.slice(1).forEach(([x, y]) => (d += `L${round(x)} ${round(y)}`));
    d += `Q${round(x1 + 2.2)} 6 ${round(bottom[0][0])} ${round(bottom[0][1])}`;
    bottom.slice(1).forEach(([x, y]) => (d += `L${round(x)} ${round(y)}`));
    return d + 'Z';
  };
  const strokes: { d: string; tone: InkTone }[] = [];
  let x = 0;
  segments.forEach((segment, index) => {
    const w = (clampPercent(segment.percent) * (width - 4)) / 100;
    const d = w > 0 ? shape(x, x + w, index === 0) : '';
    if (d) {
      strokes.push({ d, tone: segment.tone });
    }
    x += w;
  });
  return strokes;
}

/** Whole days between two ISO dates (UTC). */
export function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

/** A server amount string as a plot number (never shown). */
export function plotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

export interface InkChartPoint {
  readonly x: number;
  readonly y: number;
  readonly date: string;
  readonly negative: boolean;
}

export interface InkChartGeometry {
  readonly width: number;
  readonly height: number;
  /** Step line: the balance holds until the next server point (no interpolation). */
  readonly line: string;
  /** The same line closed to the bottom — the ink wash under it. */
  readonly wash: string;
  /** Zero line when it is inside the plot, else null. */
  readonly zeroY: number | null;
  readonly negativeAreas: readonly { x: number; width: number }[];
  readonly points: readonly InkChartPoint[];
  /** The lowest point (first one if several) and the highest one. */
  readonly min: InkChartPoint;
  readonly max: InkChartPoint;
}

/**
 * Step-line geometry of a server forecast: X — dates within [from, to], Y — the expected balance at the end of each
 * server day, held flat until the next one. Indices of min/max points let the renderer put the server's own amount
 * text next to them.
 */
export function inkStepChart(
  days: readonly { date: string; expectedBalance: { amount: string }; isNegative: boolean }[],
  from: string,
  to: string,
  negativePeriods: readonly { from: string; to: string }[],
  width: number,
  height: number,
): InkChartGeometry | null {
  if (days.length === 0) {
    return null;
  }
  const padTop = 14;
  const padBottom = 14;
  const span = Math.max(1, daysBetween(from, to));
  const values = days.map((day) => plotValue(day.expectedBalance.amount));
  const top = Math.max(...values);
  const bottom = Math.min(...values);
  // Keep zero visible only when the balance goes below it; otherwise use the data range (an ink line, not a bar).
  const low = bottom < 0 ? Math.min(bottom, 0) : bottom - (top - bottom || Math.abs(top) || 1) * 0.35;
  const high = top + (top - low || 1) * 0.08;
  const range = high - low || 1;
  const x = (date: string) => Math.min(width, Math.max(0, (daysBetween(from, date) / span) * width));
  const y = (value: number) => padTop + ((high - value) / range) * (height - padTop - padBottom);
  const points = days.map((day, index) => ({ x: round(x(day.date)), y: round(y(values[index])), date: day.date, negative: day.isNegative }));
  let line = `M ${points[0].x} ${points[0].y}`;
  for (const point of points.slice(1)) {
    line += ` H ${point.x} V ${point.y}`;
  }
  line += ` H ${width}`;
  const wash = `${line} V ${height} H ${points[0].x} Z`;
  const dayWidth = width / span;
  const negativeAreas = negativePeriods.map((period) => {
    const start = x(period.from);
    const end = Math.min(width, x(period.to) + dayWidth);
    return { x: round(start), width: round(Math.max(2, end - start)) };
  });
  const minIndex = values.indexOf(bottom);
  const maxIndex = values.indexOf(top);
  const zero = y(0);
  return {
    width,
    height,
    line,
    wash,
    zeroY: low < 0 && zero <= height ? round(zero) : null,
    negativeAreas,
    points,
    min: points[minIndex],
    max: points[maxIndex],
  };
}

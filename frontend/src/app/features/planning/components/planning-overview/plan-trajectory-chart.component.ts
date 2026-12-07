import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { StepChartGeometry, middleDate, plotValue, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import { PlanningOverviewChart } from '../../view-models/planning-overview.view-model';

const WIDTH = 1000;
const HEIGHT = 220;
const PAD = 14;

export interface PlanTrajectoryGeometry {
  readonly cash: StepChartGeometry;
  readonly free: StepChartGeometry;
  readonly zeroY: number | null;
  /** X where the server trajectory starts (asOf): nothing is drawn before it. */
  readonly startX: number;
}

/**
 * Step geometry of the cash and free trajectories on one scale (shared `step-chart-geometry`): X — [from, to], the
 * lines start at the first server day (no history is invented before it); Y always contains zero. Amounts are plot
 * coordinates only (ADR-0005).
 */
export function planTrajectoryGeometry(chart: PlanningOverviewChart): PlanTrajectoryGeometry | null {
  const values = chart.days.flatMap((day) => [plotValue(day.cash), plotValue(day.free)]);
  if (values.length === 0) {
    return null;
  }
  const low = Math.min(0, ...values);
  const high = Math.max(0, ...values);
  const frame = { width: WIDTH, height: HEIGHT, padTop: PAD, padBottom: PAD, domain: () => [low, high] as const };
  const base = { from: chart.from, to: chart.to };
  const cash = stepChartGeometry(
    {
      ...base,
      days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.cash }, isNegative: day.cashNegative })),
      negativePeriods: chart.negativePeriods,
      minBalanceDate: chart.minDate,
      firstNegativeDate: chart.firstNegativeDate,
    },
    frame,
  );
  const free = stepChartGeometry({ ...base, days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.free } })) }, frame);
  if (!cash || !free) {
    return null;
  }
  return { cash, free, zeroY: cash.zeroY, startX: cash.x(chart.startDate) };
}

/** Daily cash (solid) and free (dashed) trajectory of the Обзор; the day table of the renderer is its text alternative. */
@Component({
  selector: 'app-plan-trajectory-chart',
  standalone: true,
  template: `
    @if (geometry(); as g) {
      <figure class="trajectory">
        <svg class="trajectory__svg" [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="chart().summary">
          @if (g.startX > 0) {
            <rect class="trajectory__past" x="0" y="0" [attr.width]="g.startX" [attr.height]="height" />
          }
          @for (area of g.cash.negativeAreas; track area.x) {
            <rect class="trajectory__negative" [attr.x]="area.x" y="0" [attr.width]="area.width" [attr.height]="height" />
          }
          @if (g.zeroY !== null) {
            <line class="trajectory__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
          }
          <path class="trajectory__free" [attr.d]="g.free.linePath" />
          <path class="trajectory__cash" [attr.d]="g.cash.linePath" />
          @if (g.cash.minPoint; as min) {
            <path class="trajectory__min" [attr.d]="'M ' + min.x + ' ' + min.y + ' h 0'" />
          }
        </svg>
        <div class="trajectory__x metadata" aria-hidden="true">
          <span>{{ formatDate(chart().from) }}</span>
          <span class="trajectory__x-middle">{{ formatDate(middle()) }}</span>
          <span>{{ formatDate(chart().to) }}</span>
        </div>
        <figcaption class="trajectory__legend metadata">
          <span class="legend-item"><i class="legend-swatch legend-swatch--cash" aria-hidden="true"></i>Деньги</span>
          <span class="legend-item"><i class="legend-swatch legend-swatch--free" aria-hidden="true"></i>Свободно</span>
          @if (g.zeroY !== null) {
            <span class="legend-item"><i class="legend-swatch legend-swatch--zero" aria-hidden="true"></i>0</span>
          }
          @if (chart().minText) {
            <span class="legend-item"><i class="legend-swatch legend-swatch--min" aria-hidden="true"></i>Минимум денег {{ chart().minText }}</span>
          }
          @if (chart().endText) {
            <span class="legend-item">Деньги на конец {{ chart().endText }}</span>
          }
          @if (g.startX > 0) {
            <span class="legend-item"><i class="legend-swatch legend-swatch--past" aria-hidden="true"></i>До {{ formatDate(chart().startDate) }} — без дневных данных</span>
          }
        </figcaption>
      </figure>
    }
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .trajectory { margin: 0; }
    .trajectory__svg {
      display: block; width: 100%; height: 220px; overflow: visible;
      border-left: 1px solid var(--lw-chart-grid); border-bottom: 1px solid var(--lw-chart-grid);
    }
    .trajectory__past { fill: var(--lw-divider); opacity: 0.4; }
    .trajectory__negative { fill: var(--lw-chart-negative); }
    .trajectory__zero { stroke: var(--lw-text-muted); stroke-width: 1; opacity: 0.6; vector-effect: non-scaling-stroke; }
    .trajectory__cash { fill: none; stroke: var(--lw-chart); stroke-width: 2; vector-effect: non-scaling-stroke; }
    .trajectory__free { fill: none; stroke: var(--lw-free, var(--lw-text-secondary)); stroke-width: 1.5; stroke-dasharray: 6 4; vector-effect: non-scaling-stroke; }
    .trajectory__min { fill: none; stroke: var(--lw-warning); stroke-width: 12; stroke-linecap: round; vector-effect: non-scaling-stroke; }
    .trajectory__x { display: flex; justify-content: space-between; gap: var(--lw-space-2); font-variant-numeric: tabular-nums; }
    .trajectory__legend { display: flex; flex-wrap: wrap; gap: var(--lw-space-2) var(--lw-space-4); margin-top: var(--lw-space-2); }
    .legend-item { display: inline-flex; align-items: center; gap: var(--lw-space-2); min-width: 0; overflow-wrap: anywhere; }
    .legend-swatch { display: inline-block; flex: none; width: 14px; height: 3px; }
    .legend-swatch--cash { background: var(--lw-chart); }
    .legend-swatch--free { border-top: 2px dashed var(--lw-free, var(--lw-text-secondary)); height: 0; }
    .legend-swatch--zero { height: 1px; background: var(--lw-text-muted); opacity: 0.6; }
    .legend-swatch--min { width: 10px; height: 10px; border-radius: 50%; background: var(--lw-warning); }
    .legend-swatch--past { height: 10px; background: var(--lw-divider); }
    @media (max-width: 599px) {
      .trajectory__svg { height: 170px; }
      .trajectory__x-middle { display: none; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanTrajectoryChartComponent {
  readonly chart = input.required<PlanningOverviewChart>();

  protected readonly width = WIDTH;
  protected readonly height = HEIGHT;
  protected readonly formatDate = formatDateText;

  readonly geometry = computed(() => planTrajectoryGeometry(this.chart()));
  readonly middle = computed(() => middleDate(this.chart().from, this.chart().to));
}

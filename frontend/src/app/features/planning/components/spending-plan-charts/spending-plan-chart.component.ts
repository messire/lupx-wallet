import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { dayMonth } from '@shared/format/ru-date';
import { middleDate } from '@shared/ui/chart/step-chart-geometry';
import { SpendingChartsViewModel } from '../../view-models/spending-plan-detail.view-model';
import { CHART_HEIGHT, CHART_WIDTH, SpendingChartKind, spendingChartGeometry } from './spending-chart-geometry';

let nextId = 0;

const TITLES: Record<SpendingChartKind, string> = {
  daily: 'План и факт по дням',
  cumulative: 'Накопленные план и факт',
  dynamic: 'Динамический лимит',
  deviation: 'Отклонение',
};

/**
 * One of the four spending plan charts (issue #67, ADR-0019 §11) as a lightweight SVG: daily plan/actual bars,
 * cumulative plan/actual lines, the dynamic limit against the original one, daily and cumulative deviation with a zero
 * line. Today's band is outlined, future days are hatched; savings and overspend differ by colour and by side of the
 * zero line, and the legend says which is which. The day table of the renderer is the data alternative.
 */
@Component({
  selector: 'app-spending-plan-chart',
  standalone: true,
  template: `
    @if (geometry(); as g) {
      <figure class="chart">
        <figcaption class="chart__title">{{ title() }}</figcaption>
        <svg class="chart__svg" [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="title() + '. ' + summary()">
          <defs>
            <pattern [attr.id]="patternId" patternUnits="userSpaceOnUse" width="8" height="8" patternTransform="rotate(45)">
              <line x1="0" y1="0" x2="0" y2="8" class="chart__hatch-line" />
            </pattern>
          </defs>
          @if (g.futureX !== null) {
            <rect class="chart__future" [attr.x]="g.futureX" y="0" [attr.width]="width - g.futureX" [attr.height]="height" [attr.fill]="'url(#' + patternId + ')'" />
          }
          @if (g.today; as today) {
            <rect class="chart__today" [attr.x]="today.x" y="0" [attr.width]="today.width" [attr.height]="height" />
          }
          @if (g.zeroY >= 0 && g.zeroY <= height) {
            <line class="chart__zero" x1="0" [attr.x2]="width" [attr.y1]="g.zeroY" [attr.y2]="g.zeroY" />
          }
          @for (bar of g.bars; track $index) {
            <rect
              class="chart__bar"
              [class]="'chart__bar chart__bar--' + bar.kind + ' is-' + bar.state.toLowerCase()"
              [attr.x]="bar.x"
              [attr.y]="bar.y"
              [attr.width]="bar.width"
              [attr.height]="bar.height"
            />
          }
          @if (g.lineA) {
            <path class="chart__line chart__line--a" [class.chart__line--reference]="kind() === 'dynamic'" [attr.d]="g.lineA" />
          }
          @if (g.lineB) {
            <path class="chart__line chart__line--b" [attr.d]="g.lineB" />
          }
        </svg>
        <div class="chart__x" aria-hidden="true">
          <span>{{ first() }}</span>
          <span class="chart__x-middle">{{ middle() }}</span>
          <span>{{ last() }}</span>
        </div>
        <div class="chart__legend">
          @switch (kind()) {
            @case ('daily') {
              <span class="legend"><i class="swatch swatch--plan"></i>план</span>
              <span class="legend"><i class="swatch swatch--actual"></i>факт</span>
            }
            @case ('cumulative') {
              <span class="legend"><i class="swatch swatch--line-plan"></i>план</span>
              <span class="legend"><i class="swatch swatch--line-actual"></i>факт</span>
            }
            @case ('dynamic') {
              <span class="legend"><i class="swatch swatch--line-actual"></i>динамический</span>
              <span class="legend"><i class="swatch swatch--line-plan"></i>исходный</span>
            }
            @case ('deviation') {
              <span class="legend"><i class="swatch swatch--saving"></i>+ экономия</span>
              <span class="legend"><i class="swatch swatch--overspend"></i>− перерасход</span>
              <span class="legend"><i class="swatch swatch--line-cumulative"></i>накопленное</span>
            }
          }
          @if (g.today) {
            <span class="legend"><i class="swatch swatch--today"></i>сегодня</span>
          }
          @if (g.futureX !== null) {
            <span class="legend"><i class="swatch swatch--future"></i>впереди</span>
          }
        </div>
      </figure>
    }
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .chart { margin: 0; }
    .chart__title { margin: 0 0 var(--lw-space-1); font-size: var(--lw-type-small); font-weight: 600; color: var(--lw-text-secondary); }
    .chart__svg { display: block; width: 100%; height: 160px; overflow: visible; border-left: 1px solid var(--lw-chart-grid); border-bottom: 1px solid var(--lw-chart-grid); }
    .chart__hatch-line { stroke: var(--lw-chart-grid); stroke-width: 3; }
    .chart__future { opacity: 0.9; }
    .chart__today { fill: var(--lw-accent-soft, var(--lw-divider)); opacity: 0.6; }
    .chart__zero { stroke: var(--lw-text-muted); stroke-width: 1; opacity: 0.7; vector-effect: non-scaling-stroke; }
    .chart__bar--plan { fill: var(--lw-text-muted); opacity: 0.45; }
    .chart__bar--actual { fill: var(--lw-chart); }
    .chart__bar--saving { fill: var(--lw-positive); }
    .chart__bar--overspend { fill: var(--lw-negative); }
    .chart__bar.is-future { opacity: 0.25; }
    .chart__bar.is-current { opacity: 0.7; stroke: var(--lw-text); stroke-width: 1; stroke-dasharray: 3 2; vector-effect: non-scaling-stroke; }
    .chart__line { fill: none; stroke-width: 2; vector-effect: non-scaling-stroke; stroke-linejoin: round; }
    .chart__line--a { stroke: var(--lw-text-muted); stroke-dasharray: 6 4; }
    .chart__line--b { stroke: var(--lw-chart); }
    :host([data-kind='deviation']) .chart__line--a { stroke: var(--lw-accent); stroke-dasharray: none; }
    .chart__x { display: flex; justify-content: space-between; gap: var(--lw-space-2); color: var(--lw-text-muted); font-size: var(--lw-type-small); font-variant-numeric: tabular-nums; }
    .chart__legend { display: flex; flex-wrap: wrap; gap: var(--lw-space-1) var(--lw-space-3); margin-top: var(--lw-space-1); color: var(--lw-text-secondary); font-size: var(--lw-type-small); }
    .legend { display: inline-flex; align-items: center; gap: var(--lw-space-1); }
    .swatch { display: inline-block; flex: none; width: 12px; height: 10px; }
    .swatch--plan { background: var(--lw-text-muted); opacity: 0.6; }
    .swatch--actual { background: var(--lw-chart); }
    .swatch--saving { background: var(--lw-positive); }
    .swatch--overspend { background: var(--lw-negative); }
    .swatch--line-plan { height: 0; border-top: 2px dashed var(--lw-text-muted); }
    .swatch--line-actual { height: 0; border-top: 2px solid var(--lw-chart); }
    .swatch--line-cumulative { height: 0; border-top: 2px solid var(--lw-accent); }
    .swatch--today { background: var(--lw-accent-soft, var(--lw-divider)); border: 1px dashed var(--lw-text); }
    .swatch--future { background: repeating-linear-gradient(45deg, var(--lw-chart-grid) 0 2px, transparent 2px 5px); }
    @media (max-width: 599px) {
      .chart__svg { height: 120px; }
      .chart__x-middle { display: none; }
    }
  `,
  host: { '[attr.data-kind]': 'kind()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlanChartComponent {
  readonly kind = input.required<SpendingChartKind>();
  readonly chart = input.required<SpendingChartsViewModel>();

  protected readonly width = CHART_WIDTH;
  protected readonly height = CHART_HEIGHT;
  protected readonly patternId = `spending-chart-hatch-${nextId++}`;

  readonly title = computed(() => TITLES[this.kind()]);
  readonly summary = computed(() => {
    const chart = this.chart();
    switch (this.kind()) {
      case 'daily':
        return chart.dailySummary;
      case 'cumulative':
        return chart.cumulativeSummary;
      case 'dynamic':
        return chart.dynamicSummary;
      default:
        return chart.deviationSummary;
    }
  });
  readonly geometry = computed(() => spendingChartGeometry(this.kind(), this.chart().days, this.chart().dailyLimit));
  readonly first = computed(() => (this.chart().days[0] ? dayMonth(this.chart().days[0].date) : ''));
  readonly last = computed(() => {
    const days = this.chart().days;
    return days.length ? dayMonth(days[days.length - 1].date) : '';
  });
  readonly middle = computed(() => {
    const days = this.chart().days;
    return days.length > 2 ? dayMonth(middleDate(days[0].date, days[days.length - 1].date)) : '';
  });
}

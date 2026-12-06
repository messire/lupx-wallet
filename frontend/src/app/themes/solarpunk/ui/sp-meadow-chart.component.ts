import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { StepChartDomain, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import { DashboardForecastChartViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';

/** Types of the chart data, taken from the view model (themes never import data-access). */
type ForecastDay = DashboardForecastChartViewModel['days'][number];
type NegativePeriod = DashboardForecastChartViewModel['negativePeriods'][number];

const W = 600;
const PAD_Y = 14;

/** Keep zero in the scale only when the balance goes below it; otherwise use the meadow height for the shape. */
const meadowDomain: StepChartDomain = (minV, maxV) => {
  const hasNegative = minV < 0;
  const top = maxV + (maxV - Math.min(minV, hasNegative ? minV : minV * 0.6)) * 0.08;
  const bottom = hasNegative ? minV - Math.abs(minV) * 0.1 : Math.max(0, minV - (maxV - minV) * 0.9 - 1);
  return [bottom, top];
};

/** `dd.MM` of an ISO date, for the axis. */
function shortDate(iso: string): string {
  const [y, m, d] = iso.split('-');
  return `${d}.${m}.${y}`;
}

/**
 * «Прогноз-луг» of the Solarpunk theme: the server forecast as a step line over a meadow fill, with the start, the end
 * and the server's minimum (`minBalanceDate`) marked (docs/design/v3/themes/solarpunk.md «Аналитика»). Numbers are plot coordinates only
 * (ADR-0005): every label is the server amount formatted by `formatAmount`, never a computed sum. The forecast is a
 * plan, not a fact. The SVG is summarised by its accessible name; exact figures are in the surrounding renderer.
 */
@Component({
  selector: 'sp-meadow-chart',
  standalone: true,
  template: `
    @if (geometry(); as g) {
      <figure class="meadow" [style.height.px]="height()">
        <svg [attr.viewBox]="'0 0 ' + width + ' ' + height()" preserveAspectRatio="none" role="img" [attr.aria-label]="summary()">
          <defs>
            <linearGradient [attr.id]="uid + 'f'" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0" stop-color="#6fbf73" stop-opacity=".42" />
              <stop offset="1" stop-color="#cfe9c4" stop-opacity=".08" />
            </linearGradient>
          </defs>
          @for (area of g.negative; track $index) {
            <rect class="meadow__neg" [attr.x]="area.x" y="0" [attr.width]="area.width" [attr.height]="height()" />
          }
          @for (line of g.grid; track $index) {
            <path class="meadow__grid" [attr.d]="'M0 ' + line + 'H' + width" />
          }
          @if (g.zeroVisible) {
            <path class="meadow__zero" [attr.d]="'M0 ' + g.zeroY + 'H' + width" />
          }
          <path class="meadow__area" [attr.d]="g.area" [attr.fill]="'url(#' + uid + 'f)'" />
          <path class="meadow__line" [attr.d]="g.line" />
        </svg>
        <span class="meadow__mark meadow__mark--start" [style.left.%]="g.start.xp" [style.top.%]="g.start.yp"></span>
        <span class="meadow__mark meadow__mark--end" [style.left.%]="g.end.xp" [style.top.%]="g.end.yp"></span>
        @if (g.min; as min) {
          <span class="meadow__mark meadow__mark--min" [style.left.%]="min.xp" [style.top.%]="min.yp"></span>
          @if (minLabel()) {
            <span class="meadow__label" [class.is-right]="min.xp > 70" [class.is-left]="min.xp < 18" [style.left.%]="min.xp" [style.top.%]="min.yp" aria-hidden="true">{{ minLabel() }}</span>
          }
        }
      </figure>
      <div class="meadow__axis" aria-hidden="true"><span>{{ fromText() }}</span><span>{{ toText() }}</span></div>
    }
  `,
  styleUrl: './sp-meadow-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpMeadowChartComponent {
  private static seq = 0;
  protected readonly uid = `spm${SpMeadowChartComponent.seq++}`;
  protected readonly width = W;

  readonly days = input.required<readonly ForecastDay[]>();
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  readonly negativePeriods = input<readonly NegativePeriod[]>([]);
  readonly currencyCode = input('');
  /** Ready label of the minimum («Минимум 9 814,60 USD · 21.12»), from the view model. */
  readonly minLabel = input('');
  /** Server `minBalanceDate`: the only place of the minimum mark (none without it). */
  readonly minDate = input<string | null>(null);
  readonly height = input(180);

  readonly fromText = computed(() => shortDate(this.from()));
  readonly toText = computed(() => shortDate(this.to()));

  readonly geometry = computed(() => {
    const days = this.days();
    const H = this.height();
    const chart = stepChartGeometry(
      { days, from: this.from(), to: this.to(), negativePeriods: this.negativePeriods(), minBalanceDate: this.minDate() },
      { width: W, height: H, padTop: PAD_Y, padBottom: PAD_Y, domain: meadowDomain },
    );
    if (!chart) return null;
    const r = (n: number) => Number(n.toFixed(1));
    const pct = (p: { x: number; y: number }) => ({ xp: r((p.x / W) * 100), yp: r((p.y / H) * 100) });
    const pts = chart.points;
    const last = pts[pts.length - 1];
    // The lowest mark is the server's `minBalanceDate` only.
    const min = chart.minPoint;
    return {
      line: chart.linePath,
      area: chart.areaTo(H),
      negative: chart.negativeAreas,
      grid: [0.33, 0.66].map((g) => r(H * g)),
      zeroY: chart.y(0),
      zeroVisible: chart.lowest.value < 0,
      start: pct(pts[0]),
      end: pct({ x: W, y: last.y }),
      min: min ? pct(min) : null,
      minAmount: min ? days[min.index].expectedBalance.amount : null,
    };
  });

  readonly summary = computed(() => {
    const g = this.geometry();
    if (!g) return 'Нет данных для графика прогноза';
    const code = this.currencyCode();
    const neg = this.negativePeriods().length > 0 ? ' Есть периоды с отрицательным остатком.' : '';
    const min = g.minAmount !== null ? `, минимум ${formatAmount(g.minAmount, code || null)} ${code}` : '';
    return `График ожидаемого остатка с ${this.fromText()} по ${this.toText()}${min}.${neg}`;
  });
}

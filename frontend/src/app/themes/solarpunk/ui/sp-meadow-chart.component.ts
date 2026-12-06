import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { DashboardForecastChartViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';

/** Types of the chart data, taken from the view model (themes never import data-access). */
type ForecastDay = DashboardForecastChartViewModel['days'][number];
type NegativePeriod = DashboardForecastChartViewModel['negativePeriods'][number];

const W = 600;
const PAD_Y = 14;

/** Whole days between two ISO dates (UTC). */
function daysBetween(from: string, to: string): number {
  const [fy, fm, fd] = from.split('-').map(Number);
  const [ty, tm, td] = to.split('-').map(Number);
  return Math.round((Date.UTC(ty, tm - 1, td) - Date.UTC(fy, fm - 1, fd)) / 86_400_000);
}

/** `dd.MM` of an ISO date, for the axis. */
function shortDate(iso: string): string {
  const [y, m, d] = iso.split('-');
  return `${d}.${m}.${y}`;
}

/**
 * «Прогноз-луг» of the Solarpunk theme: the server forecast as a step line over a meadow fill, with the start, the end
 * and the lowest point marked (docs/design/v3/themes/solarpunk.md «Аналитика»). Numbers are plot coordinates only
 * (ADR-0005): every label is the server amount formatted by `formatAmount`, never a computed sum. The forecast is a
 * plan, not a fact. The SVG is summarised by its accessible name; exact figures are in the surrounding renderer.
 *
 * Selectors: `sp-meadow-chart` and `app-forecast-chart` (the DOM contract of slot `analytics.forecast`).
 */
@Component({
  selector: 'sp-meadow-chart, app-forecast-chart',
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
        <span class="meadow__mark meadow__mark--min" [style.left.%]="g.min.xp" [style.top.%]="g.min.yp"></span>
        @if (minLabel()) {
          <span class="meadow__label" [class.is-right]="g.min.xp > 70" [class.is-left]="g.min.xp < 18" [style.left.%]="g.min.xp" [style.top.%]="g.min.yp" aria-hidden="true">{{ minLabel() }}</span>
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
  /** Ready label of the lowest point («Минимум 9 814,60 USD · 21.12»), from the view model. */
  readonly minLabel = input('');
  readonly height = input(180);

  readonly fromText = computed(() => shortDate(this.from()));
  readonly toText = computed(() => shortDate(this.to()));

  readonly geometry = computed(() => {
    const days = this.days();
    if (days.length === 0) return null;
    const H = this.height();
    const span = Math.max(1, daysBetween(this.from(), this.to()));
    const values = days.map((d) => Number(d.expectedBalance.amount) || 0);
    const hasNegative = values.some((v) => v < 0);
    const maxV = Math.max(...values);
    const minV = Math.min(...values);
    // Keep zero in the scale only when the balance goes below it; otherwise use the meadow height for the shape.
    const top = maxV + (maxV - Math.min(minV, hasNegative ? minV : minV * 0.6)) * 0.08;
    const bottom = hasNegative ? minV - Math.abs(minV) * 0.1 : Math.max(0, minV - (maxV - minV) * 0.9 - 1);
    const range = top - bottom || 1;
    const x = (date: string) => Math.min(W, Math.max(0, (daysBetween(this.from(), date) / span) * W));
    const y = (v: number) => PAD_Y + ((top - v) / range) * (H - 2 * PAD_Y);
    const r = (n: number) => Number(n.toFixed(1));
    const pts = days.map((d, i) => ({ x: r(x(d.date)), y: r(y(values[i])) }));
    let line = `M ${pts[0].x} ${pts[0].y}`;
    for (const p of pts.slice(1)) line += ` H ${p.x} V ${p.y}`;
    line += ` H ${W}`;
    const area = `${line} V ${H} H ${pts[0].x} Z`;
    const dayW = W / span;
    const negative = this.negativePeriods().map((p) => {
      const s = x(p.from);
      const e = Math.min(W, x(p.to) + dayW);
      return { x: r(s), width: r(Math.max(2, e - s)) };
    });
    const minIndex = values.indexOf(minV);
    const pct = (p: { x: number; y: number }) => ({ xp: r((p.x / W) * 100), yp: r((p.y / H) * 100) });
    const last = pts[pts.length - 1];
    return {
      line,
      area,
      negative,
      grid: [0.33, 0.66].map((g) => r(H * g)),
      zeroY: r(y(0)),
      zeroVisible: hasNegative,
      start: pct(pts[0]),
      end: pct({ x: W, y: last.y }),
      min: pct(pts[minIndex]),
      minAmount: days[minIndex].expectedBalance.amount,
    };
  });

  readonly summary = computed(() => {
    const g = this.geometry();
    if (!g) return 'Нет данных для графика прогноза';
    const code = this.currencyCode();
    const neg = this.negativePeriods().length > 0 ? ' Есть периоды с отрицательным остатком.' : '';
    return `График ожидаемого остатка с ${this.fromText()} по ${this.toText()}, минимум ${formatAmount(g.minAmount, code || null)} ${code}.${neg}`;
  });
}

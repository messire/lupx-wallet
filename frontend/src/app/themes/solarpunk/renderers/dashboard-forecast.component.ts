import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpMeadowChartComponent } from '../ui/sp-meadow-chart.component';

/**
 * Solarpunk `dashboard.forecast` — «Ландшафт · Прогноз баланса»: end/minimum figures and the forecast meadow (a step
 * line of the server points). A forecast is a plan, not a fact: no actual balance is shown as forecast.
 */
@Component({
  selector: 'sp-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, SpIconComponent, SpMeadowChartComponent],
  template: `
    @let view = vm();
    <section class="sp-card blk" aria-labelledby="dash-forecast-title">
      <header class="sp-head">
        <h2 class="sp-h2" id="dash-forecast-title"><span class="sp-deco" aria-hidden="true">Ландшафт</span>Прогноз баланса</h2>
        <a class="sp-link" [routerLink]="view.links.forecast">Финансовый план <sp-icon name="chevR" [size]="16" /></a>
      </header>
      @if (view.stale) {
        <p class="sp-stale" role="status">
          @if (view.status === 'error') {
            <span>Данные устарели</span><button type="button" (click)="retry()">Повторить</button>
          } @else {
            <span>Обновляется…</span>
          }
        </p>
      }
      @switch (view.status) {
        @case ('loading') {
          <div class="sp-skel" role="status"><p class="sp-skel__title">Загрузка прогноза…</p><i class="is-big"></i><i style="height: 140px"></i></div>
        }
        @case ('empty') {
          <div class="sp-empty">
            <h3>Нет плановых движений</h3>
            <a class="sp-btn" [routerLink]="view.links.planning"><sp-icon name="calendar" [size]="16" />Планы</a>
          </div>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="sp-error">
              <p role="alert">{{ view.error }}</p>
              <button type="button" class="sp-btn" (click)="retry()"><sp-icon name="refresh" [size]="16" />Повторить</button>
            </div>
          }
        }
      }
      @if (view.forecast; as data) {
        <dl class="trio">
          <div>
            <dt>Деньги на конец месяца</dt>
            <dd><span class="sp-num" [class.is-neg]="data.endNegative">{{ data.endText }}</span> <small>на {{ data.toText }}</small></dd>
          </div>
          <div>
            <dt>Свободно на {{ data.toText }}</dt>
            <dd><span class="sp-num" [class.is-neg]="data.freeEndNegative">{{ data.freeEndText }}</span></dd>
          </div>
          <div class="is-warn">
            <dt><sp-icon name="alert" [size]="13" />Минимум денег @if (data.minDateText) { · {{ data.minDateText }} }</dt>
            <dd><span class="sp-num" [class.is-neg]="data.minNegative">{{ data.minText }}</span></dd>
          </div>
        </dl>
        <sp-meadow-chart
          [days]="data.chart.days"
          [from]="data.chart.from"
          [to]="data.chart.to"
          [negativePeriods]="data.chart.negativePeriods"
          [currencyCode]="data.chart.currencyCode"
          [minLabel]="'Минимум денег ' + data.minText"
          [minDate]="data.chart.minBalanceDate"
          [height]="150"
        />
        @if (data.firstNegativeDateText) {
          <p class="sp-banner is-clay"><sp-icon name="alert" [size]="16" /><span>Кассовый разрыв с {{ data.firstNegativeDateText }}</span></p>
        }
        @if (data.incomplete) {
          <p class="sp-banner"><sp-icon name="alert" [size]="16" /><span>Неполно</span></p>
        }
      }
    </section>
  `,
  styles: [
    `
      :host { display: block; min-width: 0; height: 100%; }
      .blk { display: flex; flex-direction: column; gap: 8px; height: 100%; }
      .sp-head { margin-bottom: 2px; }
      .trio { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 8px; margin: 0; }
      .trio > div { padding: 8px 12px; border-radius: 14px 4px 14px 14px; background: var(--lw-surface-raised); }
      .trio > .is-warn { background: #fff7dd; }
      .trio dt { display: flex; align-items: center; gap: 4px; color: var(--lw-text-muted); font-size: 11.5px; font-weight: 700; }
      .trio .is-warn dt { color: var(--sp-sun-ink); }
      .trio dd { margin: 2px 0 0; }
      .trio dd .sp-num { font-size: 17px; }
      .trio dd small { color: var(--lw-text-muted); font-size: 11.5px; font-weight: 600; margin-left: 6px; white-space: nowrap; }
      .blk__foot { display: flex; justify-content: space-between; align-items: center; gap: 8px; flex-wrap: wrap; margin-top: auto; padding-top: 8px; border-top: 1px dashed var(--sp-line); }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

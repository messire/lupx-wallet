import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';
import { CsStaleNoteComponent } from '../ui/cs-stale-note.component';
import { CsTimeMapComponent, timeMapMarkers } from '../ui/cs-time-map.component';
import { plural } from '../ui/cs-hex';

const TONE_LABEL = { income: 'плановый доход', expense: 'плановый расход', loan: 'платёж по кредиту', mixed: 'несколько движений' } as const;

/**
 * `dashboard.forecast` — «Карта времени» across the dashboard: the forecast to the end of the current month as a step route with numbered
 * points on the days with planned movements, the minimum level and the end point, and the point legend. A plan,
 * not a fact; figures are the server texts.
 */
@Component({
  selector: 'cs-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent, CsStaleNoteComponent, CsTimeMapComponent],
  template: `
    @let view = vm();
    <section class="cs-panel" aria-labelledby="dash-forecast-title">
      <header class="cs-ph">
        <span class="cs-tag" aria-hidden="true">T-03</span>
        <h2 id="dash-forecast-title">Прогноз баланса <small>Карта времени · до конца месяца · план, не факт</small></h2>
        <a class="cs-link" [routerLink]="view.links.forecast">Планирование <cs-icon name="chevron" [size]="14" /></a>
      </header>
      <div class="cs-pb">
        @if (view.stale) {
          <cs-stale-note [failed]="view.status === 'error'" (retry)="retry()" />
        }
        @switch (view.status) {
          @case ('loading') {
            @if (!view.hasData) {
              <app-loading-state label="Загрузка прогноза…">
                <div class="cs-skel"><span class="cs-skel__line" style="width: 35%; height: 22px"></span><span class="cs-skel__line" style="height: 160px"></span></div>
              </app-loading-state>
            }
          }
          @case ('empty') {
            <app-empty-state
              [compact]="true"
              title="Прогноз пока не построен"
              description="Сервер не вернул ни одной точки прогноза. Добавьте плановые доходы и расходы, чтобы увидеть ожидаемый остаток."
            >
              <a class="cs-link" [routerLink]="view.links.planning">Открыть планирование</a>
            </app-empty-state>
          }
          @case ('error') {
            @if (!view.hasData) {
              <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
            }
          }
        }
        @if (view.forecast; as data) {
          <div class="stats">
            <div class="stat">
              <span class="stat__code" aria-hidden="true">Финиш · {{ data.toText }}</span>
              <span class="stat__k">Ожидаемый остаток на {{ data.toText }}</span>
              <span class="num stat__v" [class.neg]="data.endNegative">{{ data.endText }}</span>
            </div>
            <div class="stat">
              <span class="stat__code" aria-hidden="true">Свободно</span>
              <span class="stat__k">Свободный остаток на {{ data.toText }}</span>
              <span class="num stat__v" [class.neg]="data.freeEndNegative">{{ data.freeEndText }}</span>
            </div>
            <div class="stat stat--warn">
              <span class="stat__code" aria-hidden="true">Низшая точка</span>
              <span class="stat__k">Минимум по прогнозу @if (data.minDateText) { · {{ data.minDateText }} }</span>
              <span class="num stat__v" [class.neg]="data.minNegative">{{ data.minText }}</span>
            </div>
            <div class="stat" [class.stat--danger]="data.firstNegativeDateText">
              <span class="stat__code" aria-hidden="true">Нулевая отметка</span>
              <span class="stat__k">Кассовый разрыв</span>
              <span class="stat__v" [class.neg]="data.firstNegativeDateText">{{ data.firstNegativeDateText ?? 'Не ожидается' }}</span>
            </div>
          </div>
          <cs-time-map
            [days]="data.chart.days"
            [from]="data.chart.from"
            [to]="data.chart.to"
            [negativePeriods]="data.chart.negativePeriods"
            [currencyCode]="data.chart.currencyCode"
            [minText]="'Минимум ' + data.minText + ' · ' + data.minDateText"
            [minDate]="data.chart.minBalanceDate"
            [endText]="data.toText + ' · ' + data.endText"
            [height]="230"
            [ariaLabel]="'Прогноз баланса до ' + data.toText + ': в конце ' + data.endText + ', свободно ' + data.freeEndText + ', минимум ' + data.minText + ' ' + data.minDateText + '. Номера — дни с плановыми движениями'"
          />
          @if (markers().length > 0) {
            <ol class="wps" aria-label="Дни с плановыми движениями">
              @for (marker of markers(); track marker.n) {
                <li [class]="'wps__item wps__item--' + marker.tone">
                  <span class="wp" aria-hidden="true">{{ marker.n }}</span>
                  <span class="wp__m">
                    <b class="num">{{ marker.dateText }}</b>
                    <small>{{ marker.count > 1 ? marker.count + ' ' + movements(marker.count) : label[marker.tone] }}</small>
                  </span>
                </li>
              }
            </ol>
          }
          @if (data.incomplete) {
            <p class="msg"><cs-icon name="alert" [size]="16" /><span>Сумма неполная</span></p>
          }
          <p class="foot">
            <span class="mute">Ступени — ожидаемый остаток на конец дня по данным сервера</span>
            <a class="cs-link" [routerLink]="view.links.forecast">Подробнее <cs-icon name="chevron" [size]="14" /></a>
          </p>
        }
      </div>
    </section>
  `,
  styles: `
    @use '../ui/cs' as cs;
    :host { display: block; height: 100%; min-width: 0; }
    @include cs.all;
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: 10px; margin-bottom: 10px; }
    .stat { display: flex; flex-direction: column; gap: 1px; min-width: 0; padding: 8px 12px; border: 1px solid var(--cs-line); border-top: 2px solid var(--cs-teal); background: rgba(6, 16, 20, .5); }
    .stat--warn { border-top-color: var(--cs-warn); }
    .stat--danger { border-top-color: var(--cs-danger); }
    .stat__code { font: 500 10px/1.3 var(--cs-num); letter-spacing: .1em; text-transform: uppercase; color: var(--cs-amber-2); }
    .stat__k { font-size: 12px; color: var(--lw-text-secondary); }
    .stat__v { font-size: 18px; line-height: 1.3; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .wps { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 6px; margin: 10px 0 0; padding: 0; list-style: none; }
    .wps__item { --c: var(--cs-expense); display: flex; gap: 8px; align-items: center; padding: 6px 8px; border-left: 2px solid var(--c); background: rgba(6, 16, 20, .55); min-width: 0; }
    .wps__item--income { --c: var(--cs-income); }
    .wps__item--loan { --c: var(--cs-amber); }
    .wps__item--mixed { --c: var(--cs-info); }
    .wp { flex: none; display: inline-grid; place-items: center; width: 22px; height: 24px; font: 700 11px var(--cs-disp); color: #061014; background: var(--c); clip-path: polygon(50% 0, 100% 25%, 100% 75%, 50% 100%, 0 75%, 0 25%); }
    .wp__m { display: flex; flex-direction: column; min-width: 0; }
    .wp__m b { font-size: 13px; }
    .wp__m small { font-size: 11.5px; color: var(--lw-text-secondary); overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
    .msg { display: flex; gap: 8px; align-items: flex-start; margin: 10px 0 0; padding: 8px 10px; border-left: 3px solid var(--cs-warn); background: rgba(255, 209, 102, .07); font-size: 12.5px; }
    .msg cs-icon { color: var(--cs-warn); }
    .foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 4px 12px; margin: 8px 0 0; font-size: 12px; }
    @media (max-width: 767px) {
      .stats { grid-template-columns: 1fr 1fr; }
      .stat__v { font-size: 15px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  readonly label = TONE_LABEL;
  readonly markers = computed(() => timeMapMarkers(this.vm().forecast?.chart.days ?? []));

  movements(count: number): string {
    return plural(count, ['движение', 'движения', 'движений']);
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

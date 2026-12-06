import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { RpgIconComponent } from '../ui/rpg-icon.component';
import { RpgStepChartComponent } from '../ui/rpg-step-chart.component';

/**
 * `dashboard.forecast` of the RPG theme — «Оракул · до конца месяца» (rpg.md «Обзор»): end money, free balance and minimum as figures,
 * the step chart below. A forecast is a plan, never a fact. Every state of the view model.
 */
@Component({
  selector: 'rpg-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, RpgIconComponent, RpgStepChartComponent],
  template: `
    @let view = vm();
    <section class="rpg-panel" aria-labelledby="dash-forecast-title">
      <div class="rpg-phead">
        <div class="rpg-phead__t">
          <span class="rpg-lore" aria-hidden="true">Оракул · до конца месяца</span>
          <h2 id="dash-forecast-title">Прогноз баланса</h2>
        </div>
        <a class="rpg-link" [routerLink]="view.links.forecast">Планирование <rpg-icon name="chevron" [size]="16" /></a>
      </div>

      @if (view.stale) {
        <p class="rpg-stale" role="status">
          @if (view.status === 'error') {
            Данные устарели: обновить не удалось.
            <button type="button" (click)="retry()">Повторить</button>
          } @else {
            Обновляется…
          }
        </p>
      }

      @switch (view.status) {
        @case ('loading') {
          <div class="rpg-loading" role="status" aria-label="Загрузка прогноза…">
            <span class="rpg-skel" style="--w: 40%; --h: 26px"></span>
            <span class="rpg-skel" style="--h: 160px"></span>
          </div>
        }
        @case ('empty') {
          <div class="rpg-empty">
            <b>Прогноз пока не построен</b>
            <p>Сервер не вернул ни одной точки прогноза. Добавьте плановые доходы и расходы, чтобы увидеть ожидаемый остаток.</p>
            <a class="rpg-link" [routerLink]="view.links.planning">Открыть планирование</a>
          </div>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="rpg-error" role="alert">
              <p>{{ view.error || 'Не удалось загрузить прогноз.' }}</p>
              <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()">Повторить</button>
            </div>
          }
        }
      }

      @if (view.forecast; as data) {
        <dl class="k">
          <div>
            <dt>Ожидается на {{ data.toText }}</dt>
            <dd class="rpg-num" [class.rpg-neg]="data.endNegative">{{ data.endText }}</dd>
          </div>
          <div>
            <dt>Свободно на {{ data.toText }}</dt>
            <dd class="rpg-num" [class.rpg-neg]="data.freeEndNegative">{{ data.freeEndText }}</dd>
          </div>
          <div>
            <dt>Минимум @if (data.minDateText) { · {{ data.minDateText }} }</dt>
            <dd class="rpg-num" [class.rpg-warn]="!data.minNegative" [class.rpg-neg]="data.minNegative">{{ data.minText }}</dd>
          </div>
          <div>
            <dt>Кассовый разрыв</dt>
            <dd [class.rpg-neg]="!!data.firstNegativeDateText">{{ data.firstNegativeDateText ? 'с ' + data.firstNegativeDateText : 'не уходит в минус' }}</dd>
          </div>
        </dl>
        <rpg-step-chart
          [days]="data.chart.days"
          [from]="data.chart.from"
          [to]="data.chart.to"
          [negativePeriods]="data.chart.negativePeriods"
          [currencyCode]="data.chart.currencyCode"
          [minDate]="data.chart.minBalanceDate"
          [height]="150"
        />
        @if (data.incomplete) {
          <p class="warn"><rpg-icon name="alert" [size]="16" /><span class="rpg-tag rpg-tag--warn">Сумма неполная</span></p>
        }
        <p class="assume"><rpg-icon name="quill" [size]="14" />Прогноз — ожидание по планам, а не фактические движения</p>
      }
    </section>
  `,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
    .k {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
      gap: 8px;
      margin: 0 0 8px;
    }
    .k dt {
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .k dd {
      margin: 0;
      font-size: 17px;
      font-weight: 700;
      white-space: normal;
    }
    .warn {
      display: flex;
      gap: 8px;
      align-items: center;
      margin: 8px 0 0;
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .warn > rpg-icon {
      color: var(--lw-warning);
    }
    .assume {
      display: flex;
      align-items: center;
      gap: 6px;
      margin: 10px 0 0;
      padding-top: 8px;
      border-top: 1px solid rgba(224, 182, 96, 0.14);
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .assume rpg-icon {
      color: var(--rpg-gold-lo);
    }
    @media (max-width: 520px) {
      .k {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

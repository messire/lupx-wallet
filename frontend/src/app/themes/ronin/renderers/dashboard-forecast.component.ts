import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { RoninInkChartComponent } from '../ui/ink-chart.component';

/**
 * Ronin `dashboard.forecast` (D05): «Прогноз баланса» as an ink line over a wash; the minimum is a vermilion seal dot
 * with the server's text. A plan, not a fact — said in the legend.
 */
@Component({
  selector: 'rn-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, RoninInkChartComponent],
  template: `
    @let view = vm();
    <section class="rn-sheet rn-sheet--fill" aria-labelledby="dash-forecast-title">
      <div class="rn-sheet__head">
        <h2 class="rn-sheet__title" id="dash-forecast-title">Прогноз баланса</h2>
        <span class="rn-sheet__alias">до конца месяца</span>
        <a class="rn-sheet__link" [routerLink]="view.links.forecast">Планирование</a>
      </div>
      @if (view.stale) {
        <p class="rn-stale" role="status">
          @if (view.status === 'error') {
            Данные устарели: обновить не удалось.
            <button type="button" class="rn-btn rn-btn--ghost" (click)="retry()">Повторить</button>
          } @else {
            Обновляется…
          }
        </p>
      }
      @switch (view.status) {
        @case ('loading') {
          <app-loading-state label="Загрузка прогноза…">
            <app-skeleton width="35%" height="24px" />
            <app-skeleton height="180px" />
          </app-loading-state>
        }
        @case ('empty') {
          <app-empty-state
            [compact]="true"
            title="Прогноз пока не построен"
            description="Сервер не вернул ни одной точки прогноза. Добавьте плановые доходы и расходы, чтобы увидеть ожидаемый остаток."
          >
            <a class="rn-sheet__link" [routerLink]="view.links.planning">Открыть планирование</a>
          </app-empty-state>
        }
        @case ('error') {
          @if (!view.hasData) {
            <app-error-state [message]="view.error ?? ''" (retry)="retry()" />
          }
        }
      }
      @if (view.forecast; as data) {
        <div class="fc-head">
          <span class="rn-muted rn-small">Ожидаемый остаток</span>
          <span class="rn-small">на {{ data.toText }}: <b class="rn-amt" [class.rn-neg]="data.endNegative">{{ data.endText }}</b></span>
          <span class="rn-small">свободно: <b class="rn-amt" [class.rn-neg]="data.freeEndNegative">{{ data.freeEndText }}</b></span>
        </div>
        <rn-ink-chart
          [days]="data.chart.days"
          [from]="data.chart.from"
          [to]="data.chart.to"
          [negativePeriods]="data.chart.negativePeriods"
          [currencyCode]="data.chart.currencyCode"
          [minText]="data.minText"
          [minDate]="data.chart.minBalanceDate"
          [summary]="'Прогноз баланса до конца месяца: на ' + data.toText + ' ' + data.endText + ', свободно ' + data.freeEndText + ', минимум ' + data.minText + ' — ' + data.minDateText + (data.firstNegativeDateText ? ', кассовый разрыв с ' + data.firstNegativeDateText : '')"
          [table]="true"
        />
        <p class="rn-legend">
          <span><span class="rn-key"></span>прогноз (факт + планы)</span>
          <span><span class="rn-key rn-key--shu"></span>минимум <b class="rn-amt" [class.rn-neg]="data.minNegative">{{ data.minText }}</b> @if (data.minDateText) { — {{ data.minDateText }} }</span>
        </p>
        @if (data.firstNegativeDateText) {
          <p class="rn-notice rn-notice--shu"><app-icon name="alert" [size]="16" /><span>Кассовый разрыв с {{ data.firstNegativeDateText }}.</span></p>
        }
        @if (data.incomplete) {
          <p class="rn-notice"><app-icon name="alert" [size]="16" /><span>Сумма неполная</span></p>
        }
      }
    </section>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .fc-head {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 4px 12px;
      margin-bottom: 6px;
    }
    rn-ink-chart {
      --rn-chart-height: 200px;
    }
    .rn-notice {
      margin-top: 10px;
    }
    @media (max-width: 767px) {
      rn-ink-chart {
        --rn-chart-height: 170px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

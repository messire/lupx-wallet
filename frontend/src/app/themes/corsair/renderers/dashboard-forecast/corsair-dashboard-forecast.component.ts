import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatAmount } from '@shared/money/money';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { CsSeaChartComponent, SeaChartLabel } from '../../ui/sea-chart.component';

/** `2026-11-30` → `30.11`; formatting of a server date for a caption only. */
export function shortDate(iso: string): string {
  const [, month, day] = iso.split('-');
  return day && month ? `${day}.${month}` : iso;
}

/**
 * Corsair renderer of slot `dashboard.forecast`: «Морская карта · курс на 30 дней» — the expected balance as a ship's
 * course (plan, not fact), the minimum as a reef, the end as a flag; loading/empty/error/stale/incomplete states.
 */
@Component({
  selector: 'crs-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent, CsSeaChartComponent],
  templateUrl: './corsair-dashboard-forecast.component.html',
  styleUrl: './corsair-dashboard-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  readonly labels = computed(() => {
    const forecast = this.vm().forecast;
    if (!forecast) return null;
    const first = forecast.chart.days[0];
    const start: SeaChartLabel | null = first
      ? { title: `Сегодня, ${shortDate(first.date)}`, value: formatAmount(first.expectedBalance.amount, forecast.chart.currencyCode) }
      : null;
    return {
      start,
      min: { title: `Минимум по прогнозу · ${forecast.minDateText}`, value: forecast.minText },
      end: { title: `на ${forecast.toText}`, value: forecast.endText },
      aria:
        `Прогноз баланса по ${forecast.toText}: на конец ${forecast.endText}, свободно ${forecast.freeEndText}, минимум ${forecast.minText} ${forecast.minDateText}` +
        (forecast.firstNegativeDateText ? `, кассовый разрыв с ${forecast.firstNegativeDateText}` : ''),
    };
  });

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

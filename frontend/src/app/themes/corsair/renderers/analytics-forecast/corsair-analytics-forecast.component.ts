import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatAmount } from '@shared/money/money';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ForecastHorizonOption, ForecastIntent, ForecastViewModel } from '../../../../features/reporting/view-models/analytics-forecast.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { CsSeaChartComponent } from '../../ui/sea-chart.component';

/**
 * Corsair renderer of slot `analytics.forecast`: «Морская карта» — the forecast course on a large chart, the watch
 * notes (now, minimum, first date below zero, end of the horizon), assumptions (rates, excluded wallets) and the
 * movements by day. A forecast is a plan, not a fact. Keeps `.segmented__item[aria-pressed]` and `a.movement-link`.
 */
@Component({
  selector: 'crs-analytics-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent, CsSeaChartComponent],
  templateUrl: './corsair-analytics-forecast.component.html',
  styleUrl: './corsair-analytics-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairAnalyticsForecastComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  readonly labels = computed(() => {
    const data = this.vm().data;
    if (!data) return null;
    const last = data.chart.days[data.chart.days.length - 1];
    return {
      start: { title: `Сейчас, ${data.fromText}`, value: data.start.text },
      min: { title: `Минимум · ${data.minDateText}`, value: data.min.text },
      end: last ? { title: data.toText, value: data.end.text } : null,
      aria:
        `Прогноз общего баланса с ${data.fromText} по ${data.toText}: сейчас ${data.start.text}, минимум ${data.min.text} ` +
        `${data.minDateText}, на конец ${data.end.text}` +
        (data.firstNegativeDateText ? `, ниже нуля с ${data.firstNegativeDateText}` : ''),
    };
  });

  /** Formats a server amount for a caption (no arithmetic). */
  readonly format = formatAmount;

  select(option: ForecastHorizonOption): void {
    this.action.emit({ type: 'horizon', horizon: option.value });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

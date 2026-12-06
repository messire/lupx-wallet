import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ForecastDataViewModel, ForecastIntent, ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { NoirStepChartComponent } from '../ui/noir-step-chart.component';

/**
 * The forecast chart of the Noir «Экспертиза» sheet: the Noir ink step chart from the server days, the minimum on the
 * server's `minBalanceDate`. The renderer marks it `data-slot-part="forecast-chart"` (DOM contract of `analytics.forecast`).
 */
@Component({
  selector: 'nr-forecast-chart',
  standalone: true,
  imports: [NoirStepChartComponent],
  template: `<nr-step-chart
    [days]="chart().days"
    [from]="chart().from"
    [to]="chart().to"
    [negativePeriods]="chart().negativePeriods"
    [currencyCode]="currencyCode()"
    [minDate]="chart().minBalanceDate"
    [height]="280"
    [label]="label()"
  />`,
  styles: `
    :host {
      display: block;
      --nr-chart-h: 280px;
    }
    @media (max-width: 767px) {
      :host {
        --nr-chart-h: 200px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirForecastChartComponent {
  readonly chart = input.required<ForecastDataViewModel['chart']>();
  readonly currencyCode = input.required<string>();
  readonly label = input.required<string>();
}

/**
 * Noir renderer of slot `analytics.forecast`: «Экспертиза · прогноз общего баланса» — the step chart on graph paper
 * with the minimum circled in red, «Заключение» with the key sums, the forecast assumptions (rates, not counted
 * items) and the movements by day as a diary. Horizon 1/3/6/12 as a typed selector (`.segmented__item[aria-pressed]`).
 * The forecast is a plan, never shown as fact. States: loading, no primary wallet, error with retry, stale.
 */
@Component({
  selector: 'nr-forecast-view',
  standalone: true,
  imports: [RouterLink, NoirAmountComponent, NoirForecastChartComponent],
  templateUrl: './noir-forecast-view.component.html',
  styleUrl: './noir-forecast-view.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirForecastViewComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  selectHorizon(horizon: ForecastViewModel['horizons'][number]['value']): void {
    this.action.emit({ type: 'horizon', horizon });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }

  dayNumber(date: string): string {
    return String(Number(date.slice(8, 10)));
  }
}

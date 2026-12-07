import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { PlannedTransaction } from '../../../../data-access/planning/planning-api.models';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { CashFlowForecast, ForecastHorizon, ForecastMovement } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, formatMoney } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { ForecastViewComponent } from '../../components/forecast-view/forecast-view.component';
import { FORECAST_HORIZONS, MOVEMENT_KIND_LABELS, isNegativeAmount, parseHorizon } from '../../reporting.models';
import {
  ForecastDataViewModel,
  ForecastDayViewModel,
  ForecastIntent,
  ForecastStatus,
  ForecastViewModel,
} from '../../view-models/analytics-forecast.view-model';

/** Drill-down target of a forecast movement: the loan detail or the plan detail (03 §3.6 «Прогноз»). */
export interface MovementLink {
  path: string;
  query: Record<string, string>;
}

/**
 * Cash-flow forecast (#10, ADR-0010 §7): expected balance in the primary wallet currency for 1/3/6/12 months,
 * computed by the server from actual balances, expected planned occurrences and unpaid loan schedule items.
 * The applied horizon lives in the URL (`?months=`), so reload and links keep it (05 «Фильтры и периоды»).
 */
@Component({
  selector: 'app-forecast',
  standalone: true,
  imports: [ThemeSlotComponent],
  templateUrl: './forecast-page.component.html',
  styleUrl: './forecast-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForecastComponent implements OnInit {
  private readonly reportingService = inject(ReportingApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly planningService = inject(PlanningApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly horizons = FORECAST_HORIZONS;
  protected readonly kindLabels = MOVEMENT_KIND_LABELS;
  protected readonly formatDate = formatDateText;
  protected readonly isNegative = isNegativeAmount;

  private readonly wallets = signal<Wallet[]>([]);
  private readonly currencies = signal<Currency[]>([]);
  private readonly operationTypes = signal<OperationType[]>([]);
  private readonly plans = signal<PlannedTransaction[]>([]);

  readonly horizon = signal<ForecastHorizon>(parseHorizon(this.route.snapshot.queryParamMap.get('months')));
  readonly forecast = signal<CashFlowForecast | null>(null);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly noPrimaryWallet = signal(false);

  readonly calculationCurrency = computed(() => {
    const forecast = this.forecast();
    return forecast ? this.currencyCode(forecast.startBalance) : '';
  });

  /** Days with movements (the first entry is today, which may have none). */
  readonly movementDays = computed(() => this.forecast()?.days.filter((day) => day.movements.length > 0) ?? []);

  /** Slot `analytics.forecast`: default renderer and its view model. */
  readonly forecastRenderer = ForecastViewComponent;
  readonly forecastVm = computed<ForecastViewModel>(() => {
    const forecast = this.forecast();
    const isLoading = this.isLoading();
    let status: ForecastStatus = 'loading';
    if (isLoading && !forecast) {
      status = 'loading';
    } else if (this.noPrimaryWallet()) {
      status = 'no-primary';
    } else if (this.loadError()) {
      status = 'error';
    } else if (forecast) {
      status = 'ready';
    }
    return {
      horizons: this.horizons.map((option) => ({ ...option, selected: option.value === this.horizon() })),
      status,
      error: this.loadError(),
      stale: status === 'ready' && isLoading,
      data: status === 'ready' && forecast ? this.forecastData(forecast) : null,
      links: { wallets: '/wallets', planning: '/planning' },
    };
  });

  ngOnInit(): void {
    this.loadLookups();
    this.load();
  }

  selectHorizon(horizon: ForecastHorizon): void {
    if (horizon === this.horizon()) {
      return;
    }
    this.horizon.set(horizon);
    void this.router.navigate([], { relativeTo: this.route, queryParams: { months: horizon }, queryParamsHandling: 'merge', replaceUrl: true });
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.noPrimaryWallet.set(false);
    const horizon = this.horizon();
    this.reportingService.getCashFlowForecast(horizon).subscribe({
      next: (forecast) => {
        // A slower answer for a previous horizon must not overwrite the current one.
        if (horizon !== this.horizon()) {
          return;
        }
        this.forecast.set(forecast);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        if (horizon !== this.horizon()) {
          return;
        }
        this.forecast.set(null);
        this.isLoading.set(false);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.noPrimaryWallet.set(true);
          return;
        }
        this.loadError.set(extractErrorMessage(error, 'Не удалось построить прогноз.'));
      },
    });
  }

  money(value: Money): string {
    return formatMoney(value, this.currencyCode(value));
  }

  currencyCode(value: Money | string): string {
    if (typeof value !== 'string' && value.currencyCode) {
      return value.currencyCode;
    }
    const id = typeof value === 'string' ? value : value.currencyId;
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  walletName(walletId: string | null | undefined): string {
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? 'Кошелёк';
  }

  movementTitle(movement: ForecastMovement): string {
    if (movement.kind === 'LoanPayment') {
      return movement.loanName || this.kindLabels.LoanPayment;
    }
    const plan = this.plans().find((candidate) => candidate.id === movement.plannedTransactionId);
    const typeName = plan ? this.operationTypes().find((type) => type.id === plan.operationTypeId)?.name : undefined;
    return plan?.description?.trim() || typeName || this.kindLabels[movement.kind];
  }

  /** Loan payment → the loan detail; planned item → the plan detail in Planning. */
  movementLink(movement: ForecastMovement): MovementLink | null {
    if (movement.kind === 'LoanPayment' && movement.loanId) {
      return { path: '/obligations/loans', query: { loanId: movement.loanId } };
    }
    if (movement.plannedTransactionId) {
      return { path: '/planning/plans', query: { planId: movement.plannedTransactionId } };
    }
    return null;
  }

  /** Converted amount differs from the item one only for a foreign currency. */
  isConverted(movement: ForecastMovement): boolean {
    return movement.amount.currencyId !== movement.convertedAmount.currencyId;
  }

  onForecastAction(intent: ForecastIntent): void {
    if (intent.type === 'horizon') {
      this.selectHorizon(intent.horizon);
    } else {
      this.load();
    }
  }

  private forecastData(data: CashFlowForecast): ForecastDataViewModel {
    const amount = (value: Money) => ({ text: this.money(value), negative: this.isNegative(value.amount) });
    return {
      fromText: this.formatDate(data.from),
      toText: this.formatDate(data.to),
      horizonMonths: data.horizonMonths,
      start: amount(data.startBalance),
      end: amount(data.endBalance),
      min: amount(data.minBalance),
      minDateText: this.formatDate(data.minBalanceDate),
      firstNegativeDateText: data.firstNegativeDate ? this.formatDate(data.firstNegativeDate) : null,
      negativePeriods: data.negativePeriods.map((period) =>
        period.from === period.to ? this.formatDate(period.from) : this.formatDate(period.from) + ' — ' + this.formatDate(period.to),
      ),
      excludedWallets: data.excludedWallets.map((excluded) => ({
        walletId: excluded.walletId,
        text: `${this.walletName(excluded.walletId)} — ${excluded.reason}`,
      })),
      missingRates: data.missingRates.map((missing) => ({
        currencyId: missing.currencyId,
        text: `${missing.reason} Позиций: ${missing.itemCount}.`,
      })),
      currencyCode: this.calculationCurrency(),
      ratesAsOfText: this.formatDate(data.ratesAsOfDate),
      rateSource: data.rateSource,
      chart: {
        days: data.days,
        from: data.from,
        to: data.to,
        negativePeriods: data.negativePeriods,
        minBalanceDate: data.minBalanceDate,
        firstNegativeDate: data.firstNegativeDate,
      },
      days: this.movementDays().map(
        (day): ForecastDayViewModel => ({
          date: day.date,
          dateText: this.formatDate(day.date),
          negative: day.isNegative,
          netChange: amount(day.netChange),
          balanceText: this.money(day.expectedBalance),
          movements: day.movements.map((movement) => ({
            title: this.movementTitle(movement),
            link: this.movementLink(movement),
            kindLabel: this.kindLabels[movement.kind],
            overdueSinceText: movement.isOverdue ? this.formatDate(movement.originalDate) : null,
            walletName: movement.walletId ? this.walletName(movement.walletId) : null,
            amount: amount(movement.convertedAmount),
            originalAmountText: this.isConverted(movement) ? this.money(movement.amount) : null,
          })),
        }),
      ),
    };
  }

  private loadLookups(): void {
    forkJoin({
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      types: this.operationTypesStore.page(),
      plans: this.planningService.list({ limit: 100 }),
    }).subscribe({
      next: ({ wallets, currencies, types, plans }) => {
        this.wallets.set(wallets.data);
        this.currencies.set(currencies.data);
        this.operationTypes.set(types.data);
        this.plans.set(plans.data);
      },
      // Names fall back to generic labels; the forecast amounts are still correct.
      error: () => undefined,
    });
  }
}

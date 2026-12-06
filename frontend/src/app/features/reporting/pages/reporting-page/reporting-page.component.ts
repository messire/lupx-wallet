import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder } from '@angular/forms';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Money, formatMoney } from '@shared/money/money';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { isNegativeAmount, partiallyExcludedAccounts } from '../../reporting.models';
import { ExcludedAccount, TotalAmount } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { TotalViewComponent } from '../../components/total-view/total-view.component';
import {
  AnalyticsTotalIntent,
  AnalyticsTotalViewModel,
  TotalCurrentStatus,
  TotalExcludedViewModel,
  TotalHistoricalStatus,
} from '../../view-models/analytics-total.view-model';

/**
 * UC-19 (current total) and UC-21 (historical total for a date). Wallet names and
 * currency codes are fetched via the existing WalletsApiService/ReferenceDataApiService
 * (no duplicated HTTP calls), the same approach used in features/balance-history and
 * features/exchange-rates.
 */
@Component({
  selector: 'app-reporting',
  standalone: true,
  imports: [ThemeSlotComponent],
  templateUrl: './reporting-page.component.html',
  styleUrl: './reporting-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportingComponent implements OnInit {
  private readonly reportingService = inject(ReportingApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly formatDate = formatDateText;

  private readonly wallets = signal<Wallet[]>([]);
  private readonly currencies = signal<Currency[]>([]);

  // UC-19 — current total, loaded immediately when the screen opens.
  readonly currentTotal = signal<TotalAmount | null>(null);
  readonly currentLoading = signal(false);
  readonly currentError = signal<string | null>(null);
  /** The total cannot be computed — there is no primary wallet in the system (GET returns 404). */
  readonly currentNoPrimaryWallet = signal(false);

  // UC-21 — historical total for the selected date.
  readonly dateForm = this.formBuilder.nonNullable.group({ date: [''] });
  readonly historicalTotal = signal<TotalAmount | null>(null);
  readonly historicalLoading = signal(false);
  readonly historicalError = signal<string | null>(null);
  readonly historicalNoPrimaryWallet = signal(false);
  private readonly historicalDate = toSignal(this.dateForm.controls.date.valueChanges, { initialValue: this.dateForm.controls.date.value });

  /** Slot `analytics.total`: default renderer and its view model. */
  readonly totalRenderer = TotalViewComponent;
  readonly totalVm = computed<AnalyticsTotalViewModel>(() => {
    const current = this.currentTotal();
    let currentStatus: TotalCurrentStatus = 'idle';
    if (this.currentLoading()) {
      currentStatus = 'loading';
    } else if (this.currentNoPrimaryWallet()) {
      currentStatus = 'no-primary';
    } else if (this.currentError()) {
      currentStatus = 'error';
    } else if (current) {
      currentStatus = 'ready';
    }
    const historical = this.historicalTotal();
    let historicalStatus: TotalHistoricalStatus = 'empty';
    if (this.historicalNoPrimaryWallet()) {
      historicalStatus = 'no-primary';
    } else if (this.historicalError()) {
      historicalStatus = 'error';
    } else if (historical) {
      historicalStatus = 'ready';
    }
    return {
      current: {
        status: currentStatus,
        error: this.currentError(),
        data:
          currentStatus === 'ready' && current
            ? {
                amount: this.amount(current.amount),
                actualText: this.money(current.actualAmount),
                reservedText: current.reservedAmount ? this.money(current.reservedAmount) : null,
                ratesAsOfText: this.ratesNoteText(current),
                excluded: this.excluded(current),
              }
            : null,
      },
      historical: {
        date: this.historicalDate(),
        loading: this.historicalLoading(),
        status: historicalStatus,
        error: this.historicalError(),
        data:
          historicalStatus === 'ready' && historical
            ? {
                dateText: this.formatDate(historical.date),
                amount: this.amount(historical.amount),
                ratesAsOfText: this.formatDate(historical.ratesAsOfDate),
                excluded: this.excluded(historical),
              }
            : null,
      },
      links: { wallets: '/wallets', liquidity: '/dashboard/liquidity', forecast: '/analytics/forecast' },
    };
  });

  ngOnInit(): void {
    this.loadLookups();
    this.loadCurrent();
  }

  loadCurrent(): void {
    this.currentLoading.set(true);
    this.currentError.set(null);
    this.currentNoPrimaryWallet.set(false);

    this.reportingService.getTotalAmount().subscribe({
      next: (total) => {
        this.currentTotal.set(total);
        this.currentLoading.set(false);
      },
      error: (error: unknown) => {
        this.currentTotal.set(null);
        this.currentLoading.set(false);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.currentNoPrimaryWallet.set(true);
          return;
        }
        this.currentError.set(extractErrorMessage(error, 'Не удалось загрузить текущую сумму.'));
      },
    });
  }

  showHistorical(): void {
    const date = this.dateForm.getRawValue().date;
    if (!date || this.historicalLoading()) {
      return;
    }

    this.historicalLoading.set(true);
    this.historicalError.set(null);
    this.historicalNoPrimaryWallet.set(false);

    this.reportingService.getTotalAmount(date).subscribe({
      next: (total) => {
        this.historicalTotal.set(total);
        this.historicalLoading.set(false);
      },
      error: (error: unknown) => {
        this.historicalTotal.set(null);
        this.historicalLoading.set(false);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.historicalNoPrimaryWallet.set(true);
          return;
        }
        this.historicalError.set(extractErrorMessage(error, 'Не удалось загрузить сумму на дату.'));
      },
    });
  }

  isNegative(amount: string): boolean {
    return isNegativeAmount(amount);
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  walletName(walletId: string): string {
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? walletId;
  }

  /**
   * Accounts left out of the total for a missing rate, whose wallet still counts with its other accounts (ADR-0012);
   * a wholly excluded wallet is listed once, in excludedWallets.
   */
  excludedAccounts(total: TotalAmount): ExcludedAccount[] {
    return partiallyExcludedAccounts(total.excludedWallets, total.excludedAccounts);
  }

  /**
   * "Rate as of ..." note — shown only when the actual rate date (`ratesAsOfDate`)
   * differs from the requested date (for the current total, the requested date is
   * today, and `total.date` is null in that case).
   */
  ratesNote(total: TotalAmount): string | null {
    const requestedDate = total.date ?? this.today();
    return total.ratesAsOfDate !== requestedDate ? total.ratesAsOfDate : null;
  }

  onTotalAction(intent: AnalyticsTotalIntent): void {
    switch (intent.type) {
      case 'retry-current':
        this.loadCurrent();
        break;
      case 'date':
        this.dateForm.controls.date.setValue(intent.date);
        break;
      case 'show-historical':
        this.showHistorical();
        break;
    }
  }

  private money(value: Money): string {
    return formatMoney(value, this.currencyCode(value.currencyId));
  }

  private amount(value: Money): { text: string; negative: boolean } {
    return { text: this.money(value), negative: this.isNegative(value.amount) };
  }

  private ratesNoteText(total: TotalAmount): string | null {
    const note = this.ratesNote(total);
    return note ? this.formatDate(note) : null;
  }

  private excluded(total: TotalAmount): TotalExcludedViewModel {
    return {
      wallets: total.excludedWallets.map((excluded) => ({ walletId: excluded.walletId, text: `${this.walletName(excluded.walletId)} — ${excluded.reason}` })),
      accounts: this.excludedAccounts(total).map((excluded) => ({
        accountId: excluded.accountId,
        text: `${this.walletName(excluded.walletId)} · счёт ${this.currencyCode(excluded.currencyId)} — ${excluded.reason}`,
      })),
    };
  }

  private loadLookups(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe((page) => this.wallets.set(page.data));
    this.referenceDataService.listCurrencies({ limit: 100 }).subscribe((page) => this.currencies.set(page.data));
  }

  private today(): string {
    return new Date().toISOString().slice(0, 10);
  }
}

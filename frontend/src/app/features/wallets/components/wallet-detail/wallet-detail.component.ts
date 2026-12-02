import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { BalanceSnapshot } from '../../../../data-access/balance-history/balance-history-api.models';
import { BalanceHistoryApiService } from '../../../../data-access/balance-history/balance-history-api.service';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { Currency, OperationBehaviorKind, OperationType, ReferenceItem } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, compareAmounts, formatMoney, isPositiveAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { WalletMenuAction, isoDate, walletAccentColor, walletIcon } from '../../wallets.models';

type LoadStatus = 'loading' | 'success' | 'error';

interface Block<T> {
  status: LoadStatus;
  data: T | null;
  error: string | null;
  /** The server returned more rows than one page for the window — the block is not the full list. */
  partial: boolean;
}

const loading = <T>(): Block<T> => ({ status: 'loading', data: null, error: null, partial: false });

/** Window of the detail's history and recent operations (days back from today). */
export const WALLET_DETAIL_WINDOW_DAYS = 30;
/** Rows shown in each detail list; the full lists live on «Операции» and «Аналитика». */
const VISIBLE_ROWS = 8;
/** One page covers a 30-day window of daily snapshots; more rows mark the block `partial`. */
const PAGE_LIMIT = 100;

/**
 * Wallet detail (UI v2, docs/design/v2/03 §3.1 «Деталь»), opened from a card as an in-page drawer
 * (`/wallets?wallet=<id>`): the routes file is outside the wallet feature, see implementation-status W3.
 *
 * Reads only existing endpoints: `GET /wallets/{id}` (R4 — also works for an archived wallet that is
 * not in the current list), `GET /wallets/{id}/balance-history` and `GET /operations?walletId=` for the
 * last 30 days. Reserve and free funds of the wallet come from the page's `GET /reporting/free-funds`
 * (`WalletFreeFunds`, in the wallet currency) — nothing is computed here. Lifecycle commands are
 * emitted to the page, which owns the existing dialogs and their rules.
 */
@Component({
  selector: 'app-wallet-detail',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './wallet-detail.component.html',
  styleUrl: './wallet-detail.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WalletDetailComponent {
  private readonly walletsService = inject(WalletsApiService);
  private readonly balanceHistoryService = inject(BalanceHistoryApiService);
  private readonly operationsService = inject(OperationsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);

  readonly walletId = input.required<string>();
  /** Bumped by the page after a mutation of this wallet, to re-read it. */
  readonly reloadKey = input(0);
  /** This wallet's entry of `GET /reporting/free-funds`, `null` when the report has none for it. */
  readonly freeFunds = input<WalletFreeFunds | null>(null);
  /** State of the free-funds report on the page. */
  readonly freeFundsStatus = input<'loading' | 'success' | 'no-primary' | 'error'>('loading');
  readonly currencies = input<Currency[]>([]);
  readonly walletTypes = input<ReferenceItem[]>([]);

  readonly action = output<{ action: WalletMenuAction; wallet: Wallet }>();
  /** The wallet no longer exists (404): the page closes the panel and refreshes the list. */
  readonly missing = output<void>();

  protected readonly formatMoney = formatMoney;
  protected readonly walletIcon = walletIcon;
  protected readonly accentColor = walletAccentColor;
  protected readonly windowDays = WALLET_DETAIL_WINDOW_DAYS;

  readonly wallet = signal<Block<Wallet>>(loading());
  readonly history = signal<Block<BalanceSnapshot[]>>(loading());
  readonly operations = signal<Block<Operation[]>>(loading());

  private readonly operationTypes = signal<OperationType[]>([]);
  private readonly behaviorKinds = signal<OperationBehaviorKind[]>([]);

  private subscriptions = new Subscription();

  readonly currencyCode = computed(() => {
    const wallet = this.wallet().data;
    return wallet ? this.currencies().find((currency) => currency.id === wallet.currencyId)?.code : undefined;
  });

  readonly walletTypeName = computed(() => {
    const wallet = this.wallet().data;
    return wallet ? (this.walletTypes().find((type) => type.id === wallet.walletTypeId)?.name ?? '') : '';
  });

  /** Newest first when the window is complete; a partial page keeps the server order (no false "latest"). */
  readonly visibleHistory = computed(() => this.newestFirst(this.history()));
  /** GET /operations is already newest first, so the first page holds the latest rows even when partial. */
  readonly visibleOperations = computed(() => (this.operations().data ?? []).slice(0, VISIBLE_ROWS));

  readonly hasDeficit = computed(() => {
    const funds = this.freeFunds();
    return !!funds && isPositiveAmount(funds.deficit.amount);
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.subscriptions.unsubscribe());

    this.referenceDataService.listOperationTypes({ limit: 100 }).subscribe({
      next: (page) => this.operationTypes.set(page.data),
      error: () => this.operationTypes.set([]),
    });
    this.referenceDataService.listOperationBehaviorKinds().subscribe({
      next: (kinds) => this.behaviorKinds.set(kinds),
      error: () => this.behaviorKinds.set([]),
    });

    effect(() => {
      const walletId = this.walletId();
      this.reloadKey();
      untracked(() => this.load(walletId));
    });
  }

  private load(walletId: string): void {
    // A newer wallet/reload cancels the requests in flight, so a late answer never overwrites a newer one.
    this.subscriptions.unsubscribe();
    this.subscriptions = new Subscription();
    const keepPrevious = this.wallet().data?.id === walletId;
    this.wallet.update((block) => (keepPrevious ? { ...block, status: 'loading' } : loading()));
    this.history.set(loading());
    this.operations.set(loading());

    this.subscriptions.add(
      this.walletsService.get(walletId).subscribe({
        next: (wallet) => this.wallet.set({ status: 'success', data: wallet, error: null, partial: false }),
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 404) {
            this.missing.emit();
            return;
          }
          this.wallet.set({ status: 'error', data: null, error: extractErrorMessage(error, 'Не удалось загрузить кошелёк.'), partial: false });
        },
      }),
    );

    const from = isoDate(WALLET_DETAIL_WINDOW_DAYS);
    const to = isoDate();
    this.subscriptions.add(
      this.balanceHistoryService.listHistory(walletId, from, to, { limit: PAGE_LIMIT }).subscribe({
        next: (page) => this.history.set({ status: 'success', data: page.data, error: null, partial: page.pagination.hasMore }),
        error: (error: unknown) =>
          this.history.set({ status: 'error', data: null, error: extractErrorMessage(error, 'Не удалось загрузить историю баланса.'), partial: false }),
      }),
    );
    this.subscriptions.add(
      this.operationsService.list({ walletId, dateFrom: from, dateTo: to, limit: PAGE_LIMIT }).subscribe({
        next: (page) => this.operations.set({ status: 'success', data: page.data, error: null, partial: page.pagination.hasMore }),
        error: (error: unknown) =>
          this.operations.set({ status: 'error', data: null, error: extractErrorMessage(error, 'Не удалось загрузить операции.'), partial: false }),
      }),
    );
  }

  retry(): void {
    this.load(this.walletId());
  }

  emit(action: WalletMenuAction): void {
    const wallet = this.wallet().data;
    if (wallet) {
      this.action.emit({ action, wallet });
    }
  }

  private newestFirst<T>(block: Block<T[]>): T[] {
    const rows = block.data ?? [];
    return (block.partial ? rows : [...rows].reverse()).slice(0, VISIBLE_ROWS);
  }

  // ---- Display helpers (no business rules) ----

  protected money(value: Money): string {
    return formatMoney(value, this.currencyCode());
  }

  protected isNegative(value: Money): boolean {
    return compareAmounts(value.amount, '0') < 0;
  }

  private behaviorCode(operation: Operation): string {
    const type = this.operationTypes().find((candidate) => candidate.id === operation.operationTypeId);
    return this.behaviorKinds().find((kind) => kind.id === type?.behaviorKindId)?.code ?? '';
  }

  protected operationTitle(operation: Operation): string {
    if (operation.isCorrection) {
      return this.isNegative(operation.amount) ? 'Неизвестные траты' : 'Неизвестные доходы';
    }
    return this.operationTypes().find((type) => type.id === operation.operationTypeId)?.name ?? 'Операция';
  }

  /** "+" income, "−" expense, the stored sign for an adjustment/correction; a transfer leg stays neutral. */
  protected operationAmount(operation: Operation): string {
    const text = this.money(operation.amount);
    if (operation.isCorrection || this.behaviorCode(operation) === 'Adjustment') {
      return this.isNegative(operation.amount) ? `−${text.slice(1)}` : `+${text}`;
    }
    const code = operation.transferId ? 'Transfer' : this.behaviorCode(operation);
    return code === 'Income' ? `+${text}` : code === 'Expense' ? `−${text}` : text;
  }

  protected operationTone(operation: Operation): 'positive' | 'negative' | 'neutral' {
    const amount = this.operationAmount(operation);
    return amount.startsWith('+') ? 'positive' : amount.startsWith('−') ? 'negative' : 'neutral';
  }

  protected operationMeta(operation: Operation): string {
    const parts = [operation.operationDate];
    if (operation.transferId) {
      parts.push('часть перевода');
    } else if (operation.isCorrection) {
      parts.push('система');
    }
    if (operation.isDeleted) {
      parts.push('удалена');
    }
    return parts.join(' · ');
  }
}

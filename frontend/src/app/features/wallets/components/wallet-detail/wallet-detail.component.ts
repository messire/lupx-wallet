import { kindHasDescription, normalizeDescription } from '../../../../data-access/operations/operation-description';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { Subscription } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { WalletDisplayBalancePoint } from '../../../../data-access/balance-history/balance-history-api.models';
import { BalanceHistoryApiService } from '../../../../data-access/balance-history/balance-history-api.service';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { Currency, OperationType, ReferenceItem } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Account, Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, compareAmounts, formatMoney, isPositiveAmount, trimFractionZeros } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import {
  OperationRow,
  TransferLabelLookups,
  toOperationRows,
  transferAmountText,
  transferFeeText,
  transferRouteText,
  transferSideForWallet,
} from '@shared/transfers/transfer-rows';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import {
  WalletAccountActionEvent,
  WalletMenuAction,
  WalletReservePosition,
  WalletReservePositions,
  WalletShare,
  accountActionFor,
  isoDate,
  walletAccentColor,
  walletIcon,
} from '../../wallets.models';
import { ReserveMissingRate } from '../../../../data-access/reporting/financial-plan.models';
import {
  WalletDetailAccountViewModel,
  WalletDetailIntent,
  WalletDetailLink,
  WalletDetailOperationViewModel,
  WalletDetailReservePositionViewModel,
  WalletDetailViewModel,
  WalletDetailWalletViewModel,
} from '../../view-models/wallets-detail.view-model';
import { WalletDetailViewComponent } from '../wallet-detail-view/wallet-detail-view.component';
import { ContextMenuGestures } from '@shared/ui/context-menu/context-menu-gestures';
import { ContextMenuRequest } from '@shared/ui/context-menu/context-menu.models';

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
 * Wallet detail (UI v2, docs/design/v2/03 §3.1 «Деталь»): the panel of the selected wallet beside the rows (#163), or
 * the drawer over the list on a narrow screen (`/wallets?wallet=<id>`; the routes file is outside the wallet feature).
 * A quick switch between wallets never shows a late answer: a new wallet cancels the requests in flight (load()).
 *
 * Reads only existing endpoints: `GET /wallets/{id}` (R4 — also works for an archived wallet that is
 * not in the current list; with its accounts, ADR-0012 §1), `GET /wallets/{id}/display-balance-history`
 * (one history in the display currency at the rate of each date, К5) and `GET /operations?walletId=` for
 * the last 30 days. Reserve and free funds of the wallet come from the page's `GET /reporting/free-funds`
 * (`WalletFreeFunds`) — nothing is computed here; every amount is labelled with its own currency.
 * Lifecycle commands of the wallet and of its accounts are emitted to the page, which owns the dialogs.
 *
 * Owner of slot `wallets.detail` (ADR-0015 §4): keeps the request state and builds the view model; the markup is the
 * default renderer WalletDetailViewComponent (or the active theme's renderer).
 */
@Component({
  selector: 'app-wallet-detail',
  standalone: true,
  imports: [ThemeSlotComponent],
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
  /** #163: `panel` beside the rows (names the wallet itself) or `drawer` over the list on a narrow screen. */
  readonly layout = input<'panel' | 'drawer'>('drawer');
  /** #163: the wallet's share in the summary, null when there is no correct figure (then nothing is shown). */
  readonly share = input<WalletShare | null>(null);
  /** #163: the reserve positions of this wallet (the page reads the funds once for every wallet). */
  readonly reservePositions = input<WalletReservePositions>({ status: 'loading', partial: false, positions: [] });
  /** Bumped by the page after a mutation of this wallet, to re-read it. */
  readonly reloadKey = input(0);
  /** This wallet's entry of `GET /reporting/free-funds`, `null` when the report has none for it. */
  readonly freeFunds = input<WalletFreeFunds | null>(null);
  /** State of the free-funds report on the page. */
  readonly freeFundsStatus = input<'loading' | 'success' | 'no-primary' | 'error'>('loading');
  readonly currencies = input<Currency[]>([]);
  readonly walletTypes = input<ReferenceItem[]>([]);
  /** The page's wallets — names of the other side of a transfer in the history. */
  readonly wallets = input<readonly Wallet[]>([]);
  /** The outcome of an account action (archived / deleted), declared here, so it lives with the drawer (C1; shown by the toast layer, #135). */
  readonly notice = input<string | null>(null);
  readonly noticeDismissed = output<void>();
  /**
   * The outcome of a wallet action started here (saved, made primary, archived) and the «Сделать основным» error: shown
   * in «Настройки» — the page toast and error are under the drawer (C1).
   */
  readonly walletNotice = input<string | null>(null);
  readonly walletError = input<string | null>(null);
  readonly walletNoticeDismissed = output<void>();

  readonly action = output<{ action: WalletMenuAction; wallet: Wallet }>();
  /** «Удалить»/«Архивировать» of one account (М16, К8); the page confirms and calls the API. */
  readonly accountAction = output<WalletAccountActionEvent>();
  /** The wallet no longer exists (404): the page closes the panel and refreshes the list. */
  readonly missing = output<void>();
  /**
   * The wallet context menu asked on the header (issue #65 §2: right click, touch long press, ContextMenu key /
   * Shift+F10): the page opens the same menu as on the cards and handles its items.
   */
  readonly contextMenu = output<{ wallet: Wallet; request: ContextMenuRequest }>();

  private readonly headerGestures = new ContextMenuGestures<null>('[data-wallet-header]', (_key, request) => {
    const wallet = this.wallet().data;
    if (wallet) {
      this.contextMenu.emit({ wallet, request });
    }
  });

  /** Default renderer of slot `wallets.detail` (ADR-0015 §4). */
  readonly renderer = WalletDetailViewComponent;

  readonly wallet = signal<Block<Wallet>>(loading());
  readonly history = signal<Block<WalletDisplayBalancePoint[]>>(loading());
  readonly operations = signal<Block<Operation[]>>(loading());

  private readonly typesStore = inject(OperationTypesStore);
  /**
   * Wallets of the other side of a transfer missing from `wallets` (the page lists only active or only archived ones):
   * loaded once with the archived ones, so an archived wallet is named, not «другой кошелёк» (UC-03, UC-16).
   */
  private readonly otherWallets = signal<readonly Wallet[]>([]);
  private otherWalletsRequested = false;

  private subscriptions = new Subscription();

  /** Code of the display currency (ADR-0012 М4) — the wallet balance and its history are in it. */
  readonly currencyCode = computed(() => {
    const wallet = this.wallet().data;
    return wallet ? this.codeOf(wallet.displayCurrencyId) : undefined;
  });

  /** All accounts, archived ones last (they stay in the balance and history, К8). */
  readonly accounts = computed<Account[]>(() => {
    const accounts = this.wallet().data?.accounts ?? [];
    return [...accounts.filter((account) => !account.isArchived), ...accounts.filter((account) => account.isArchived)];
  });

  /** Accounts left out of the wallet balance for a missing rate (their currency codes). */
  readonly excludedAccountCodes = computed(() => {
    const wallet = this.wallet().data;
    if (!wallet) {
      return [];
    }
    return wallet.excludedAccountIds.map((id) => {
      const account = wallet.accounts.find((candidate) => candidate.id === id);
      return account ? (this.codeOf(account.currencyId) ?? 'счёт') : 'счёт';
    });
  });

  readonly walletTypeName = computed(() => {
    const wallet = this.wallet().data;
    return wallet ? (this.walletTypes().find((type) => type.id === wallet.walletTypeId)?.name ?? '') : '';
  });

  /** Newest first when the window is complete; a partial page keeps the server order (no false "latest"). */
  readonly visibleHistory = computed(() => this.newestFirst(this.history()));
  /**
   * GET /operations is already newest first, so the first page holds the latest rows even when partial. A transfer is
   * one row or one row per side of this wallet (`TRANSFER_ROW_MODE`, shared/transfers/transfer-rows).
   */
  readonly visibleOperations = computed<OperationRow[]>(() =>
    toOperationRows(this.operations().data ?? [], { walletId: this.walletId() }).slice(0, VISIBLE_ROWS),
  );

  readonly hasDeficit = computed(() => {
    const funds = this.freeFunds();
    return !!funds && isPositiveAmount(funds.deficit.amount);
  });

  /** View model of slot `wallets.detail`: the blocks above as display data (amounts formatted, flags from the server). */
  readonly vm = computed<WalletDetailViewModel>(() => {
    const state = this.wallet();
    const operations = this.operations();
    const history = this.history();
    return {
      layout: this.layout(),
      status: state.data ? 'success' : state.status,
      error: state.error,
      refreshing: !!state.data && state.status === 'loading',
      windowDays: WALLET_DETAIL_WINDOW_DAYS,
      wallet: state.data ? this.walletView(state.data) : null,
      operations: {
        status: operations.status,
        error: operations.error,
        rows: operations.status === 'success' ? this.visibleOperations().map((row) => this.operationView(row)) : [],
        partial: operations.partial,
      },
      history: {
        status: history.status,
        error: history.error,
        points:
          history.status === 'success'
            ? this.visibleHistory().map((point) => ({
                date: point.date,
                amount: point.balance.amount,
                balanceText: this.money(point.balance),
                negative: this.isNegative(point.balance),
                excludedText: point.excludedAccountIds.length > 0 ? this.excludedCodes(point) : null,
              }))
            : [],
        partial: history.partial,
        newestFirst: !history.partial,
      },
      accountNotice: this.notice(),
      walletNotice: this.walletNotice(),
      walletError: this.walletError(),
    };
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.subscriptions.unsubscribe();
      this.headerGestures.cancel();
    });

    this.typesStore.ensureLoaded();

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
      this.balanceHistoryService.listDisplayHistory(walletId, from, to, { limit: PAGE_LIMIT }).subscribe({
        next: (page) => this.history.set({ status: 'success', data: page.data, error: null, partial: page.pagination.hasMore }),
        error: (error: unknown) =>
          this.history.set({ status: 'error', data: null, error: extractErrorMessage(error, 'Не удалось загрузить историю баланса.'), partial: false }),
      }),
    );
    this.subscriptions.add(
      this.operationsService.list({ walletId, dateFrom: from, dateTo: to, limit: PAGE_LIMIT }).subscribe({
        next: (page) => {
          this.operations.set({ status: 'success', data: page.data, error: null, partial: page.pagination.hasMore });
          this.loadMissingTransferWallets(page.data);
        },
        error: (error: unknown) =>
          this.operations.set({ status: 'error', data: null, error: extractErrorMessage(error, 'Не удалось загрузить операции.'), partial: false }),
      }),
    );
  }

  retry(): void {
    this.load(this.walletId());
  }

  private findWallet(walletId: string): Wallet | undefined {
    return this.wallets().find((wallet) => wallet.id === walletId) ?? this.otherWallets().find((wallet) => wallet.id === walletId);
  }

  private loadMissingTransferWallets(operations: readonly Operation[]): void {
    if (this.otherWalletsRequested) {
      return;
    }
    const missing = operations.some(
      (operation) =>
        operation.kind === 'Transfer' &&
        [operation.walletId, operation.transfer?.targetWalletId].some(
          (id) => !!id && id !== this.walletId() && !this.findWallet(id),
        ),
    );
    if (!missing) {
      return;
    }
    this.otherWalletsRequested = true;
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe({
      next: (page) => this.otherWallets.set(page.data),
      error: () => this.otherWallets.set([]),
    });
  }

  emit(action: WalletMenuAction): void {
    const wallet = this.wallet().data;
    if (wallet) {
      this.action.emit({ action, wallet });
    }
  }

  emitAccount(action: 'archive' | 'delete', account: Account): void {
    const wallet = this.wallet().data;
    if (wallet) {
      this.accountAction.emit({ action, wallet, account });
    }
  }

  /** Intents of the slot renderer. */
  onAction(intent: WalletDetailIntent): void {
    switch (intent.type) {
      case 'retry':
        this.retry();
        break;
      case 'context-menu':
        this.headerGestures.contextMenu(intent.event, null);
        break;
      case 'pointer':
        this.headerGestures.pointer(intent.phase, intent.event, null);
        break;
      case 'keydown':
        this.headerGestures.keydown(intent.event, null);
        break;
      case 'command':
        this.emit(intent.command);
        break;
      case 'account': {
        const account = this.wallet().data?.accounts.find((candidate) => candidate.id === intent.accountId);
        if (account) {
          this.emitAccount(intent.action, account);
        }
        break;
      }
      case 'dismiss-notice':
        if (intent.notice === 'account') {
          this.noticeDismissed.emit();
        } else {
          this.walletNoticeDismissed.emit();
        }
        break;
    }
  }

  private walletView(wallet: Wallet): WalletDetailWalletViewModel {
    const funds = this.freeFunds();
    const link = (path: string, query: Record<string, string> | null = null): WalletDetailLink => ({ path, query });
    return {
      id: wallet.id,
      name: wallet.name,
      icon: walletIcon(wallet.icon),
      color: walletAccentColor(wallet.color),
      typeName: this.walletTypeName(),
      currencyCode: this.currencyCode() ?? '',
      isPrimary: wallet.isPrimary,
      isArchived: wallet.isArchived,
      includeInTotal: wallet.includeInTotal,
      description: wallet.purposeDescription || null,
      balanceText: this.money(wallet.currentBalance),
      balanceNegative: this.isNegative(wallet.currentBalance),
      ratesAsOfText: wallet.balanceRatesAsOfDate ? this.formatDate(wallet.balanceRatesAsOfDate) : null,
      excludedAccountCodes: this.excludedAccountCodes(),
      funds: {
        status: this.freeFundsStatus(),
        values: funds ? { reservedText: this.money(funds.reserved), freeText: this.money(funds.free), freeNegative: this.isNegative(funds.free) } : null,
        deficitText: funds && this.hasDeficit() ? this.money(funds.deficit) : null,
        missingRates: (funds?.reserveMissingRates ?? []).map((pair) => this.missingRateText(pair)),
      },
      share: this.share(),
      reserves: {
        status: this.reservePositions().status,
        partial: this.reservePositions().partial,
        positions: this.reservePositions().positions.map((position) => this.positionView(wallet, position)),
      },
      accounts: this.accounts().map((account) => this.accountView(wallet, account)),
      links: {
        addOperation: link('/operations', { create: 'operation', kind: 'Expense', walletId: wallet.id }),
        transfer: link('/operations/transfers', { create: 'transfer', sourceWalletId: wallet.id }),
        statedBalance: link('/operations', { create: 'stated-balance', walletId: wallet.id }),
        allOperations: link('/operations', { walletId: wallet.id }),
        transfers: link('/operations/transfers', { walletId: wallet.id }),
        balanceHistory: link('/analytics/balance'),
        funds: link('/funds'),
        audit: link('/settings/audit', { entityType: 'Wallet', entityId: wallet.id }),
      },
    };
  }

  private accountView(wallet: Wallet, account: Account): WalletDetailAccountViewModel {
    return {
      id: account.id,
      currencyCode: this.accountCode(account),
      archived: account.isArchived,
      primary: account.id === wallet.primaryAccountId,
      excluded: this.isExcluded(account),
      accountingStartText: this.formatDate(account.accountingStartDate),
      balanceText: this.money(account.currentBalance),
      negative: this.isNegative(account.currentBalance),
      action: accountActionFor(wallet, account),
      statedBalance: { path: '/operations', query: { create: 'stated-balance', walletId: wallet.id, accountId: account.id } },
    };
  }

  /**
   * A reserve position as the server gives it (ADR-0032 §2–§3): nominal in its currency, the coverage by account in the
   * account currencies (listed, not added), the uncovered part, the pairs without a rate. «Весь кошелёк» stays so even
   * when one account covers it.
   */
  private positionView(wallet: Wallet, position: WalletReservePosition): WalletDetailReservePositionViewModel {
    const allocation = position.allocation;
    const account = allocation.accountId ? wallet.accounts.find((candidate) => candidate.id === allocation.accountId) : undefined;
    const coverage = allocation.coverage ?? [];
    const otherCurrency = coverage.some((part) => part.amount.currencyId !== allocation.amount.currencyId);
    return {
      id: allocation.id,
      fundName: position.fundName,
      targetText: allocation.accountId === null ? 'Весь кошелёк' : `Счёт ${account ? this.accountCode(account) : ''}`.trim(),
      nominalText: this.money(allocation.amount),
      equivalentText: otherCurrency ? coverage.map((part) => this.money(part.amount)).join(' + ') : null,
      deficitText: isPositiveAmount(allocation.deficit.amount) ? this.money(allocation.deficit) : null,
      missingRates: (allocation.missingRates ?? []).map((pair) => this.missingRateText(pair)),
    };
  }

  /** «EUR → USD: 300.00 EUR» — the pair without a current rate and the affected amount (in the «from» currency). */
  private missingRateText(pair: ReserveMissingRate): string {
    return `${this.codeOf(pair.fromCurrencyId) ?? '?'} → ${this.codeOf(pair.toCurrencyId) ?? '?'}: ${this.money(pair.amount)}`;
  }

  private operationView(row: OperationRow): WalletDetailOperationViewModel {
    return {
      key: row.key,
      title: this.operationTitle(row),
      description: kindHasDescription(row.operation.kind) ? normalizeDescription(row.operation.description) : null,
      meta: this.operationMeta(row),
      amountText: this.operationAmount(row),
      tone: this.operationTone(row),
      deleted: row.operation.isDeleted,
    };
  }

  private newestFirst<T>(block: Block<T[]>): T[] {
    const rows = block.data ?? [];
    return (block.partial ? rows : [...rows].reverse()).slice(0, VISIBLE_ROWS);
  }

  // ---- Display helpers (no business rules) ----

  private codeOf(currencyId: string): string | undefined {
    return this.currencies().find((currency) => currency.id === currencyId)?.code;
  }

  /** Every amount carries its own currency: the wallet in the display currency, an account or an operation in theirs. */
  private money(value: Money): string {
    // Padding zeros of a converted sum ("0.00000") are dropped; formatMoney rounds it to the currency for display (М19).
    return formatMoney({ ...value, amount: trimFractionZeros(value.amount) }, value.currencyCode ?? this.codeOf(value.currencyId));
  }

  private formatDate(isoDate: string | null | undefined): string {
    return formatDateText(isoDate);
  }

  private accountCode(account: Account): string {
    return this.codeOf(account.currencyId) ?? '';
  }

  private isExcluded(account: Account): boolean {
    return this.wallet().data?.excludedAccountIds.includes(account.id) ?? false;
  }

  /** Currency codes of the accounts a point of the history leaves out for a missing rate. */
  private excludedCodes(point: WalletDisplayBalancePoint): string {
    const accounts = this.wallet().data?.accounts ?? [];
    return point.excludedAccountIds
      .map((id) => {
        const account = accounts.find((candidate) => candidate.id === id);
        return account ? (this.codeOf(account.currencyId) ?? '') : '';
      })
      .filter(Boolean)
      .join(', ');
  }

  private isNegative(value: Money): boolean {
    return compareAmounts(value.amount, '0') < 0;
  }

  private readonly transferLookups: TransferLabelLookups = {
    walletName: (walletId) =>
      walletId === this.walletId()
        ? (this.wallet().data?.name ?? 'Кошелёк')
        : (this.findWallet(walletId)?.name ?? 'другой кошелёк'),
    currencyCode: (currencyId) => this.codeOf(currencyId),
    money: (value) => this.money(value),
  };

  private operationTitle(row: OperationRow): string {
    const operation = row.operation;
    if (operation.kind === 'StatedBalanceCorrection') {
      return this.isNegative(operation.amount) ? 'Неизвестные траты' : 'Неизвестные доходы';
    }
    if (operation.kind === 'Transfer') {
      // Issue #120: the fee is shown in the history of both wallets, in the row of the transfer (never a row of its own).
      const fee = transferFeeText(operation, this.transferLookups);
      return `Перевод: ${transferRouteText(operation, this.transferLookups)}${fee ? ` · ${fee.charAt(0).toLowerCase()}${fee.slice(1)}` : ''}`;
    }
    return this.typesStore.byId(operation.operationTypeId) ? this.typesStore.path(operation.operationTypeId) : 'Операция';
  }

  /**
   * "+" income, "−" expense, the stored sign for an adjustment/correction. A transfer: the amount of this wallet's side
   * («−100 EUR» or «+110 USD»), both amounts when both accounts are in this wallet.
   */
  private operationAmount(row: OperationRow): string {
    const operation = row.operation;
    if (operation.kind === 'Transfer') {
      const side = row.side === 'both' || row.side === null ? transferSideForWallet(operation, this.walletId()) : row.side;
      return transferAmountText(operation, side, this.transferLookups);
    }
    const text = this.money(operation.amount);
    if (operation.kind === 'StatedBalanceCorrection' || operation.kind === 'DeltaAdjustment') {
      return this.isNegative(operation.amount) ? `−${text.slice(1)}` : `+${text}`;
    }
    return operation.kind === 'Income' ? `+${text}` : operation.kind === 'Expense' ? `−${text}` : text;
  }

  private operationTone(row: OperationRow): 'positive' | 'negative' | 'neutral' {
    const amount = this.operationAmount(row);
    return amount.startsWith('+') ? 'positive' : amount.startsWith('−') ? 'negative' : 'neutral';
  }

  private operationMeta(row: OperationRow): string {
    const operation = row.operation;
    const parts = [operation.operationDate];
    const spills = operation.postings.filter((posting) => posting.role === 'Spill');
    if (spills.length > 0) {
      const written = operation.postings.filter((posting) => posting.role === 'Main' || posting.role === 'Spill');
      parts.push(`списано со счетов: ${written.map((posting) => this.money({ ...posting.amount, amount: posting.amount.amount.replace(/^-/, '') })).join(', ')}`);
    }
    if (operation.kind === 'StatedBalanceCorrection') {
      parts.push('система');
    }
    if (operation.isDeleted) {
      parts.push('удалена');
    }
    return parts.join(' · ');
  }
}

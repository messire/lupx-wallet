import { Component, computed, DestroyRef, effect, ElementRef, HostListener, inject, OnInit, signal, untracked, viewChild } from '@angular/core';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { finalize, Observable, Subscription } from 'rxjs';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { amountValidator, compareAmounts, formatMoney, isPositiveAmount, Money, trimFractionZeros } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { CurrencyOption } from '@shared/currencies/currency-option';
import { CurrencySelectComponent } from '@shared/currencies/currency-select/currency-select.component';
import { AvailableCurrency, Currency, ReferenceItem } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { CreateAccountRequest, CreateWalletRequest, UpdateWalletRequest, Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { FreeFunds, WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { WalletDetailComponent } from '../../components/wallet-detail/wallet-detail.component';
import {
  activeAccounts,
  isLegacyIcon,
  orderWallets,
  toTransferWalletOptions,
  WALLET_ICON_OPTIONS,
  walletAccentColor,
  WalletAccountActionEvent,
  walletIcon,
  WalletListTab,
  WalletMenuAction,
  WalletTransferOption,
  WALLET_CONTEXT_ACTION_PARAM,
  WalletContextAction,
  isWalletContextAction,
  walletContextMenuEntries,
  walletContextRoute,
} from '../../wallets.models';
import { ContextMenuComponent } from '@shared/ui/context-menu/context-menu.component';
import { ContextMenuEntry, ContextMenuRequest, contextMenuRequest, isContextMenuKey } from '@shared/ui/context-menu/context-menu.models';
import { LongPress } from '@shared/ui/context-menu/long-press';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { WalletTypeCreateDialogComponent } from '../../components/wallet-type-create-dialog/wallet-type-create-dialog.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { ColorInputComponent } from '@shared/ui/color-input/color-input.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { CreateTransferRequest } from '../../../../data-access/transfers/transfers-api.models';
import { TransfersApiService } from '../../../../data-access/transfers/transfers-api.service';
import { TransferFormComponent } from '@shared/transfers/transfer-form/transfer-form.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { MotionEventsService } from '../../../../core/motion/motion-events.service';
import { WalletsListComponent } from '../../components/wallets-list/wallets-list.component';
import { WalletCardViewModel, WalletsListIntent, WalletsListViewModel } from '../../view-models/wallets-list.view-model';
import { WALLET_CARD_ATTRIBUTE } from '../../view-models/wallet-card-gesture.directive';
import { ThemeService } from '../../../../core/theme/theme.service';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { WalletReservePositions, WalletShare, walletShare } from '../../wallets.models';

/** An action awaiting user confirmation before an irreversible API call. */
interface PendingWalletAction {
  walletId: string;
  action: 'archive' | 'delete';
}

/** State of the page's free-funds summary (`GET /reporting/free-funds`); 404 = no primary wallet yet. */
interface FreeFundsState {
  status: 'loading' | 'success' | 'no-primary' | 'error';
  data: FreeFunds | null;
  error: string | null;
}

/**
 * UC-01 (create), UC-02…UC-05 (edit, archive, set primary, delete) and UC-07 (list) —
 * docs/requirements/user-scenarios.md. walletTypeId is chosen from the ReferenceData module's
 * wallet-type list; the dropdown ends with "+ добавить новый", which opens a dialog and selects the
 * created type (ADR-0009 §7; the same list is managed on features/reference-data). A new wallet's
 * currency is chosen by code from the list of available currencies provided by the exchange-rate
 * service (ADR-0004 §7) — the server activates it on creation, so that picker has no "add" row.
 *
 * Stage 2 (ADR-0012, ADR-0013): a wallet is a set of accounts. The currency of a wallet is no longer
 * changed (UC-06 is replaced): «Добавить счёт» adds an account in another currency (picked by code from
 * the available list, like a new wallet), an account without operations is deleted and one with
 * operations archived (М16, К8). The display currency — any active currency (М14, К6) — is a field of
 * «Изменить», whose dropdown ends with "+ добавить новый" activating one more currency. Balances are
 * shown in the display currency; each amount is labelled with the currency of its own Money.
 *
 * UI v2 (docs/design/v2/03 §3.1): a summary of actual/reserved/free funds in the primary currency
 * from `GET /reporting/free-funds` (its own loading/error state, incompleteness when wallets are
 * excluded for a missing rate), tabs «Активные»/«Архивные», cards with the wallet's free funds and
 * reserve in its own currency. Issue #163: the wallets are compact rows (slot `wallets.list`) and the selected one is
 * shown in one detail panel beside them (WalletDetailComponent, `?wallet=<id>`; without the parameter — the first
 * visible wallet); a narrow content area shows the list alone and opens the detail over it (the drawer) on a tap.
 * app.routes.ts is outside this feature. The create/edit forms open in a drawer and ask before discarding unsaved input.
 */
@Component({
  selector: 'app-wallets',
  standalone: true,
  imports: [
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    ColorInputComponent,
    ReactiveFormsModule,
    FormsModule,
    RouterLink,
    CurrencySelectComponent,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    CheckboxComponent,
    DialogComponent,
    EmptyStateComponent,
    LoadingStateComponent,
    ErrorStateComponent,
    SkeletonComponent,
    ToastComponent,
    WalletTypeCreateDialogComponent,
    IconComponent,
    WalletDetailComponent,
    TransferFormComponent,
    ThemeSlotComponent,
    ContextMenuComponent,
    NgTemplateOutlet,
  ],
  templateUrl: './wallets-page.component.html',
  styleUrl: './wallets-page.component.scss',
})
export class WalletsComponent implements OnInit {
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly reportingService = inject(ReportingApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly transfersService = inject(TransfersApiService);
  private readonly fundsService = inject(FundsApiService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  private readonly motionEvents = inject(MotionEventsService);
  private readonly themeService = inject(ThemeService);
  /** Default renderer of slot `wallets.list` (ADR-0015 §4). */
  protected readonly walletsListRenderer = WalletsListComponent;
  protected readonly walletIcon = walletIcon;
  protected readonly accentColor = walletAccentColor;
  protected readonly iconOptions = WALLET_ICON_OPTIONS;
  protected readonly isLegacyIcon = isLegacyIcon;

  /** shared/money/money.ts — formats Money for the table without casting to number. */
  protected readonly formatMoney = formatMoney;

  readonly wallets = signal<Wallet[]>([]);
  private walletsRequest?: Subscription;
  private freeFundsRequest?: Subscription;
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);

  /** UC-07: the list hides archived wallets by default (WalletsApiService.list); «Архивные» asks for them. */
  readonly showArchived = signal(false);
  readonly tab = computed<WalletListTab>(() => (this.showArchived() ? 'archived' : 'active'));
  /**
   * Cards of the selected tab: «Активные» — the default list (primary first, then the server's
   * displayOrder); «Архивные» — the archived wallets of the `includeArchived` list.
   */
  readonly visibleWallets = computed(() =>
    this.showArchived()
      ? this.wallets().filter((wallet) => wallet.isArchived)
      : orderWallets(this.wallets().filter((wallet) => !wallet.isArchived)),
  );

  /** View model of slot `wallets.list`: the visible wallets as display data, with selection, menu and drag state. */
  readonly walletsListVm = computed<WalletsListViewModel>(() => ({
    wallets: this.visibleWallets().map((wallet) => this.walletCard(wallet)),
    dragging: this.cardDrag() !== null,
  }));

  /** Summary and per-wallet reserve/free funds — independent of the wallet list's own state. */
  readonly freeFunds = signal<FreeFundsState>({ status: 'loading', data: null, error: null });
  private readonly freeFundsByWallet = computed(
    () => new Map((this.freeFunds().data?.wallets ?? []).map((entry) => [entry.walletId, entry])),
  );

  /** The wallet asked by the `?wallet=` query parameter (a row link, back/forward and reload keep it). */
  readonly detailWalletId = signal<string | null>(null);

  /**
   * Width of the page content (ResizeObserver of the host — the content area next to the theme's menu, not the
   * viewport); null until measured, then the window width stands in.
   */
  readonly contentWidth = signal<number | null>(null);
  /** #163: the list and the detail panel side by side from this content width; narrower — the list, the detail over it. */
  static readonly SPLIT_MIN_WIDTH = 880;
  readonly splitLayout = computed(
    () => (this.contentWidth() ?? (typeof window === 'undefined' ? 1440 : window.innerWidth)) >= WalletsComponent.SPLIT_MIN_WIDTH,
  );
  /**
   * The selected wallet (#163): the one of `?wallet=` while it is in the visible list, otherwise the first visible one
   * (on entry, after it was archived/deleted or moved to the other tab); null for an empty list.
   */
  readonly selectedWalletId = computed<string | null>(() => {
    const visible = this.visibleWallets();
    if (visible.length === 0) {
      return null;
    }
    const asked = this.detailWalletId();
    return asked && visible.some((wallet) => wallet.id === asked) ? asked : visible[0].id;
  });
  /** Narrow layout: the detail of the selected wallet is open over the list (a tap on a row, or `?wallet=` on entry). */
  readonly narrowDetailOpen = signal(false);
  /** The wallet whose detail is on screen: the panel (wide) or the open overlay (narrow); null — none. */
  readonly shownDetailWalletId = computed<string | null>(() =>
    this.splitLayout() || this.narrowDetailOpen() ? this.selectedWalletId() : null,
  );
  /** Reserve positions of the active funds (GET /funds), grouped by wallet for the detail (#163, ADR-0032 §2). */
  readonly reservePositions = signal<{ status: 'loading' | 'success' | 'error'; funds: readonly Fund[]; partial: boolean }>({
    status: 'loading',
    funds: [],
    partial: false,
  });
  private fundsRequest?: Subscription;
  /** Re-reads the open detail after a mutation of its wallet. */
  readonly detailReloadKey = signal(0);
  /** Unsaved create/edit input: Escape/«Отмена» first asks (05 «Правила overlays» p.4). */
  readonly discardTarget = signal<'create' | 'edit' | 'transfer' | null>(null);

  readonly walletTypes = signal<ReferenceItem[]>([]);
  readonly walletTypesLoading = signal(false);
  readonly walletTypesLoadError = signal<string | null>(null);

  readonly currencies = signal<Currency[]>([]);
  readonly currenciesLoading = signal(false);
  readonly currenciesLoadError = signal<string | null>(null);

  /** Source of the create form's currency: the full list from the exchange-rate service (not only the active currencies). */
  readonly availableCurrencies = signal<AvailableCurrency[]>([]);
  readonly availableCurrenciesLoading = signal(false);
  readonly availableCurrenciesLoadError = signal<string | null>(null);
  readonly currencyOptions = computed<CurrencyOption[]>(() =>
    this.availableCurrencies().map(({ code, name }) => ({ code, name })),
  );
  /** Loaded without error, yet nothing to choose from. */
  protected readonly availableCurrenciesEmpty = computed(
    () =>
      !this.availableCurrenciesLoading() && !this.availableCurrenciesLoadError() && this.availableCurrencies().length === 0,
  );
  /**
   * Shown once, as the field's `hint` (linked to the combobox via `aria-describedby`) instead of a silent empty
   * picker: on a fresh install the list is empty until the first rates refresh. The popup itself only says
   * "Список валют пуст" so the explanation is not announced twice.
   */
  protected readonly emptyAvailableCurrenciesHint =
    'Список валют ещё не загружен из сервиса курсов. Обновите курсы на экране «Курсы валют» или повторите позже.';

  readonly isFormOpen = signal(false);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  /** Brief success confirmation (ui-kit §5 "Empty, loading, error, feedback") — app-toast, auto-dismisses. */
  readonly successMessage = signal<string | null>(null);

  /** "+ добавить новый" of a wallet-type dropdown (ADR-0009 §7): which form gets the created type; `null` — dialog closed. */
  readonly walletTypeDialogTarget = signal<'create' | 'edit' | null>(null);

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', Validators.required],
    walletTypeId: ['', Validators.required],
    currencyCode: ['', Validators.required],
    initialBalanceAmount: ['0', [Validators.required, amountValidator]],
    accountingStartDate: [this.today(), Validators.required],
    // Дополнительные настройки (docs/design/wallet-form.html «Дополнительные настройки»,
    // свёрнуты при создании) — уже поддержаны CreateWalletRequest, но раньше не были
    // доступны в форме создания (docs/design/screen-spec.md «Полная форма кошелька»).
    purposeDescription: [''],
    includeInTotal: [true],
    displayOrder: [0],
    color: [''],
    icon: [''],
  });

  /** UC-02 — PATCH /wallets/{id}, with the display currency (ADR-0012 М14). */
  readonly editingWallet = signal<Wallet | null>(null);
  /**
   * The currency of the primary account is the wallet currency (ADR-0032 §1); for the primary wallet it is also the app's
   * main currency (UC-32): changing it recalculates the total, «Обзор», «Аналитика» and the rates — said up front.
   */
  readonly primaryAccountHint = computed(() =>
    this.editingWallet()?.isPrimary
      ? 'Его валюта — валюта кошелька; балансы счетов и операции не меняются. Это основной кошелёк: общая сумма, обзор, аналитика и курсы будут пересчитаны в новой валюте.'
      : 'Его валюта — валюта кошелька; балансы счетов и операции не меняются.',
  );
  readonly isEditSubmitting = signal(false);
  readonly editError = signal<string | null>(null);

  readonly editForm = this.formBuilder.nonNullable.group({
    name: ['', Validators.required],
    walletTypeId: ['', Validators.required],
    /** The primary account (ADR-0032 §1): an active account of the wallet; its currency is the wallet currency. */
    primaryAccountId: ['', Validators.required],
    purposeDescription: [''],
    includeInTotal: [true],
    displayOrder: [0],
    color: [''],
    icon: [''],
  });

  /** «Добавить счёт» (ADR-0012 §1) — POST /wallets/{id}/accounts; `null` — the dialog is closed. */
  readonly addingAccountWallet = signal<Wallet | null>(null);
  readonly isAccountSubmitting = signal(false);
  readonly accountError = signal<string | null>(null);

  readonly accountForm = this.formBuilder.nonNullable.group({
    currencyCode: ['', Validators.required],
    initialBalanceAmount: ['0', [Validators.required, amountValidator]],
    accountingStartDate: [this.today(), Validators.required],
  });

  /** Currencies a new account can take: the available list without the wallet's own (archived ones too, М1). */
  readonly accountCurrencyOptions = computed<CurrencyOption[]>(() => {
    const wallet = this.addingAccountWallet();
    const taken = new Set((wallet?.accounts ?? []).map((account) => this.currencyCode(account.currencyId)).filter(Boolean));
    return this.currencyOptions().filter((option) => !taken.has(option.code));
  });

  /** Deleting or archiving an account waits for confirmation (М16, К8). */
  readonly pendingAccountAction = signal<WalletAccountActionEvent | null>(null);
  /**
   * The confirmation stays open until the server answers: its error is shown in the dialog, above the wallet drawer —
   * the page itself is hidden under the modal drawer then (C1).
   */
  readonly accountActionInProgress = signal(false);
  readonly accountActionError = signal<string | null>(null);
  /** The outcome of an account action, declared in the wallet detail, so it lives with the drawer (#135: shown by the toast layer). */
  readonly accountActionNotice = signal<string | null>(null);

  /** UC-03/UC-04 — archiving and deleting are irreversible, require confirmation. */
  readonly pendingConfirm = signal<PendingWalletAction | null>(null);
  /**
   * The wallet confirmation stays open until the server answers and shows its error itself: started from the wallet
   * drawer, the page is hidden under the modal drawer (as for the account actions, C1).
   */
  readonly walletActionInProgress = signal(false);
  readonly walletActionError = signal<string | null>(null);
  /** UC-03…UC-05: shared error message for archive/set-primary/delete started from a card (not from the drawer). */
  readonly actionError = signal<string | null>(null);
  /**
   * The outcome of a wallet action started from the open wallet drawer (saved, made primary, archived) and its
   * «Сделать основным» error: shown inside the drawer — the page toast and `actionError` are under it.
   */
  readonly walletDetailNotice = signal<string | null>(null);
  readonly walletDetailError = signal<string | null>(null);

  /** Wallet card actions collapsed under "···" (ui-kit §5 "Карточка кошелька") — at
   *  most one open at a time, so a single id is enough. Rendered as one popover
   *  outside the card grid, not one per card — see the template for why. */
  readonly openMenuWalletId = signal<string | null>(null);
  readonly openMenuWallet = computed(() => {
    const id = this.openMenuWalletId();
    return id ? (this.wallets().find((wallet) => wallet.id === id) ?? null) : null;
  });
  /** Viewport-relative, computed from the trigger's own rect when opened (`position:
   *  fixed`) — matches the previous per-card `position: absolute; right: 0` anchor
   *  (same right edge as the trigger) without being contained by the card. Anchored
   *  from the bottom instead of the top when the trigger is close enough to the
   *  bottom of the viewport that opening downward would push part of the menu below
   *  the fold — with no way back to it afterwards, since scrolling closes the menu
   *  (see onWindowScrollForMenu). */
  readonly menuPopoverPosition = signal<{ top: number | null; bottom: number | null; right: number } | null>(null);
  /** Conservative estimate of the tallest possible popover (5 items + padding/gaps,
   *  see .wallet-card__menu-item/-popover) — used only to decide open-up vs
   *  open-down; a couple of px of slack here has no visible effect either way. */
  private static readonly MENU_POPOVER_MAX_HEIGHT = 420;

  /** First field of the edit form — focused once the form opens
   *  from a menu selection, since "Изменить" hands focus to the
   *  opened form rather than back to the "···" trigger. */
  private readonly editNameInput = viewChild<ElementRef<HTMLInputElement>>('editNameInput');
  private readonly currencySelect = viewChild(CurrencySelectComponent);
  private readonly transferFormRef = viewChild(TransferFormComponent);

  constructor() {
    effect(() => {
      if (this.editingWallet()) {
        this.editNameInput()?.nativeElement.focus();
      }
    });
    // A wide content area has no overlay: the panel shows the selection (a later narrow one starts with the list).
    effect(() => {
      if (this.splitLayout()) {
        untracked(() => this.narrowDetailOpen.set(false));
      }
    });
    // Notices of the detail belong to the wallet they were said for: another selection drops them.
    let noticeWalletId: string | null = null;
    effect(() => {
      const shown = this.selectedWalletId();
      if (shown !== noticeWalletId) {
        const hadWallet = noticeWalletId !== null;
        noticeWalletId = shown;
        if (hadWallet) {
          untracked(() => {
            this.accountActionNotice.set(null);
            this.walletDetailNotice.set(null);
            this.walletDetailError.set(null);
          });
        }
      }
    });
    // A theme switch replaces the card renderer (ADR-0015 §4): the captured card is gone, its pointerup never comes.
    effect(() => {
      this.themeService.theme();
      untracked(() => this.abortCardGesture());
    });
  }

  private isDestroyed = false;

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => (this.isDestroyed = true));
    // Capture phase: the click that ends a card drag must not reach the card's link (it would open the detail).
    const suppressClick = (event: MouseEvent) => {
      if (this.suppressNextCardClick && (event.target as HTMLElement | null)?.closest?.('[data-wallet-id]')) {
        this.suppressNextCardClick = false;
        event.preventDefault();
        event.stopPropagation();
      }
    };
    this.host.nativeElement.addEventListener('click', suppressClick, true);
    this.destroyRef.onDestroy(() => {
      this.host.nativeElement.removeEventListener('click', suppressClick, true);
      this.cancelCardDrag();
      this.cardLongPress.cancel();
    });
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const contextAction = params.get(WALLET_CONTEXT_ACTION_PARAM);
      const contextWalletId = params.get('walletId');
      if (contextAction && contextWalletId) {
        if (isWalletContextAction(contextAction)) {
          this.pendingContextAction = { action: contextAction, walletId: contextWalletId };
          queueMicrotask(() => this.runPendingContextAction());
        }
        void this.router.navigate([], {
          relativeTo: this.route,
          queryParams: { [WALLET_CONTEXT_ACTION_PARAM]: null, walletId: null },
          queryParamsHandling: 'merge',
          replaceUrl: true,
        });
      }
      const walletId = params.get('wallet');
      // A link to another wallet (`?wallet=` on entry, a row link, back/forward) opens its detail on a narrow screen
      // too; ArrowUp/ArrowDown only move the selection.
      if (walletId && walletId !== this.detailWalletId() && !this.keyboardSelection) {
        this.narrowDetailOpen.set(true);
      } else if (!walletId) {
        // Back to the list without `?wallet=` (the browser's back): the narrow overlay closes.
        this.narrowDetailOpen.set(false);
      }
      this.keyboardSelection = false;
      this.detailWalletId.set(walletId);
    });
    this.observeContentWidth();
    this.loadFreeFunds();
    this.loadWallets();
    this.loadWalletTypes();
    this.loadCurrencies();
    this.loadAvailableCurrencies();
  }

  /** The layout follows the width of the content area (the theme's menu takes its share), not the viewport. */
  private observeContentWidth(): void {
    if (typeof ResizeObserver === 'undefined') {
      return;
    }
    const observer = new ResizeObserver((entries) => {
      const width = entries[entries.length - 1]?.contentRect.width;
      if (width) {
        this.contentWidth.set(width);
      }
    });
    observer.observe(this.host.nativeElement);
    this.destroyRef.onDestroy(() => observer.disconnect());
  }

  loadWallets(): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    // limit: 100 for parity with OperationsComponent.loadWallets() — the grid has no
    // "load more"/paging of its own yet (known gap, see docs/PROGRESS.md), this only
    // raises how many wallets fit on the one page it does show.
    // A newer request (tab switch, mutation) supersedes the previous one: a late response of the
    // other tab must not replace the list.
    this.walletsRequest?.unsubscribe();
    this.walletsRequest = this.walletsService.list({ includeArchived: this.showArchived(), limit: 100 }).subscribe({
      next: (page) => {
        this.wallets.set(page.data);
        this.isLoading.set(false);
        this.runPendingContextAction();
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить список кошельков.'));
        this.isLoading.set(false);
      },
    });
  }

  toggleShowArchived(): void {
    this.selectTab(this.showArchived() ? 'active' : 'archived');
  }

  selectTab(tab: WalletListTab): void {
    if (this.tab() === tab) {
      return;
    }
    this.showArchived.set(tab === 'archived');
    this.loadWallets();
  }

  /** Reserve positions of the wallets: the allocations of the active funds (one request for every wallet). */
  loadReservePositions(): void {
    this.reservePositions.update((state) => ({ ...state, status: state.status === 'success' ? 'success' : 'loading' }));
    this.fundsRequest?.unsubscribe();
    this.fundsRequest = this.fundsService.list({ limit: 100 }).subscribe({
      next: (page) => this.reservePositions.set({ status: 'success', funds: page.data, partial: page.pagination.hasMore }),
      error: () => this.reservePositions.set({ status: 'error', funds: [], partial: false }),
    });
  }

  loadFreeFunds(): void {
    // The reserve positions of the detail change with the same mutations as the report.
    this.loadReservePositions();
    this.freeFunds.update((state) => ({ ...state, status: state.data ? state.status : 'loading', error: null }));
    // Only the latest request counts: a late response of an earlier mutation would show stale reserves.
    this.freeFundsRequest?.unsubscribe();
    this.freeFundsRequest = this.reportingService.getFreeFunds().subscribe({
      next: (data) => this.freeFunds.set({ status: 'success', data, error: null }),
      error: (error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.freeFunds.set({ status: 'no-primary', data: null, error: null });
          return;
        }
        this.freeFunds.set({
          status: 'error',
          data: this.freeFunds().data,
          error: extractErrorMessage(error, 'Не удалось загрузить свободные средства.'),
        });
      },
    });
  }

  /** The action is on the wallet of the shown detail (panel or overlay): its outcome is shown there, not on the page. */
  private isInDetail(walletId: string): boolean {
    return this.shownDetailWalletId() === walletId;
  }

  /** Success of a wallet action: inside the open drawer of that wallet, else the page toast. */
  private showWalletSuccess(walletId: string, message: string): void {
    if (this.isInDetail(walletId)) {
      this.walletDetailNotice.set(message);
    } else {
      this.successMessage.set(message);
    }
  }

  private clearWalletFeedback(): void {
    this.actionError.set(null);
    this.walletDetailError.set(null);
    this.walletDetailNotice.set(null);
  }

  private refreshAfterMutation(): void {
    this.loadWallets();
    this.loadFreeFunds();
    this.detailReloadKey.update((key) => key + 1);
  }

  // ---- Selection and the wallet detail (?wallet=<id>, #163) ----

  /**
   * Narrow layout: closes the detail over the list. The selection stays (`?wallet=` is kept), focus returns to the row
   * it was opened from; the list was never left, so its scroll position is the same.
   */
  closeDetail(): void {
    // The drawer's `closed` can fire while the page is being left (a quick action link): nothing to return to then.
    if (this.isDestroyed || !this.narrowDetailOpen()) {
      return;
    }
    const walletId = this.selectedWalletId();
    this.narrowDetailOpen.set(false);
    if (walletId) {
      queueMicrotask(() => this.focusRow(walletId));
    }
  }

  /** The selected wallet is gone (deleted): forget `?wallet=`, the first visible wallet is selected. */
  private forgetSelection(): void {
    this.narrowDetailOpen.set(false);
    if (this.isDestroyed || this.detailWalletId() === null) {
      return;
    }
    void this.router.navigate([], { relativeTo: this.route, queryParams: { wallet: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** The next `?wallet=` change comes from ArrowUp/ArrowDown: it selects, it does not open the narrow overlay. */
  private keyboardSelection = false;

  /** Selects a wallet of the list (keyboard): `?wallet=<id>` without a new history entry. */
  selectWallet(walletId: string): void {
    if (this.detailWalletId() === walletId) {
      return;
    }
    this.keyboardSelection = true;
    void this.router.navigate([], { relativeTo: this.route, queryParams: { wallet: walletId }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** The link of a wallet row (the renderer's own link, found through the shared card marker). */
  private rowLink(walletId: string): HTMLElement | null {
    const card = this.host.nativeElement.querySelector<HTMLElement>(`[${WALLET_CARD_ATTRIBUTE}][data-wallet-id="${walletId}"]`);
    return card?.querySelector<HTMLElement>('a[href]') ?? card;
  }

  private focusRow(walletId: string): void {
    this.rowLink(walletId)?.focus({ preventScroll: true });
  }

  /**
   * A click (or Enter) on a wallet row: the row link selects it through `?wallet=`; a narrow layout opens the detail
   * over the list as well. The «···» trigger and the click that ends a drag (stopped in the capture phase) are not
   * a selection.
   */
  @HostListener('click', ['$event'])
  onHostClick(event: MouseEvent): void {
    const target = event.target as HTMLElement | null;
    const card = target?.closest?.<HTMLElement>(`[${WALLET_CARD_ATTRIBUTE}]`);
    if (!card || target?.closest('.wallet-card__menu, [data-wallet-menu-trigger]') || this.splitLayout()) {
      return;
    }
    const walletId = card.dataset['walletId'];
    if (walletId && this.walletById(walletId)) {
      this.narrowDetailOpen.set(true);
    }
  }

  /** ArrowUp/ArrowDown on a focused row: the previous/next wallet is focused and selected (no overlay). */
  private moveSelection(event: KeyboardEvent): boolean {
    if ((event.key !== 'ArrowDown' && event.key !== 'ArrowUp') || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) {
      return false;
    }
    const card = (event.target as HTMLElement | null)?.closest?.<HTMLElement>(`[${WALLET_CARD_ATTRIBUTE}]`);
    if (!card || card.closest('dialog, .app-context-menu') || (event.target as HTMLElement).closest('.wallet-card__menu')) {
      return false;
    }
    const cards = Array.from(this.host.nativeElement.querySelectorAll<HTMLElement>(`[${WALLET_CARD_ATTRIBUTE}]`));
    const next = cards[cards.indexOf(card) + (event.key === 'ArrowDown' ? 1 : -1)];
    const walletId = next?.dataset['walletId'];
    if (!walletId) {
      return false;
    }
    event.preventDefault();
    this.selectWallet(walletId);
    (next.querySelector<HTMLElement>('a[href]') ?? next).focus();
    return true;
  }

  /** The wallet of the open detail was deleted elsewhere (404): close the panel and refresh. */
  onDetailMissing(): void {
    this.forgetSelection();
    this.actionError.set('Кошелек не найден — возможно, он удалён.');
    this.loadWallets();
  }

  onDetailAction(event: { action: WalletMenuAction; wallet: Wallet }): void {
    const { action, wallet } = event;
    if (action === 'edit') {
      this.openEditForm(wallet);
    } else if (action === 'add-account') {
      this.openAddAccount(wallet);
    } else if (action === 'primary') {
      this.setPrimary(wallet);
    } else {
      this.requestConfirm(wallet.id, action);
    }
  }

  // ---- Unsaved changes of the create/edit drawers ----

  /** «Отмена» of a form: asks first when the form has input. */
  requestCancel(target: 'create' | 'edit'): void {
    const form = target === 'create' ? this.form : this.editForm;
    if (form.dirty) {
      this.discardTarget.set(target);
      return;
    }
    this.closeFormOf(target);
  }

  /** Escape/backdrop/× of a form drawer (native `cancel`): a dirty form stays open and asks. */
  onFormDismissRequested(event: Event, target: 'create' | 'edit'): void {
    const form = target === 'create' ? this.form : this.editForm;
    const submitting = target === 'create' ? this.isSubmitting() : this.isEditSubmitting();
    if (submitting) {
      event.preventDefault();
      return;
    }
    if (form.dirty) {
      event.preventDefault();
      this.discardTarget.set(target);
      return;
    }
    this.closeFormOf(target);
  }

  continueEditing(): void {
    this.discardTarget.set(null);
  }

  confirmDiscard(): void {
    const target = this.discardTarget();
    this.discardTarget.set(null);
    if (target) {
      this.closeFormOf(target);
    }
  }

  private closeFormOf(target: 'create' | 'edit' | 'transfer'): void {
    if (target === 'transfer') {
      this.closeTransfer();
    } else if (target === 'create') {
      this.cancelForm();
    } else {
      this.cancelEdit();
    }
  }

  loadWalletTypes(): void {
    this.walletTypesLoading.set(true);
    this.walletTypesLoadError.set(null);

    this.referenceDataService
      .listWalletTypes({ limit: 100 })
      .pipe(finalize(() => this.walletTypesLoading.set(false)))
      .subscribe({
        next: (page) => this.walletTypes.set(page.data),
        error: (error: unknown) => this.walletTypesLoadError.set(extractErrorMessage(error, 'Не удалось загрузить типы кошельков.')),
      });
  }

  loadCurrencies(): void {
    this.currenciesLoading.set(true);
    this.currenciesLoadError.set(null);

    this.referenceDataService
      .listCurrencies({ limit: 100 })
      .pipe(finalize(() => this.currenciesLoading.set(false)))
      .subscribe({
        next: (page) => this.currencies.set(page.data),
        error: (error: unknown) => this.currenciesLoadError.set(extractErrorMessage(error, 'Не удалось загрузить валюты.')),
      });
  }

  loadAvailableCurrencies(): void {
    this.availableCurrenciesLoading.set(true);
    this.availableCurrenciesLoadError.set(null);

    this.referenceDataService
      .listAvailableCurrencies()
      .pipe(finalize(() => this.availableCurrenciesLoading.set(false)))
      .subscribe({
        next: (currencies) => this.availableCurrencies.set(currencies),
        error: (error: unknown) =>
          this.availableCurrenciesLoadError.set(extractErrorMessage(error, 'Не удалось загрузить список доступных валют.')),
      });
  }

  /** The retry button vanishes with the error, so focus goes back to the combobox (the failed control) rather than the body. */
  retryAvailableCurrencies(): void {
    this.loadAvailableCurrencies();
    this.currencySelect()?.focus();
  }

  openForm(): void {
    this.submitError.set(null);
    this.isFormOpen.set(true);
  }

  cancelForm(): void {
    this.isFormOpen.set(false);
    this.form.enable({ emitEvent: false });
    this.form.reset({
      name: '',
      walletTypeId: '',
      currencyCode: '',
      initialBalanceAmount: '0',
      accountingStartDate: this.today(),
      purposeDescription: '',
      includeInTotal: true,
      displayOrder: 0,
      color: '',
      icon: '',
    });
  }

  submit(): void {
    if (this.form.invalid || this.isSubmitting()) {
      return;
    }

    this.submitError.set(null);
    this.isSubmitting.set(true);
    // screen-spec.md "Полная форма кошелька": ожидание блокирует поля, не только повторную отправку.
    this.form.disable({ emitEvent: false });

    const raw = this.form.getRawValue();
    const request: CreateWalletRequest = {
      name: raw.name,
      walletTypeId: raw.walletTypeId,
      currencyCode: raw.currencyCode,
      initialBalanceAmount: raw.initialBalanceAmount,
      accountingStartDate: raw.accountingStartDate,
      includeInTotal: raw.includeInTotal,
      // Native number input emits null (not NaN) when cleared — the control's declared
      // type (number) lies about this without the coalesce.
      displayOrder: raw.displayOrder ?? 0,
      ...(raw.purposeDescription && { purposeDescription: raw.purposeDescription }),
      ...(raw.color && { color: raw.color }),
      ...(raw.icon && { icon: raw.icon }),
    };

    this.walletsService.create(request).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.cancelForm();
        this.loadWallets();
        this.loadFreeFunds();
        // The server may have just activated the wallet's currency — the active list drives the balance's currency code.
        // The available list (the create form's source) is unchanged by that, so it is not reloaded.
        this.loadCurrencies();
        this.successMessage.set('Кошелек создан');
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.form.enable({ emitEvent: false });
        this.submitError.set(this.createWalletError(error));
      },
    });
  }

  private createWalletError(error: unknown): string {
    if (error instanceof HttpErrorResponse && error.status === 400) {
      return extractErrorMessage(error, 'Не удалось создать кошелек: проверьте поля формы; возможно, валюта недоступна.');
    }
    return extractErrorMessage(error, 'Не удалось создать кошелек.');
  }

  openWalletTypeDialog(target: 'create' | 'edit'): void {
    this.walletTypeDialogTarget.set(target);
  }

  /** The created type joins the list at once (so the field shows its name) and is selected in the form that asked for it. */
  onWalletTypeCreated(created: ReferenceItem): void {
    const target = this.walletTypeDialogTarget();
    this.walletTypeDialogTarget.set(null);
    this.walletTypes.update((types) => [...types.filter((type) => type.id !== created.id), created]);
    const control = target === 'edit' ? this.editForm.controls.walletTypeId : this.form.controls.walletTypeId;
    control.setValue(created.id);
    control.markAsTouched();
    this.loadWalletTypes();
  }

  /** «Основной счёт» of «Изменить» (ADR-0032 §1): the active accounts of the edited wallet; archived ones cannot be primary. */
  readonly primaryAccountOptions = computed(() =>
    (this.editingWallet()?.accounts ?? [])
      .filter((account) => !account.isArchived)
      .map((account) => ({ id: account.id, label: this.currencyCode(account.currencyId) ?? account.currencyId })),
  );

  // ---- UC-02: edit wallet (PATCH), including the primary account (ADR-0032 §1) ----

  openEditForm(wallet: Wallet): void {
    this.clearWalletFeedback();
    this.editError.set(null);
    this.addingAccountWallet.set(null);
    this.editingWallet.set(wallet);
    this.editForm.enable({ emitEvent: false });
    this.editForm.reset({
      name: wallet.name,
      walletTypeId: wallet.walletTypeId,
      primaryAccountId: wallet.primaryAccountId,
      purposeDescription: wallet.purposeDescription ?? '',
      includeInTotal: wallet.includeInTotal,
      displayOrder: wallet.displayOrder,
      color: wallet.color ?? '',
      icon: wallet.icon ?? '',
    });
    this.applyIncludeInTotalLock(wallet);
  }

  /**
   * Q8: includeInTotal cannot be turned off for the primary wallet — the backend
   * silently ignores it (not a 409), so the field is disabled in the form to avoid
   * giving the false impression that turning it off would be saved.
   */
  private applyIncludeInTotalLock(wallet: Wallet): void {
    if (wallet.isPrimary) {
      this.editForm.controls.includeInTotal.disable();
    } else {
      this.editForm.controls.includeInTotal.enable();
    }
  }

  cancelEdit(): void {
    this.editingWallet.set(null);
    this.editError.set(null);
  }

  submitEdit(): void {
    const wallet = this.editingWallet();
    if (!wallet || this.editForm.invalid || this.isEditSubmitting()) {
      return;
    }

    this.isEditSubmitting.set(true);
    this.editError.set(null);
    this.editForm.disable({ emitEvent: false });

    const raw = this.editForm.getRawValue();
    const request: UpdateWalletRequest = {
      name: raw.name,
      walletTypeId: raw.walletTypeId,
      purposeDescription: raw.purposeDescription || null,
      includeInTotal: raw.includeInTotal,
      displayOrder: raw.displayOrder ?? 0,
      color: raw.color || null,
      icon: raw.icon || null,
      // Sent only when changed: an omitted value keeps the primary account (openapi WalletUpdateRequest).
      ...(raw.primaryAccountId !== wallet.primaryAccountId && { primaryAccountId: raw.primaryAccountId }),
    };

    this.walletsService.update(wallet.id, request).subscribe({
      next: () => {
        this.isEditSubmitting.set(false);
        this.editingWallet.set(null);
        this.refreshAfterMutation();
        this.showWalletSuccess(wallet.id, 'Кошелек сохранён');
      },
      error: (error: unknown) => {
        this.isEditSubmitting.set(false);
        this.editForm.enable({ emitEvent: false });
        this.applyIncludeInTotalLock(wallet);
        this.editError.set(extractErrorMessage(error, 'Не удалось изменить кошелек.'));
      },
    });
  }

  // ---- «Добавить счёт» (POST /wallets/{id}/accounts, ADR-0012 §1, М12) ----

  openAddAccount(wallet: Wallet): void {
    this.clearWalletFeedback();
    this.accountActionNotice.set(null);
    this.accountError.set(null);
    this.editingWallet.set(null);
    this.accountForm.enable({ emitEvent: false });
    this.accountForm.reset({ currencyCode: '', initialBalanceAmount: '0', accountingStartDate: this.today() });
    this.addingAccountWallet.set(wallet);
  }

  cancelAddAccount(): void {
    this.addingAccountWallet.set(null);
    this.accountError.set(null);
  }

  submitAddAccount(): void {
    const wallet = this.addingAccountWallet();
    if (!wallet || this.accountForm.invalid || this.isAccountSubmitting()) {
      return;
    }

    this.isAccountSubmitting.set(true);
    this.accountError.set(null);
    this.accountForm.disable({ emitEvent: false });

    const raw = this.accountForm.getRawValue();
    const request: CreateAccountRequest = {
      currencyCode: raw.currencyCode,
      initialBalanceAmount: raw.initialBalanceAmount,
      accountingStartDate: raw.accountingStartDate || null,
    };

    this.walletsService.addAccount(wallet.id, request).subscribe({
      next: () => {
        this.isAccountSubmitting.set(false);
        this.addingAccountWallet.set(null);
        this.refreshAfterMutation();
        // The server may have activated the account's currency — the active list labels the balances.
        this.loadCurrencies();
        const message = `Счёт ${raw.currencyCode} добавлен в «${wallet.name}»`;
        // Started from the wallet drawer: a toast declared in the drawer (lives with it, #135).
        if (this.isInDetail(wallet.id)) {
          this.accountActionNotice.set(message);
        } else {
          this.successMessage.set(message);
        }
      },
      error: (error: unknown) => {
        this.isAccountSubmitting.set(false);
        this.accountForm.enable({ emitEvent: false });
        this.accountError.set(
          extractErrorMessage(error, 'Не удалось добавить счёт: проверьте поля; возможно, счёт этой валюты в кошельке уже есть.'),
        );
      },
    });
  }

  protected accountInitialBalanceError(): string | null {
    return fieldError(this.accountForm.controls.initialBalanceAmount, {
      required: 'Укажите начальный баланс',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
    });
  }

  // ---- Account delete/archive (М16, К8) — confirmed first ----

  onDetailAccountAction(event: WalletAccountActionEvent): void {
    this.accountActionError.set(null);
    this.accountActionNotice.set(null);
    this.pendingAccountAction.set(event);
  }

  cancelAccountAction(): void {
    if (this.accountActionInProgress()) {
      return;
    }
    this.pendingAccountAction.set(null);
    this.accountActionError.set(null);
  }

  confirmAccountAction(): void {
    const pending = this.pendingAccountAction();
    if (!pending || this.accountActionInProgress()) {
      return;
    }
    this.accountActionInProgress.set(true);
    this.accountActionError.set(null);
    const code = this.currencyCode(pending.account.currencyId) ?? '';
    const archive = pending.action === 'archive';
    const request: Observable<unknown> = archive
      ? this.walletsService.archiveAccount(pending.wallet.id, pending.account.id)
      : this.walletsService.removeAccount(pending.wallet.id, pending.account.id);

    request.subscribe({
      next: () => {
        this.accountActionInProgress.set(false);
        this.pendingAccountAction.set(null);
        this.refreshAfterMutation();
        this.accountActionNotice.set(archive ? `Счёт ${code} архивирован` : `Счёт ${code} удалён`);
      },
      error: (error: unknown) => {
        this.accountActionInProgress.set(false);
        this.accountActionError.set(
          extractErrorMessage(
            error,
            archive
              ? 'Не удалось архивировать счёт: возможно, его деньги зарезервированы в фонде или это последний счёт кошелька.'
              : 'Не удалось удалить счёт: у него есть операции (его можно архивировать) или это последний счёт кошелька.',
          ),
        );
      },
    });
  }

  // ---- UC-05: set as primary (POST /wallets/{id}/set-primary) ----

  setPrimary(wallet: Wallet): void {
    this.clearWalletFeedback();

    this.walletsService.setPrimary(wallet.id).subscribe({
      next: () => {
        this.refreshAfterMutation();
        this.showWalletSuccess(wallet.id, 'Кошелек назначен основным');
      },
      error: (error: unknown) => {
        const message = extractErrorMessage(error, 'Не удалось назначить кошелек основным: архивный кошелек нельзя сделать основным.');
        if (this.isInDetail(wallet.id)) {
          this.walletDetailError.set(message);
        } else {
          this.actionError.set(message);
        }
      },
    });
  }

  // ---- UC-03/UC-04: archive and delete — irreversible actions, require confirmation ----

  requestConfirm(walletId: string, action: 'archive' | 'delete'): void {
    this.clearWalletFeedback();
    this.walletActionError.set(null);
    this.pendingConfirm.set({ walletId, action });
  }

  cancelConfirm(): void {
    if (this.walletActionInProgress()) {
      return;
    }
    this.pendingConfirm.set(null);
    this.walletActionError.set(null);
  }

  /**
   * The confirmation waits for the server (C1): an error stays in it; on success it closes and the outcome is said in
   * the wallet drawer when the action came from there (a deleted wallet closes its drawer — the page toast then).
   */
  confirmPendingAction(): void {
    const pending = this.pendingConfirm();
    if (!pending || this.walletActionInProgress()) {
      return;
    }
    this.walletActionInProgress.set(true);
    this.walletActionError.set(null);
    const archive = pending.action === 'archive';
    const request: Observable<unknown> = archive ? this.walletsService.archive(pending.walletId) : this.walletsService.remove(pending.walletId);

    request.subscribe({
      next: () => {
        this.walletActionInProgress.set(false);
        this.pendingConfirm.set(null);
        if (archive) {
          this.refreshAfterMutation();
          // On «Активные» the archived wallet leaves the list (and its detail): the page says it.
          if (this.tab() === 'active') {
            if (this.isInDetail(pending.walletId)) {
              this.narrowDetailOpen.set(false);
            }
            this.successMessage.set('Кошелек архивирован');
          } else {
            this.showWalletSuccess(pending.walletId, 'Кошелек архивирован');
          }
          return;
        }
        if (this.selectedWalletId() === pending.walletId) {
          this.forgetSelection();
        }
        this.loadWallets();
        this.loadFreeFunds();
        this.successMessage.set('Кошелек удалён');
      },
      error: (error: unknown) => {
        this.walletActionInProgress.set(false);
        this.walletActionError.set(
          extractErrorMessage(
            error,
            archive
              ? 'Не удалось архивировать кошелек: нельзя архивировать текущий основной кошелек — сначала назначьте другой основным.'
              : 'Не удалось удалить кошелек: возможно, он основной или у него есть операции, включая удалённые, — используйте архивирование.',
          ),
        );
      },
    });
  }

  // ---- Wallet context menu (issue #65 §2): right click, touch long press, ContextMenu key / Shift+F10 ----

  /** The open context menu: the wallet, its entries at the moment of opening and where it opened. */
  readonly walletContextMenu = signal<{
    walletId: string;
    name: string;
    entries: readonly ContextMenuEntry[];
    request: ContextMenuRequest;
    /** The wallet as it was when the menu opened (the detail may show a wallet of the other tab). */
    wallet: Wallet;
    /** Opened on the wallet detail header: rendered inside the detail drawer (outside a modal dialog it is inert). */
    inDetail: boolean;
  } | null>(null);
  /** «Добавить счёт»/«Архивировать» asked by the menu of another page (`?walletAction=&walletId=`), run once loaded. */
  private pendingContextAction: { action: WalletContextAction; walletId: string } | null = null;
  /** The card a touch press started on (for the long press). */
  private longPressCard: { walletId: string; element: HTMLElement } | null = null;
  private readonly cardLongPress = new LongPress((x, y) => this.onCardLongPress(x, y));

  openWalletContextMenu(wallet: Wallet, request: ContextMenuRequest, inDetail = false): void {
    this.openWalletMenuClosed();
    this.walletContextMenu.set({ walletId: wallet.id, name: wallet.name, entries: walletContextMenuEntries(wallet), request, wallet, inDetail });
  }

  /**
   * The wallet detail header asked for the menu (right click, long press, keyboard): the same menu — inside the
   * drawer on a narrow screen (outside a modal dialog it is inert), on the page beside the panel.
   */
  onDetailContextMenu(event: { wallet: Wallet; request: ContextMenuRequest }): void {
    this.openWalletContextMenu(event.wallet, event.request, !this.splitLayout());
  }

  /**
   * An item of the wallet context menu: the existing forms, the operations filter and the archive confirmation. The
   * same handler serves the menu of another page (the Dashboard), which comes here as `?walletAction=&walletId=`.
   */
  onWalletContextSelect(walletId: string, id: string, known?: Wallet): void {
    const wallet = known?.id === walletId ? known : this.walletById(walletId);
    if (!wallet || !isWalletContextAction(id)) {
      return;
    }
    if (id === 'add-account') {
      this.openAddAccount(wallet);
    } else if (id === 'archive') {
      this.requestConfirm(wallet.id, 'archive');
    } else {
      const route = walletContextRoute(id, wallet.id);
      this.router.navigate([route.path], { queryParams: route.queryParams });
    }
  }

  /** Runs the command asked through `?walletAction=` once the wallet is in the loaded list. */
  private runPendingContextAction(): void {
    const pending = this.pendingContextAction;
    if (!pending || !this.walletById(pending.walletId)) {
      return;
    }
    this.pendingContextAction = null;
    this.onWalletContextSelect(pending.walletId, pending.action);
  }

  /** ContextMenu key / Shift+F10 on a focused card (where the browser does not turn it into a `contextmenu` event). */
  @HostListener('keydown', ['$event'])
  onHostKeydownForContextMenu(event: KeyboardEvent): void {
    if (this.moveSelection(event)) {
      return;
    }
    if (!isContextMenuKey(event)) {
      return;
    }
    const card = (event.target as HTMLElement | null)?.closest<HTMLElement>('[data-wallet-id]');
    const wallet = card ? this.walletById(card.dataset['walletId'] ?? '') : null;
    if (!card || !wallet || card.closest('dialog, .app-context-menu')) {
      return;
    }
    event.preventDefault();
    this.openWalletContextMenu(wallet, contextMenuRequest(card));
  }

  private onCardLongPress(x: number, y: number): void {
    const target = this.longPressCard;
    const wallet = target ? this.walletById(target.walletId) : null;
    if (!target || !wallet || this.cardDrag()) {
      return;
    }
    // The finger is still down: its click must not open the wallet; a move from here on drags the card instead.
    this.suppressNextCardClick = true;
    if (this.pendingCardDrag?.sourceId === wallet.id) {
      this.pendingCardDrag.armed = true;
    }
    this.openWalletContextMenu(wallet, { x, y, returnFocus: contextMenuRequest(target.element).returnFocus });
  }

  // ---- Wallet card "···" menu ----

  toggleWalletMenu(walletId: string): void {
    this.walletContextMenu.set(null);
    if (this.openMenuWalletId() === walletId) {
      this.openMenuWalletId.set(null);
      this.menuPopoverPosition.set(null);
      return;
    }

    const trigger = document.querySelector<HTMLElement>(`[data-wallet-menu-trigger="${walletId}"]`);
    if (trigger) {
      const rect = trigger.getBoundingClientRect();
      const spaceBelow = window.innerHeight - rect.bottom;
      const openUpward = spaceBelow < WalletsComponent.MENU_POPOVER_MAX_HEIGHT && rect.top > spaceBelow;
      this.menuPopoverPosition.set(
        openUpward
          ? { top: null, bottom: window.innerHeight - rect.top + 4, right: window.innerWidth - rect.right }
          : { top: rect.bottom + 4, bottom: null, right: window.innerWidth - rect.right },
      );
    }
    this.openMenuWalletId.set(walletId);
  }

  /**
   * Runs one of the card's actions and closes the menu. "Изменить"/"Добавить счёт"
   * hand focus to the form they open (see the two `effect()`s in the constructor)
   * instead of the trigger button — closing the menu without refocusing lets that
   * happen; refocusing here first would move focus to the trigger for an instant
   * and then immediately away from it again, which is a distinction the task's
   * exception clause draws for a reason (a screen reader would announce the
   * trigger as focused before announcing the form). "Сделать основным" has no
   * follow-up surface, so it returns focus to the trigger directly. "Архивировать"/
   * "Удалить" open the existing confirm dialog — focus is returned to the trigger
   * first so that dialog captures the trigger (not a document.activeElement left
   * behind by a click on a button this menu is about to remove) as the element to
   * restore focus to once *it* closes.
   */
  selectWalletMenuAction(wallet: Wallet, action: WalletMenuAction): void {
    if (action === 'edit') {
      this.openMenuWalletId.set(null);
      this.openEditForm(wallet);
      return;
    }
    if (action === 'add-account') {
      this.openMenuWalletId.set(null);
      this.openAddAccount(wallet);
      return;
    }

    this.closeWalletMenu(wallet.id);
    if (action === 'primary') {
      this.setPrimary(wallet);
    } else {
      this.requestConfirm(wallet.id, action);
    }
  }

  /** Closes the menu and returns focus to its trigger — the default per the task's
   *  spec ("после закрытия фокус возвращается на кнопку"), used by Escape, an
   *  outside click, and the two menu actions that don't hand off to a form. */
  private closeWalletMenu(walletId?: string): void {
    const idToRefocus = walletId ?? this.openMenuWalletId();
    this.openMenuWalletId.set(null);
    this.menuPopoverPosition.set(null);
    if (idToRefocus) {
      document.querySelector<HTMLElement>(`[data-wallet-menu-trigger="${idToRefocus}"]`)?.focus();
    }
  }

  // One handler per host event: a second @HostListener for the same event replaces the first.
  @HostListener('document:keydown.escape')
  onDocumentEscapeForMenu(): void {
    if (this.cardDrag()) {
      this.onCardPointerCancel();
      return;
    }
    if (this.openMenuWalletId()) {
      this.closeWalletMenu();
    }
  }

  @HostListener('document:click', ['$event'])
  onDocumentClickForMenu(event: MouseEvent): void {
    const openId = this.openMenuWalletId();
    if (!openId) {
      return;
    }
    const target = event.target as HTMLElement | null;
    const insideTrigger = target?.closest(`[data-wallet-menu-trigger="${openId}"]`);
    const insidePopover = target?.closest(`[data-wallet-menu-popover="${openId}"]`);
    if (!insideTrigger && !insidePopover) {
      // A plain dismissal, not a cancel gesture — don't fight whatever the user
      // just clicked by yanking focus back to the trigger.
      this.openMenuWalletId.set(null);
      this.menuPopoverPosition.set(null);
    }
  }

  /** The popover's position is computed once, on open (`toggleWalletMenu`) — it
   *  does not track scrolling. Closing on scroll avoids showing it drifted away
   *  from its trigger; a plain dismissal, so no refocus (same reasoning as the
   *  outside-click case above). */
  @HostListener('window:scroll')
  onWindowScrollForMenu(): void {
    if (this.openMenuWalletId()) {
      this.openMenuWalletId.set(null);
      this.menuPopoverPosition.set(null);
    }
  }

  // ---- Transfer by dragging one wallet card onto another (UC-16) ----
  // Same pointer-events approach as the planning calendar: mouse/pen start dragging after a small movement, touch
  // after a long press so that a swipe still scrolls the page. A card dropped onto another active wallet opens the
  // transfer form with both wallets chosen — any currencies: a transfer converts between them (ADR-0012 §3), the
  // accounts, amounts and date are entered in the form and the transfer is created by POST /transfers. The keyboard
  // way stays the card menu's «Перевод».

  readonly cardDrag = signal<WalletCardDrag | null>(null);
  private pendingCardDrag: PendingCardDrag | null = null;
  private suppressNextCardClick = false;
  private autoScrollTimer: ReturnType<typeof setInterval> | null = null;

  /** Wallets that can take part in a transfer: active, not archived (the «Активные» tab). */
  private readonly transferableWallets = computed(() => (this.showArchived() ? [] : this.wallets().filter((wallet) => !wallet.isArchived)));

  /** At least two active wallets: otherwise there is nothing to drop a card onto. */
  readonly canDragTransfer = computed(() => this.transferableWallets().length >= 2);

  isCardDraggable(wallet: Wallet): boolean {
    return !wallet.isArchived && !this.showArchived() && this.canDragTransfer();
  }

  /** Why the card under the pointer does not take the drop; `null` when it does (or there is no card). */
  dropBlockReason(drag: WalletCardDrag): string | null {
    if (!drag.targetId || drag.targetId === drag.sourceId) {
      return null;
    }
    const source = this.walletById(drag.sourceId);
    const target = this.walletById(drag.targetId);
    return !source || !target || target.isArchived ? 'сюда перевести нельзя' : null;
  }

  /** The drag label follows the pointer but stays inside the viewport near its right edge. */
  ghostLeft(x: number): number {
    const width = typeof window === 'undefined' ? 0 : window.innerWidth;
    return width ? Math.max(0, Math.min(x + 12, width - 292)) : x + 12;
  }

  isDropTarget(walletId: string): boolean {
    const drag = this.cardDrag();
    return !!drag && drag.targetId === walletId && drag.targetId !== drag.sourceId && this.dropBlockReason(drag) === null;
  }

  isDropBlocked(walletId: string): boolean {
    const drag = this.cardDrag();
    return !!drag && drag.targetId === walletId && this.dropBlockReason(drag) !== null;
  }

  onCardPointerDown(pointer: PointerEvent, wallet: Wallet): void {
    // The card menu is its own control, not a handle.
    if ((pointer.target as HTMLElement | null)?.closest('.wallet-card__menu')) {
      return;
    }
    // Touch: a long press opens the context menu (any wallet, archived too); moving on after it drags the card.
    const element = ((pointer.target as HTMLElement | null)?.closest<HTMLElement>('[data-wallet-id]') ?? pointer.currentTarget) as HTMLElement;
    this.longPressCard = { walletId: wallet.id, element };
    this.cardLongPress.start(pointer);
    if (!this.isCardDraggable(wallet) || this.transferTarget() || (pointer.pointerType === 'mouse' && pointer.button !== 0)) {
      return;
    }
    this.pendingCardDrag = {
      element: pointer.currentTarget as HTMLElement,
      sourceId: wallet.id,
      pointerId: pointer.pointerId,
      startX: pointer.clientX,
      startY: pointer.clientY,
      armed: false,
    };
  }

  onCardPointerMove(pointer: PointerEvent): void {
    if (this.cardLongPress.move(pointer)) {
      // Moving before the long press ends is a scroll, not a press or a drag.
      this.cancelPendingCardDrag();
      return;
    }
    const pending = this.pendingCardDrag;
    if (pending && pending.pointerId === pointer.pointerId && !this.cardDrag()) {
      const distance = Math.hypot(pointer.clientX - pending.startX, pointer.clientY - pending.startY);
      if (pointer.pointerType === 'touch' || pointer.pointerType === 'pen') {
        // Before the long press: a scroll (handled above). After it: the menu gives way to dragging the card.
        if (!pending.armed || distance <= TOUCH_DRAG_AFTER_PRESS_PX) {
          return;
        }
        this.walletContextMenu.set(null);
        this.startCardDrag(pending, pointer.clientX, pointer.clientY);
      } else if (distance > DRAG_THRESHOLD_PX) {
        this.startCardDrag(pending, pointer.clientX, pointer.clientY);
      }
    }
    const drag = this.cardDrag();
    if (drag && drag.pointerId === pointer.pointerId) {
      pointer.preventDefault();
      this.cardDrag.set({ ...drag, x: pointer.clientX, y: pointer.clientY, targetId: this.walletIdAt(pointer.clientX, pointer.clientY) });
      this.updateAutoScroll(pointer.clientY);
    }
  }

  onCardPointerUp(pointer: PointerEvent): void {
    const drag = this.cardDrag();
    if (this.cardLongPress.firedFor(pointer.pointerId) && !drag) {
      // The press opened the menu: the click that follows this pointerup is not a tap on the card.
      setTimeout(() => (this.suppressNextCardClick = false));
    }
    this.cardLongPress.end(pointer);
    this.cancelPendingCardDrag();
    if (!drag || drag.pointerId !== pointer.pointerId) {
      return;
    }
    this.cancelCardDrag();
    // The click that follows pointerup (if any) belongs to the drag, not to the card's link.
    this.suppressNextCardClick = true;
    setTimeout(() => (this.suppressNextCardClick = false));
    const finalDrag = { ...drag, targetId: this.walletIdAt(pointer.clientX, pointer.clientY) };
    if (!finalDrag.targetId || finalDrag.targetId === finalDrag.sourceId) {
      return;
    }
    const reason = this.dropBlockReason(finalDrag);
    if (reason) {
      this.actionError.set('Перевод возможен только между активными кошельками.');
      return;
    }
    this.openTransfer(finalDrag.sourceId, finalDrag.targetId);
  }

  /**
   * Touch keeps native panning (no `touch-action: none`), so a swipe that starts on a card still scrolls. Once the
   * long press has started a drag, the touch moves are claimed here so the browser does not pan (or cancel the drag).
   */
  onCardTouchMove(event: TouchEvent): void {
    if ((this.cardDrag() || this.pendingCardDrag?.armed) && event.cancelable) {
      event.preventDefault();
    }
  }

  /**
   * Right click, the browser's long press or the keyboard on a card: the wallet context menu instead of the system one
   * (only on the card). During a drag — nothing; after our own long press the browser's event changes nothing.
   */
  onCardContextMenu(event: MouseEvent, wallet: Wallet): void {
    event.preventDefault();
    if (this.cardDrag()) {
      return;
    }
    const open = this.walletContextMenu();
    if (open?.walletId === wallet.id && this.pendingCardDrag?.armed) {
      return;
    }
    const card = ((event.target as HTMLElement | null)?.closest<HTMLElement>('[data-wallet-id]') ?? event.currentTarget) as HTMLElement | null;
    if (!card) {
      return;
    }
    this.cardLongPress.cancel();
    this.openWalletContextMenu(wallet, contextMenuRequest(card, event));
  }

  onCardPointerCancel(): void {
    if (this.suppressNextCardClick && !this.cardDrag()) {
      setTimeout(() => (this.suppressNextCardClick = false));
    }
    this.cardLongPress.end();
    this.cancelPendingCardDrag();
    this.cancelCardDrag();
  }

  /**
   * The end of a drag whose card no longer gets the pointer (its renderer was replaced, the capture was lost): the
   * `pointerup` bubbles to the document instead. A drag the card already ended is gone by then — nothing happens.
   */
  @HostListener('document:pointerup', ['$event'])
  onDocumentPointerUp(pointer: PointerEvent): void {
    if (this.cardDrag()?.pointerId === pointer.pointerId) {
      this.onCardPointerUp(pointer);
    }
  }

  @HostListener('document:pointercancel', ['$event'])
  onDocumentPointerCancel(pointer: PointerEvent): void {
    if (this.cardDrag()?.pointerId === pointer.pointerId) {
      this.onCardPointerCancel();
    }
  }

  /** The window lost focus mid-gesture (another app, a system dialog): no `pointerup` will reach the page. */
  @HostListener('window:blur')
  onWindowBlurForCardDrag(): void {
    this.abortCardGesture();
  }

  /** Drops any card gesture in progress — drag, pending drag, long press — with its ghost, highlight and timers. */
  private abortCardGesture(): void {
    if (this.cardDrag() || this.pendingCardDrag || this.cardLongPress.pending) {
      this.onCardPointerCancel();
    }
  }

  private startCardDrag(pending: PendingCardDrag, x: number, y: number): void {
    if (this.pendingCardDrag !== pending) {
      return;
    }
    // Captured only once the drag starts: capturing on pointerdown would retarget the click of a plain press to the
    // card itself, and the card's link would no longer open the wallet.
    try {
      pending.element.setPointerCapture(pending.pointerId);
    } catch {
      // Capture is an optimisation: without it the card still gets the moves while the pointer stays over it.
    }
    const source = this.walletById(pending.sourceId);
    this.openWalletMenuClosed();
    this.walletContextMenu.set(null);
    this.actionError.set(null);
    this.cardDrag.set({
      sourceId: pending.sourceId,
      sourceName: source?.name ?? '',
      pointerId: pending.pointerId,
      x,
      y,
      targetId: this.walletIdAt(x, y),
    });
  }

  private cancelPendingCardDrag(): void {
    this.pendingCardDrag = null;
  }

  private cancelCardDrag(): void {
    this.cardDrag.set(null);
    this.stopAutoScroll();
  }

  private openWalletMenuClosed(): void {
    if (this.openMenuWalletId()) {
      this.openMenuWalletId.set(null);
      this.menuPopoverPosition.set(null);
    }
  }

  /**
   * The id of the wallet card under the point, if any: a card of this page's `wallets.list` slot, found by the shared
   * marker of `WalletCardGestureDirective` — never by a renderer's own classes (issue #128: the lookup by the
   * default renderer's `.wallets-grid` found no card in the other seven themes, so a drop opened nothing).
   */
  private walletIdAt(x: number, y: number): string | null {
    if (typeof document === 'undefined' || typeof document.elementFromPoint !== 'function') {
      return null;
    }
    const card = document.elementFromPoint(x, y)?.closest<HTMLElement>(`[${WALLET_CARD_ATTRIBUTE}]`);
    if (!card || !this.host.nativeElement.contains(card) || card.closest('dialog')) {
      return null;
    }
    return card.dataset['walletId'] ?? null;
  }

  /** Near the top/bottom edge of the viewport the page scrolls, so a card below the fold can be reached. */
  private updateAutoScroll(y: number): void {
    const height = typeof window === 'undefined' ? 0 : window.innerHeight;
    const step = y < AUTO_SCROLL_EDGE_PX ? -AUTO_SCROLL_STEP_PX : height && y > height - AUTO_SCROLL_EDGE_PX ? AUTO_SCROLL_STEP_PX : 0;
    if (step === 0) {
      this.stopAutoScroll();
      return;
    }
    this.stopAutoScroll();
    this.autoScrollTimer = setInterval(() => {
      window.scrollBy(0, step);
      const drag = this.cardDrag();
      if (drag) {
        this.cardDrag.set({ ...drag, targetId: this.walletIdAt(drag.x, drag.y) });
      }
    }, 16);
  }

  private stopAutoScroll(): void {
    if (this.autoScrollTimer) {
      clearInterval(this.autoScrollTimer);
      this.autoScrollTimer = null;
    }
  }

  // ---- Transfer form opened by a drop ----

  /** Source and target chosen by the drop; `null` — the transfer dialog is closed. */
  readonly transferTarget = signal<{ sourceId: string; targetId: string } | null>(null);
  readonly isTransferSubmitting = signal(false);
  readonly transferError = signal<string | null>(null);

  /** Transfer-form options from `Wallet.accounts` (archived accounts flagged, the form hides them). */
  readonly transferWalletOptions = computed<WalletTransferOption[]>(() =>
    toTransferWalletOptions(this.transferableWallets(), (currencyId) => this.currencyCode(currencyId)),
  );

  openTransfer(sourceId: string, targetId: string): void {
    this.transferError.set(null);
    this.transferTarget.set({ sourceId, targetId });
  }

  /** The form's own «Отмена»: a dirty form asks first (05 «Правила overlays» p.4). */
  requestCloseTransfer(): void {
    if (this.transferFormRef()?.form.dirty) {
      this.discardTarget.set('transfer');
      return;
    }
    this.closeTransfer();
  }

  /** Escape/backdrop/× of the transfer drawer (native `cancel`): same dirty check, the drawer stays open while asking. */
  onTransferDismissRequested(event: Event): void {
    if (this.isTransferSubmitting()) {
      event.preventDefault();
      return;
    }
    if (this.transferFormRef()?.form.dirty) {
      event.preventDefault();
      this.discardTarget.set('transfer');
      return;
    }
    this.closeTransfer();
  }

  closeTransfer(): void {
    if (this.isTransferSubmitting()) {
      return;
    }
    this.transferTarget.set(null);
    this.transferError.set(null);
  }

  saveTransfer(request: CreateTransferRequest): void {
    if (this.isTransferSubmitting()) {
      return;
    }
    this.isTransferSubmitting.set(true);
    this.transferError.set(null);
    // The wallets of the drop name the toast (the request itself may carry accounts instead of wallets).
    const ends = this.transferTarget();
    this.transfersService.create(request).subscribe({
      next: (transfer) => {
        if (transfer) {
          this.motionEvents.publishDataChange({
            kind: 'transfer',
            entityId: transfer.id,
            amount: transfer.amount,
            walletIds: [transfer.sourceWalletId, transfer.targetWalletId],
          });
        }
        this.isTransferSubmitting.set(false);
        const source = (ends && this.walletById(ends.sourceId)?.name) ?? '';
        const target = (ends && this.walletById(ends.targetId)?.name) ?? '';
        this.transferTarget.set(null);
        this.successMessage.set(source && target ? `Перевод «${source}» → «${target}» создан` : 'Перевод создан');
        this.refreshAfterMutation();
      },
      error: (error: unknown) => {
        this.isTransferSubmitting.set(false);
        this.transferError.set(extractErrorMessage(error, 'Не удалось создать перевод.'));
      },
    });
  }

  private today(): string {
    return todayIsoDate();
  }

  onWalletsListAction(intent: WalletsListIntent): void {
    if (intent.type === 'touch-move') {
      this.onCardTouchMove(intent.event);
      return;
    }
    if (intent.type === 'pointer' && intent.phase !== 'down') {
      if (intent.phase === 'move') this.onCardPointerMove(intent.event);
      else if (intent.phase === 'up') this.onCardPointerUp(intent.event);
      else this.onCardPointerCancel();
      return;
    }
    const wallet = this.walletById(intent.walletId);
    if (!wallet) {
      return;
    }
    if (intent.type === 'menu') {
      this.toggleWalletMenu(wallet.id);
    } else if (intent.type === 'pointer') {
      this.onCardPointerDown(intent.event, wallet);
    } else {
      this.onCardContextMenu(intent.event, wallet);
    }
  }

  private walletCard(wallet: Wallet): WalletCardViewModel {
    const funds = this.walletFunds(wallet.id);
    const drag = this.cardDrag();
    return {
      id: wallet.id,
      name: wallet.name,
      typeName: this.walletTypeName(wallet.walletTypeId),
      displayCurrencyCode: this.currencyCode(wallet.displayCurrencyId) ?? '',
      icon: walletIcon(wallet.icon),
      color: walletAccentColor(wallet.color),
      isPrimary: wallet.isPrimary,
      isArchived: wallet.isArchived,
      includeInTotal: wallet.includeInTotal,
      editing: this.isWalletSelected(wallet.id),
      selected: this.isWalletSelected(wallet.id) || this.selectedWalletId() === wallet.id,
      detailQueryParams: { wallet: wallet.id },
      balanceText: this.money(wallet.currentBalance),
      balanceNegative: this.isNegative(wallet.currentBalance),
      accounts:
        wallet.accounts.length > 1
          ? this.cardAccounts(wallet).map((account) => ({
              id: account.id,
              currencyCode: this.currencyCode(account.currencyId) ?? '',
              archived: account.isArchived,
              balanceText: this.money(account.currentBalance),
              negative: this.isNegative(account.currentBalance),
            }))
          : [],
      excludedAccountCodes: wallet.excludedAccountIds.length > 0 ? this.excludedAccountCodes(wallet) : [],
      funds: funds
        ? {
            freeText: this.money(funds.free),
            freeNegative: this.isNegative(funds.free),
            reservedText: this.money(funds.reserved),
            deficitText: this.hasDeficit(funds) ? this.money(funds.deficit) : null,
          }
        : null,
      menuOpen: this.openMenuWalletId() === wallet.id,
      drag: {
        draggable: this.isCardDraggable(wallet),
        source: drag?.sourceId === wallet.id,
        dropTarget: this.isDropTarget(wallet.id),
        dropBlocked: this.isDropBlocked(wallet.id),
      },
    };
  }

  // ---- Display (template): pure view helpers, no business rules or HTTP ----

  /** Currency code by id from the already loaded reference list — for explicit currency display next to a balance (ui-kit §5). */
  protected currencyCode(currencyId: string): string | undefined {
    return this.currencies().find((currency) => currency.id === currencyId)?.code;
  }

  /** Wallet by id — used to fill in the name/details in the archive/delete confirmation dialog. */
  protected walletById(walletId: string): Wallet | undefined {
    return this.wallets().find((wallet) => wallet.id === walletId);
  }

  /** "Selected" card (ui-kit §5 "Wallet card") — the edit or «Добавить счёт» form for this wallet is open. */
  protected isWalletSelected(walletId: string): boolean {
    return this.editingWallet()?.id === walletId || this.addingAccountWallet()?.id === walletId;
  }

  /**
   * Accounts shown on a card: all of them, archived ones marked — their balance is part of the card's sum (UC-31, UC-33).
   * Active accounts first.
   */
  protected cardAccounts(wallet: Wallet) {
    return [...activeAccounts(wallet), ...wallet.accounts.filter((account) => account.isArchived)];
  }

  /** Currency codes of the accounts left out of the wallet balance for a missing rate. */
  protected excludedAccountCodes(wallet: Wallet): string[] {
    return wallet.excludedAccountIds.map((id) => {
      const account = wallet.accounts.find((candidate) => candidate.id === id);
      return (account && this.currencyCode(account.currencyId)) || 'счёт';
    });
  }

  /** An amount with the code of its own currency (each Money carries it), not the wallet's. */
  protected money(value: Money): string {
    // Padding zeros of a converted sum ("0.00000") are dropped; formatMoney rounds it to the currency for display (М19).
    return formatMoney({ ...value, amount: trimFractionZeros(value.amount) }, value.currencyCode ?? this.currencyCode(value.currencyId));
  }

  /** This wallet's entry of the free-funds report (its own currency); `null` when the report has none. */
  protected walletFunds(walletId: string): WalletFreeFunds | null {
    return this.freeFundsByWallet().get(walletId) ?? null;
  }

  /**
   * #163: the share of the selected wallet in the summary — only when it is comparable (walletShare, wallets.models).
   * A computed, so the detail gets the same object until the data changes (no change detection loop).
   */
  protected readonly selectedShare = computed<WalletShare | null>(() => {
    const walletId = this.selectedWalletId();
    const data = this.freeFunds().data;
    const entry = walletId ? this.walletFunds(walletId) : null;
    if (this.freeFunds().status !== 'success' || !data || !entry) {
      return null;
    }
    return walletShare(data, entry, (value) => this.summaryMoney(value));
  });

  /** #163: the reserve positions of the selected wallet (fund name + allocation), in the order of the funds. */
  protected readonly selectedPositions = computed<WalletReservePositions>(() => {
    const walletId = this.selectedWalletId();
    const state = this.reservePositions();
    return {
      status: state.status,
      partial: state.partial,
      positions: state.funds.flatMap((fund) =>
        fund.allocations
          .filter((allocation) => allocation.walletId === walletId)
          .map((allocation) => ({ fundId: fund.id, fundName: fund.name, fundCurrencyId: fund.currencyId, allocation })),
      ),
    };
  });

  protected readonly detailTitle = computed(() => {
    const id = this.shownDetailWalletId();
    return (id && this.wallets().find((wallet) => wallet.id === id)?.name) || 'Кошелёк';
  });

  protected isPositiveDeficit(funds: FreeFunds): boolean {
    return isPositiveAmount(funds.deficitAmount.amount);
  }

  protected hasDeficit(funds: WalletFreeFunds | null): boolean {
    return !!funds && isPositiveAmount(funds.deficit.amount);
  }

  protected isNegative(value: Money): boolean {
    return compareAmounts(value.amount, '0') < 0;
  }

  /** Summary amounts are in the primary wallet currency (the report's Money carries its currency id). */
  protected summaryMoney(value: Money): string {
    return formatMoney(value, this.currencyCode(value.currencyId));
  }

  protected walletTypeName(walletTypeId: string): string {
    return this.walletTypes().find((type) => type.id === walletTypeId)?.name ?? '';
  }

  /** Wallets left out of the summary for a missing exchange rate (ADR-0004 §9), by name when known. */
  protected excludedWalletNames(): string[] {
    return (this.freeFunds().data?.excludedWallets ?? []).map((entry) => this.walletById(entry.walletId)?.name ?? 'кошелёк');
  }

  /** Accent line of a card: the wallet's own valid #RRGGBB colour; otherwise the theme accent. */
  protected colorHint(color: string): string | null {
    return color.trim() && !walletAccentColor(color) ? 'Цвет в формате #RRGGBB, например #4F46E5. Другие значения сохраняются, но не показываются.' : null;
  }

  protected initialBalanceError(): string | null {
    return fieldError(this.form.controls.initialBalanceAmount, {
      required: 'Укажите начальный баланс',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
    });
  }
}

const DRAG_THRESHOLD_PX = 6;
/** After the long press opened the menu, a finger moving this far from the start drags the card instead, px. */
const TOUCH_DRAG_AFTER_PRESS_PX = 12;
const AUTO_SCROLL_EDGE_PX = 48;
const AUTO_SCROLL_STEP_PX = 6;

/** A pointer that went down on a draggable wallet card but has not started dragging yet. */
interface PendingCardDrag {
  element: HTMLElement;
  sourceId: string;
  pointerId: number;
  startX: number;
  startY: number;
  /** Touch: the long press has opened the context menu; a further move starts the drag. */
  armed: boolean;
}

/** A wallet card being dragged onto another one to start a transfer. */
export interface WalletCardDrag {
  sourceId: string;
  sourceName: string;
  pointerId: number;
  x: number;
  y: number;
  /** The wallet card under the pointer (may be the source itself or an incompatible wallet). */
  targetId: string | null;
}

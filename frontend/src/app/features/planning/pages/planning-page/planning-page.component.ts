import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, Subscription, distinctUntilChanged, expand, forkJoin, map, reduce, take } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import {
  PlanStatus,
  PlannedOccurrence,
  PlannedOccurrenceExecuteRequest,
  PlannedTransaction,
  PlannedTransactionWriteRequest,
  PlannedLoanLinkRequest,
} from '../../../../data-access/planning/planning-api.models';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { PlanLinksComponent } from '../../components/plan-links/plan-links.component';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { UpcomingPayment } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, amountValidator, formatMoney, isZeroAmount, positiveAmountValidator } from '@shared/money/money';
import { PLANNING_TERMS, planningScopeText } from '../../view-models/planning-overview.view-model';
import { fieldError } from '@shared/forms/field-error';
import { appendPage } from '@shared/pagination/cursor-page';
import { formatDateText, formatMonthLabel, monthRange, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { BusinessDateService } from '../../../../data-access/settings/business-date.service';
import { CalendarAmounts, calendarDayAmounts, calendarPeriodTotals } from '../../calendar-read-model';
import { PlanningStateService } from '../../state/planning-state.service';
import { parsePlanningQuery } from '../../state/planning-query';
import {
  CalendarEvent,
  LOAN_ITEM_STATUS_LABELS,
  loanItemStatusLabel,
  LOAN_ITEM_STATUS_TONES,
  OCCURRENCE_STATUS_LABELS,
  OCCURRENCE_STATUS_TONES,
  PlanWalletOption,
  buildCalendarEvents,
  buildMonthWeeks,
  groupEventsByDate,
  isExecutable,
  isLoanItemOpen,
  isPaidByLoan,
  occurrenceDisplayStatus,
  recurrenceLabel,
} from '../../planning.models';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { PlanningCalendarComponent } from '../../components/planning-calendar/planning-calendar.component';
import { PlansListComponent } from '../../components/plans-list/plans-list.component';
import {
  PlanningCalendarChipViewModel,
  PlanningCalendarDayAmountsViewModel,
  PlanningCalendarEventViewModel,
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
} from '../../view-models/planning-calendar.view-model';
import { PlanRowViewModel, PlanningListIntent, PlanningListViewModel } from '../../view-models/planning-list.view-model';
import { OccurrenceExecuteFormComponent } from '../../components/occurrence-execute-form/occurrence-execute-form.component';
import { PLAN_FORM_DRAFT_KEY, PLAN_FORM_DRAFT_PARAM, PlanFormComponent, PlanTypeOption } from '../../components/plan-form/plan-form.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { addDays, describeDate } from '@shared/ui/date-input/calendar-date';
import { ContextMenuComponent } from '@shared/ui/context-menu/context-menu.component';
import { ContextMenuEntry, ContextMenuRequest, contextMenuRequest, isContextMenuKey } from '@shared/ui/context-menu/context-menu.models';
import { LongPress } from '@shared/ui/context-menu/long-press';
import { DayContextAction, dayContextMenuEntries, dayContextRoute } from '../../day-context-menu';
import { FORM_DRAFT_QUERY_PARAM, OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { RecentOperationTypes } from '../../../../data-access/reference-data/recent-operation-types';

type PlanningTab = 'occurrences' | 'plans';
type OccurrenceAction = 'execute' | 'move' | 'amount';
type PlanAction = 'details' | 'occurrences' | 'edit' | 'finish' | 'delete';
type CalendarView = 'month' | 'list';
/** Plans tab: all, one-off (no recurrence) or recurring plans. */
type PlanKindFilter = '' | 'once' | 'recurring';

const WEEKDAYS = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
/** Events shown inside a month-grid day before «+N». */
const DAY_EVENT_LIMIT = 2;
/** A narrow viewport opens the calendar as a list (03 §3.3: month on desktop, list on mobile). */
const NARROW_QUERY = '(max-width: 767px)';

/**
 * Planned transactions (#9, ADR-0010 §6, #13). The «Календарь» tab lists the computed occurrences of a month
 * (expected / partial / executed / skipped / overdue) with actions skip/unskip, move, change amount and execute
 * (a prefilled form that creates a regular operation). The «Планы» tab lists the plans with their recurrence and
 * supports create/edit/finish/delete. Until executed a plan changes neither balance nor balance history.
 */
@Component({
  selector: 'app-planning',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    OccurrenceExecuteFormComponent,
    PlanFormComponent,
    PlanLinksComponent,
    BadgeComponent,
    ButtonComponent,
    CheckboxComponent,
    DateInputComponent,
    DialogComponent,
    ErrorStateComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    IconComponent,
    LoadingStateComponent,
    MonthPickerComponent,
    SelectComponent,
    SelectOptionDirective,
    SkeletonComponent,
    TabsComponent,
    ThemeSlotComponent,
    ToastComponent,
    ContextMenuComponent,
  ],
  templateUrl: './planning-page.component.html',
  styleUrl: './planning-page.component.scss',
  providers: [PlanningStateService],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningComponent implements OnInit {
  private readonly planningService = inject(PlanningApiService);
  private readonly reportingService = inject(ReportingApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly businessDate = inject(BusinessDateService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly debtsService = inject(DebtsApiService);
  private readonly fundsService = inject(FundsApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly recentTypes = inject(RecentOperationTypes);
  private readonly editorReturn = inject(OperationTypesEditorReturn);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  /**
   * Shared state of «Планирование» (ADR-0017 §11): the month of the calendar is the `month` of the URL, the sums of the
   * days and of the month come from its financial plan; a confirmed write reloads it.
   */
  readonly planningState = inject(PlanningStateService);
  /** The day to select after the month of the URL changes (a drop on a day of the adjacent month). */
  private pendingSelectedDate: string | null = null;
  /** `?planId=` (drill-down from the forecast): the plan detail opens once the plan list has loaded. */
  private pendingPlanId: string | null = null;
  /** The open plan detail came from `?planId=`: closing it drops the parameter (reload must not reopen it). */
  private planIdInUrl = false;

  /** Default renderers of slots `planning.calendar` and `planning.list` (ADR-0015 §4). */
  readonly calendarRenderer = PlanningCalendarComponent;
  readonly plansListRenderer = PlansListComponent;
  protected readonly loanStatusLabels = LOAN_ITEM_STATUS_LABELS;
  protected readonly loanStatusTones = LOAN_ITEM_STATUS_TONES;
  protected readonly describeDate = describeDate;
  protected readonly statusLabels = OCCURRENCE_STATUS_LABELS;
  protected readonly statusTones = OCCURRENCE_STATUS_TONES;
  protected readonly displayStatus = occurrenceDisplayStatus;
  protected readonly isExecutable = isExecutable;
  protected readonly isPaidByLoan = isPaidByLoan;
  protected readonly recurrenceLabel = recurrenceLabel;
  protected readonly formatDateText = formatDateText;
  protected readonly formatMonthLabel = formatMonthLabel;

  readonly tabs: TabDefinition[] = [
    { id: 'occurrences', label: 'Календарь' },
    { id: 'plans', label: 'Планы' },
  ];
  readonly activeTab = signal<PlanningTab>('occurrences');
  /**
   * The page is routed as `/planning/calendar` or `/planning/plans` (ADR-0017 §11): the section tabs switch the view
   * and the inner tabs are hidden. Without the route param (tests, embedding) the inner tabs work as before.
   */
  readonly routedView = signal(false);

  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly typeOptions = signal<PlanTypeOption[]>([]);
  readonly lookupsError = signal<string | null>(null);

  // occurrences
  /** `YYYY-MM` of the calendar — the shared `month` of «Планирование» (URL). */
  readonly month = this.planningState.month;
  readonly occurrences = signal<PlannedOccurrence[]>([]);
  readonly occurrencesLoading = signal(false);
  readonly occurrencesError = signal<string | null>(null);
  readonly occurrenceFilter = this.formBuilder.nonNullable.group({ planId: [''] });
  readonly rowActionsOccurrence = signal<PlannedOccurrence | null>(null);
  private nextOccurrenceAction: { action: OccurrenceAction; occurrence: PlannedOccurrence } | null = null;
  readonly executeOccurrence = signal<PlannedOccurrence | null>(null);
  readonly moveOccurrence = signal<PlannedOccurrence | null>(null);
  readonly amountOccurrence = signal<PlannedOccurrence | null>(null);
  readonly moveForm = this.formBuilder.nonNullable.group({ date: ['', Validators.required] });
  readonly amountForm = this.formBuilder.nonNullable.group({
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    applyToFollowing: [false],
  });

  // calendar view
  readonly view = signal<CalendarView>(prefersList() ? 'list' : 'month');
  /** The business date (ADR-0020 §1): rolls over at midnight of the user's zone while the page is open. */
  readonly today = this.businessDate.today;
  readonly selectedDate = signal<string | null>(todayIsoDate());
  /** Day that holds the grid's Tab stop after arrow-key moves (null — follow the selected day). */
  readonly focusedDate = signal<string | null>(null);

  // loan schedule items — a separate source of the calendar (never PlannedTransactions)
  readonly loans = signal<Loan[]>([]);
  readonly loansError = signal<string | null>(null);

  // plan detail
  readonly detailPlan = signal<PlannedTransaction | null>(null);
  readonly detailOccurrences = signal<PlannedOccurrence[]>([]);
  readonly detailLoading = signal(false);
  readonly detailError = signal<string | null>(null);
  /** The in-flight detail request: opening another plan or closing the detail cancels it. */
  private detailRequest?: Subscription;
  /** R1b: funds for the «payment of a goal» link of the plan detail (loaded with the first detail). */
  readonly funds = signal<Fund[]>([]);
  private fundsLoaded = false;
  readonly linkSubmitting = signal(false);
  readonly linkError = signal<string | null>(null);

  // plans
  readonly plans = signal<PlannedTransaction[]>([]);
  readonly plansNextCursor = signal<string | null>(null);
  readonly plansHasMore = signal(false);
  readonly plansLoading = signal(false);
  readonly plansError = signal<string | null>(null);
  readonly planFilter = this.formBuilder.nonNullable.group({ status: ['Active' as PlanStatus | ''], kind: ['' as PlanKindFilter] });
  /** One-off / recurring filter of the plans tab: applied to the loaded pages (the API has no such filter). */
  private readonly planKindFilter = signal<PlanKindFilter>('');
  readonly visiblePlans = computed(() => {
    const kind = this.planKindFilter();
    return kind ? this.plans().filter((plan) => (plan.recurrence ? 'recurring' : 'once') === kind) : this.plans();
  });
  /** The status filter of the plans tab as a signal (for the `planning.list` view model). */
  private readonly planStatusFilter = signal<PlanStatus | ''>('Active');
  readonly rowActionsPlan = signal<PlannedTransaction | null>(null);
  private nextPlanAction: { action: PlanAction; plan: PlannedTransaction } | null = null;
  /** The open plan form; `restoreDraft` — reopened from the reference editor with the saved draft (issue #65 §6). */
  readonly planFormState = signal<{ plan: PlannedTransaction | null; restoreDraft?: boolean } | null>(null);
  readonly confirmState = signal<{ action: 'finish' | 'delete'; plan: PlannedTransaction } | null>(null);

  readonly successMessage = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  /** Every plan known to the page (for names, statuses and the occurrence filter), independent of the plans tab filter. */
  readonly allPlans = signal<PlannedTransaction[]>([]);

  /**
   * Expected sums of the days (`scheduled.days[]`, or the filtered plan's items) and of the month (`totals.schedule`, or
   * the plan's `scheduled.byPlan[]` row) — from the read model, never added up here (ADR-0017 §11, ADR-0011 п. 9).
   */
  readonly dayAmounts = computed(() => calendarDayAmounts(this.planningState.plan(), this.planFilterId() || null));
  readonly periodTotals = computed(() => calendarPeriodTotals(this.planningState.plan(), this.planFilterId() || null));

  /** Plan occurrences of the month plus, without a plan filter, the loan schedule items of the month. */
  readonly events = computed<CalendarEvent[]>(() => {
    const { from, to } = monthRange(this.month());
    const loans = this.planFilterId() ? [] : this.loans();
    return buildCalendarEvents(this.occurrences(), loans, from, to);
  });

  readonly weeks = computed(() => buildMonthWeeks(this.month(), this.today(), this.events()));
  readonly dayGroups = computed(() => groupEventsByDate(this.events()));
  readonly selectedDayEvents = computed(() => {
    const date = this.selectedDate();
    return date ? this.events().filter((event) => event.date === date) : [];
  });
  readonly loanEventCount = computed(() => this.events().filter((event) => event.kind === 'loan').length);
  readonly openLoanEventCount = computed(
    () => this.events().filter((event) => event.kind === 'loan' && isLoanItemOpen(event.item)).length,
  );

  /** Upcoming not final occurrences of the plan in the detail (from today on). */
  readonly detailUpcoming = computed(() =>
    this.detailOccurrences()
      .filter((occurrence) => isExecutable(occurrence) && (occurrence.isOverdue || occurrence.effectiveDate >= this.today()))
      .slice(0, 8),
  );
  /** Executed / partially executed occurrences of the plan in the detail, newest first. */
  readonly detailHistory = computed(() =>
    this.detailOccurrences()
      .filter((occurrence) => occurrence.executions.length > 0 || occurrence.status === 'Skipped')
      .reverse()
      .slice(0, 12),
  );

  protected readonly planFilterId = signal('');

  readonly overdueCount = computed(() => this.occurrences().filter((occurrence) => occurrence.isOverdue).length);

  /**
   * Overdue planned expenses and loan payments of other months (GET /reporting/upcoming-payments, up to 366 days
   * back): the calendar shows one month, so without this an occurrence forgotten last month would stay unnoticed.
   * Planned income is not in that report (it lists payments only). With a plan filter only that plan counts.
   */
  private readonly overduePayments = signal<UpcomingPayment[]>([]);
  readonly overdueElsewhere = computed(() => {
    const month = this.month();
    const planId = this.planFilterId();
    const counts = new Map<string, number>();
    for (const item of this.overduePayments()) {
      const itemMonth = item.date.slice(0, 7);
      if (itemMonth === month || (planId && item.plannedTransactionId !== planId)) {
        continue;
      }
      counts.set(itemMonth, (counts.get(itemMonth) ?? 0) + 1);
    }
    return [...counts.entries()].sort(([a], [b]) => a.localeCompare(b)).map(([itemMonth, count]) => ({ month: itemMonth, count }));
  });

  /** Any not archived wallet (ADR-0012: the operation is in the plan currency on the wallet's account of it, К1). */
  readonly executeWallets = computed<PlanWalletOption[]>(() => (this.executeOccurrence() ? this.walletOptions() : []));
  /** #96: the fund a fund-linked occurrence is paid from (its execution is a spending of the fund). */
  readonly executeFund = computed<Fund | null>(() => {
    const fundId = this.executeOccurrence()?.fundId;
    return fundId ? (this.funds().find((fund) => fund.id === fundId) ?? null) : null;
  });

  readonly walletOptions = computed<PlanWalletOption[]>(() =>
    this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyId: wallet.displayCurrencyId,
        accountingStartDate: wallet.accountingStartDate,
        accounts: wallet.accounts.map((account) => ({
          id: account.id,
          currencyId: account.currencyId,
          accountingStartDate: account.accountingStartDate,
          isArchived: account.isArchived,
        })),
      })),
  );

  constructor() {
    // The month lives in the URL (shared with the other tabs): a new month resets the selection and loads its occurrences.
    this.route.queryParamMap
      .pipe(
        map((params) => parsePlanningQuery(params, this.planningState.currentMonth()).month),
        distinctUntilChanged(),
        takeUntilDestroyed(),
      )
      .subscribe((month) => this.onMonthChanged(month));
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const view = params.get('view');
      if (view === 'calendar' || view === 'plans') {
        this.routedView.set(true);
        this.activeTab.set(view === 'plans' ? 'plans' : 'occurrences');
      }
    });
    this.occurrenceFilter.controls.planId.valueChanges.pipe(takeUntilDestroyed()).subscribe((planId) => {
      this.planFilterId.set(planId);
      this.loadOccurrences();
    });
    this.planFilter.controls.kind.valueChanges.pipe(takeUntilDestroyed()).subscribe((kind) => this.planKindFilter.set(kind));
    this.planFilter.controls.status.valueChanges.pipe(takeUntilDestroyed()).subscribe((status) => {
      this.planStatusFilter.set(status);
      this.loadPlans();
    });
    this.listenForDayLongPress();
  }

  // ---- Day context menu (issue #65 §3): right click, touch long press, ContextMenu key / Shift+F10 on a day ----

  /** The open day menu: the date of the cell (local `yyyy-MM-dd`, adjacent months too) and where it opened. */
  readonly dayContextMenu = signal<{ date: string; title: string; entries: readonly ContextMenuEntry[]; request: ContextMenuRequest } | null>(null);
  private longPressDay: { date: string; element: HTMLElement } | null = null;
  private readonly dayLongPress = new LongPress((x, y) => this.onDayLongPress(x, y));

  openDayContextMenu(date: string, request: ContextMenuRequest): void {
    this.dayContextMenu.set({ date, title: describeDate(date), entries: dayContextMenuEntries(date, this.today()), request });
  }

  /** The day's `contextmenu` (forwarded by every calendar renderer): the menu instead of the system one, not during a drag. */
  onDayContextMenu(event: MouseEvent, date: string): void {
    event.preventDefault();
    if (this.drag() || this.pendingDrag) {
      return;
    }
    if (this.dayContextMenu()?.date === date && this.suppressNextDayClick) {
      return; // the browser's own event of our long press
    }
    const cell = ((event.target as HTMLElement | null)?.closest<HTMLElement>('[data-date]') ?? event.currentTarget) as HTMLElement | null;
    if (cell) {
      this.dayLongPress.cancel();
      this.openDayContextMenu(date, contextMenuRequest(cell, event));
    }
  }

  /** «Добавить трату» / «Добавить доход»: the regular form of an actual operation with the date of the day. */
  onDayContextSelect(date: string, id: string): void {
    const route = dayContextRoute(id as DayContextAction, date);
    this.router.navigate([route.path], { queryParams: route.queryParams });
  }

  private onDayLongPress(x: number, y: number): void {
    const target = this.longPressDay;
    if (!target || this.drag() || this.pendingDrag) {
      return;
    }
    this.suppressNextDayClick = true;
    this.openDayContextMenu(target.date, { x, y, returnFocus: target.element });
  }

  /**
   * Touch long press on a day of the month grid (DOM contract `.month__grid [data-date]`, any theme): the owner
   * listens on its host, so renderers forward only `contextmenu`. A press on a draggable chip is the chip's drag; a
   * move cancels the press (the page scrolls as before).
   */
  private listenForDayLongPress(): void {
    const element = this.host.nativeElement;
    const down = (event: PointerEvent) => {
      const day = (event.target as HTMLElement | null)?.closest?.<HTMLElement>('.month__grid [data-date]');
      if (!day || this.pendingDrag || this.drag()) {
        this.dayLongPress.cancel();
        return;
      }
      this.longPressDay = { date: day.dataset['date'] ?? '', element: day };
      this.dayLongPress.start(event);
    };
    const move = (event: PointerEvent) => {
      this.dayLongPress.move(event);
    };
    const end = (event: PointerEvent) => {
      if (this.dayLongPress.firedFor(event.pointerId)) {
        setTimeout(() => (this.suppressNextDayClick = false));
      }
      this.dayLongPress.end(event);
    };
    element.addEventListener('pointerdown', down);
    element.addEventListener('pointermove', move);
    element.addEventListener('pointerup', end);
    element.addEventListener('pointercancel', end);
    inject(DestroyRef).onDestroy(() => {
      this.dayLongPress.cancel();
      element.removeEventListener('pointerdown', down);
      element.removeEventListener('pointermove', move);
      element.removeEventListener('pointerup', end);
      element.removeEventListener('pointercancel', end);
    });
  }

  ngOnInit(): void {
    this.pendingPlanId = this.route.snapshot.queryParamMap.get('planId');
    this.loadLookups();
    this.loadLoans();
    this.loadPlans();
    this.reopenPlanFormFromDraft();
  }

  /** Back from the reference editor (`?draft=plan-form&planForm=<id|new>`): the same plan form with the saved draft. */
  private reopenPlanFormFromDraft(): void {
    const query = this.route.snapshot.queryParamMap;
    if (!this.editorReturn.isRequested(query, PLAN_FORM_DRAFT_KEY)) {
      return;
    }
    const target = query.get(PLAN_FORM_DRAFT_PARAM);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { [FORM_DRAFT_QUERY_PARAM]: null, [PLAN_FORM_DRAFT_PARAM]: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    if (!target || target === 'new') {
      this.planFormState.set({ plan: null, restoreDraft: true });
      return;
    }
    this.planningService.get(target).subscribe({
      next: (plan) => this.planFormState.set({ plan, restoreDraft: true }),
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'План не найден — возможно, он удалён.')),
    });
  }

  setView(view: CalendarView): void {
    this.view.set(view);
  }

  selectDate(date: string): void {
    this.selectedDate.set(date);
    this.focusedDate.set(date);
  }

  /**
   * Roving tabindex of the month grid (WAI-ARIA grid pattern): one Tab stop — the focused day, else the selected day,
   * else today, else the first day of the month; arrows move inside the grid.
   */
  readonly tabStopDate = computed(() => {
    const days = this.weeks().flat();
    const visible = (date: string | null) => (date && days.some((day) => day.date === date) ? date : null);
    return (
      visible(this.focusedDate()) ??
      visible(this.selectedDate()) ??
      visible(this.today()) ??
      days.find((day) => day.inMonth)?.date ??
      null
    );
  });

  /** ←/→ — a day, ↑/↓ — a week, Home/End — the start/end of the week; Enter/Space select the day (native button). */
  onGridKeydown(event: KeyboardEvent): void {
    const days = this.weeks().flat();
    const current = days.findIndex((day) => day.date === this.tabStopDate());
    if (current < 0) {
      return;
    }
    const weekStart = current - (current % 7);
    const targets: Record<string, number> = {
      ArrowLeft: current - 1,
      ArrowRight: current + 1,
      ArrowUp: current - 7,
      ArrowDown: current + 7,
      Home: weekStart,
      End: weekStart + 6,
    };
    const target = targets[event.key];
    if (target === undefined) {
      return;
    }
    event.preventDefault();
    const day = days[target];
    if (!day) {
      return;
    }
    this.focusedDate.set(day.date);
    const grid = event.currentTarget as HTMLElement;
    // The tabindex changes on the next render; focus the button now so the move is immediate.
    grid.querySelector<HTMLButtonElement>(`[data-date="${day.date}"]`)?.focus();
  }

  /**
   * Loan schedules for the calendar: every page of GET /loans (each loan carries its full schedule), so a month is
   * never shown from a partial first page. A failure only hides loan payments and says so.
   */
  loadLoans(): void {
    this.loansError.set(null);
    const page$ = (cursor?: string) => this.debtsService.listLoans({ limit: 100, cursor });
    page$()
      .pipe(
        expand((page) => (page.pagination.hasMore && page.pagination.nextCursor ? page$(page.pagination.nextCursor) : EMPTY)),
        take(50),
        reduce((all, page) => [...all, ...page.data], [] as Loan[]),
      )
      .subscribe({
        next: (loans) => this.loans.set(loans),
        error: (error: unknown) => {
          this.loans.set([]);
          this.loansError.set(extractErrorMessage(error, 'Не удалось загрузить платежи по кредитам.'));
        },
      });
  }

  selectTab(id: string): void {
    this.showTab(id as PlanningTab);
  }

  /** Switches the view; when routed — through the URL (`calendar` / `plans`), keeping the shared query params. */
  private showTab(tab: PlanningTab): void {
    this.activeTab.set(tab);
    if (this.routedView()) {
      this.router.navigate(['..', tab === 'plans' ? 'plans' : 'calendar'], {
        relativeTo: this.route,
        queryParams: { planId: null },
        queryParamsHandling: 'merge',
      });
    }
  }

  loadLookups(): void {
    this.lookupsError.set(null);
    forkJoin({
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      types: this.operationTypesStore.page(),
      plans: this.planningService.list({ limit: 100 }),
    }).subscribe({
      next: ({ currencies, wallets, types, plans }) => {
        this.currencies.set(currencies.data);
        this.wallets.set(wallets.data);
        this.typeOptions.set(
          types.data
            .flatMap((type) => (type.behaviorKind === 'Income' || type.behaviorKind === 'Expense' ? [{ type, direction: type.behaviorKind }] : [])),
        );
        this.allPlans.set(plans.data);
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить кошельки и справочники.')),
    });
  }

  /** A type added from the plan form joins the list (other plans and the calendar labels use it). */
  onTypeCreated(option: PlanTypeOption): void {
    this.typeOptions.update((list) => (list.some((item) => item.type.id === option.type.id) ? list : [...list, option]));
  }

  // ---- occurrences ----

  previousMonth(): void {
    this.planningState.shiftMonth(-1);
  }

  nextMonth(): void {
    this.planningState.shiftMonth(1);
  }

  currentMonth(): void {
    this.goToMonth(this.today().slice(0, 7));
  }

  isCurrentMonth(): boolean {
    return this.month() === this.today().slice(0, 7);
  }

  /** Opens the month through the shared state (URL); the same month is reloaded in place. */
  goToMonth(month: string): void {
    if (month === this.month()) {
      this.onMonthChanged(month);
    } else {
      this.planningState.setMonth(month);
    }
  }

  private onMonthChanged(month: string): void {
    // The selected day follows the month: today in the current month, otherwise nothing until the user picks a day.
    const pending = this.pendingSelectedDate;
    this.pendingSelectedDate = null;
    this.selectedDate.set(pending?.startsWith(month) ? pending : this.today().startsWith(month) ? this.today() : null);
    this.focusedDate.set(null);
    this.loadOccurrences();
  }

  loadOccurrences(): void {
    this.loadOverduePayments();
    const { from, to } = monthRange(this.month());
    const planId = this.occurrenceFilter.getRawValue().planId;
    this.occurrencesLoading.set(true);
    this.occurrencesError.set(null);
    this.planningService.listOccurrences({ from, to, plannedTransactionId: planId || undefined }).subscribe({
      next: (list) => {
        this.occurrences.set([...list.data].sort((a, b) => a.effectiveDate.localeCompare(b.effectiveDate)));
        this.occurrencesLoading.set(false);
      },
      error: (error: unknown) => {
        this.occurrencesError.set(extractErrorMessage(error, 'Не удалось загрузить наступления.'));
        this.occurrencesLoading.set(false);
      },
    });
  }

  private loadOverduePayments(): void {
    // days=1: only overdue items matter here; a failure (or no primary wallet) just hides the hint.
    this.reportingService.getUpcomingPayments(1).subscribe({
      next: (payments) =>
        this.overduePayments.set(payments.items.filter((item) => item.isOverdue)),
      error: () => this.overduePayments.set([]),
    });
  }

  resetOccurrenceFilter(): void {
    this.occurrenceFilter.setValue({ planId: '' });
  }

  openOccurrenceActions(occurrence: PlannedOccurrence): void {
    this.actionError.set(null);
    this.rowActionsOccurrence.set(occurrence);
  }

  closeOccurrenceActions(): void {
    this.nextOccurrenceAction = null;
    this.rowActionsOccurrence.set(null);
  }

  chooseOccurrenceAction(action: OccurrenceAction, occurrence: PlannedOccurrence): void {
    this.nextOccurrenceAction = { action, occurrence };
    this.rowActionsOccurrence.set(null);
  }

  onOccurrenceActionsClosed(): void {
    const next = this.nextOccurrenceAction;
    this.nextOccurrenceAction = null;
    if (!next) {
      return;
    }
    this.submitError.set(null);
    if (next.action === 'execute') {
      if (next.occurrence.fundId) {
        this.loadFunds();
      }
      this.executeOccurrence.set(next.occurrence);
    } else if (next.action === 'move') {
      this.moveForm.reset({ date: next.occurrence.effectiveDate });
      this.moveOccurrence.set(next.occurrence);
    } else {
      this.amountForm.reset({ amount: next.occurrence.plannedAmount.amount, applyToFollowing: false });
      this.amountOccurrence.set(next.occurrence);
    }
  }

  // ---- Drag-and-drop move of an occurrence in the month grid ----
  // Pointer events cover mouse, pen and touch alike. Mouse/pen start dragging after a small movement; touch starts
  // after a long press so that a swipe still scrolls the page. The drop target is the day button under the pointer.
  // Dropping on the original schedule date cancels the move (as «Вернуть по расписанию»); the dialog «Перенести…»
  // stays the keyboard way.

  readonly drag = signal<OccurrenceDrag | null>(null);
  private pendingDrag: PendingDrag | null = null;
  private suppressNextDayClick = false;

  /** Same rule as the «Перенести…» action: an active plan, not skipped and not executed. */
  isDraggable(event: CalendarEvent): boolean {
    return (
      event.kind === 'plan' &&
      this.isPlanActive(event.occurrence.plannedTransactionId) &&
      event.occurrence.status !== 'Skipped' &&
      event.occurrence.status !== 'Executed'
    );
  }

  onChipPointerDown(pointer: PointerEvent, event: CalendarEvent): void {
    if (event.kind !== 'plan' || !this.isDraggable(event) || this.isSubmitting() || (pointer.pointerType === 'mouse' && pointer.button !== 0)) {
      return;
    }
    const element = pointer.currentTarget as HTMLElement;
    const pending: PendingDrag = {
      occurrence: event.occurrence,
      title: this.eventTitle(event),
      pointerId: pointer.pointerId,
      startX: pointer.clientX,
      startY: pointer.clientY,
      element,
      timer: null,
    };
    if (pointer.pointerType === 'touch') {
      pending.timer = setTimeout(() => this.startDrag(pending, pending.startX, pending.startY), TOUCH_DRAG_DELAY_MS);
    }
    this.pendingDrag = pending;
    try {
      element.setPointerCapture(pointer.pointerId);
    } catch {
      // Capture is an optimisation: without it the document still receives the pointer events.
    }
  }

  onChipPointerMove(pointer: PointerEvent): void {
    const pending = this.pendingDrag;
    if (pending && pending.pointerId === pointer.pointerId && !this.drag()) {
      const distance = Math.hypot(pointer.clientX - pending.startX, pointer.clientY - pending.startY);
      if (pointer.pointerType === 'touch') {
        // Moving before the long press ends is a scroll, not a drag.
        if (distance > DRAG_THRESHOLD_PX) {
          this.cancelPendingDrag();
        }
        return;
      }
      if (distance > DRAG_THRESHOLD_PX) {
        this.startDrag(pending, pointer.clientX, pointer.clientY);
      }
    }
    const drag = this.drag();
    if (drag && drag.pointerId === pointer.pointerId) {
      pointer.preventDefault();
      this.drag.set({ ...drag, x: pointer.clientX, y: pointer.clientY, targetDate: this.dayDateAt(pointer.clientX, pointer.clientY) });
    }
  }

  onChipPointerUp(pointer: PointerEvent): void {
    const drag = this.drag();
    this.cancelPendingDrag();
    if (!drag || drag.pointerId !== pointer.pointerId) {
      return;
    }
    this.drag.set(null);
    this.suppressNextDayClick = true;
    // The click that follows pointerup (if any) belongs to the drag, not to the day under the pointer.
    setTimeout(() => (this.suppressNextDayClick = false));
    const target = this.dayDateAt(pointer.clientX, pointer.clientY);
    if (target && target !== drag.occurrence.effectiveDate) {
      this.moveByDrop(drag.occurrence, target);
    }
  }

  /**
   * Touch keeps native panning (no `touch-action: none`), so a swipe that starts on a chip still scrolls. Once the
   * long press has started a drag, the touch moves are claimed here so the browser does not pan (or cancel the drag).
   */
  onChipTouchMove(event: TouchEvent): void {
    if (this.drag() && event.cancelable) {
      event.preventDefault();
    }
  }

  /** The long press on a draggable chip starts a drag, not the system context menu. */
  onChipContextMenu(event: MouseEvent, calendarEvent: CalendarEvent): void {
    if (this.isDraggable(calendarEvent)) {
      event.preventDefault();
    }
  }

  onChipPointerCancel(): void {
    this.cancelPendingDrag();
    this.drag.set(null);
  }

  onDragKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape' && this.drag()) {
      event.preventDefault();
      this.onChipPointerCancel();
    }
  }

  onDayClick(date: string): void {
    if (this.suppressNextDayClick) {
      this.suppressNextDayClick = false;
      return;
    }
    this.selectDate(date);
  }

  private startDrag(pending: PendingDrag, x: number, y: number): void {
    if (this.pendingDrag !== pending) {
      return;
    }
    this.drag.set({
      occurrence: pending.occurrence,
      title: pending.title,
      pointerId: pending.pointerId,
      x,
      y,
      targetDate: this.dayDateAt(x, y),
    });
  }

  private cancelPendingDrag(): void {
    if (this.pendingDrag?.timer) {
      clearTimeout(this.pendingDrag.timer);
    }
    this.pendingDrag = null;
  }

  /** The date of the month-grid day under the point, if any. */
  private dayDateAt(x: number, y: number): string | null {
    if (typeof document === 'undefined' || typeof document.elementFromPoint !== 'function') {
      return null;
    }
    const element = document.elementFromPoint(x, y);
    const day = element?.closest<HTMLElement>('.month__grid [data-date]');
    return day?.dataset['date'] ?? null;
  }

  private moveByDrop(occurrence: PlannedOccurrence, date: string): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.actionError.set(null);
    this.planningService.moveOccurrence(occurrence.plannedTransactionId, occurrence.occurrenceDate, date).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.successMessage.set(date === occurrence.occurrenceDate ? 'Перенос отменён' : `Перенесено на ${formatDateText(date)}`);
        // A day of the adjacent month shown in the grid: open that month so the moved payment stays visible.
        const targetMonth = date.slice(0, 7);
        if (targetMonth !== this.month()) {
          this.pendingSelectedDate = date;
          this.planningState.setMonth(targetMonth);
          if (this.detailPlan()) {
            this.loadPlanDetail();
          }
          return;
        }
        this.selectDate(date);
        this.reloadAfterOccurrenceChange();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось перенести наступление.'));
        this.loadOccurrences();
      },
    });
  }

  /** Skip / unskip run right away from the actions dialog: both are reversible. */
  toggleSkip(occurrence: PlannedOccurrence): void {
    this.closeOccurrenceActions();
    const request$ =
      occurrence.status === 'Skipped'
        ? this.planningService.unskipOccurrence(occurrence.plannedTransactionId, occurrence.occurrenceDate)
        : this.planningService.skipOccurrence(occurrence.plannedTransactionId, occurrence.occurrenceDate);
    request$.subscribe({
      next: () => {
        this.successMessage.set(occurrence.status === 'Skipped' ? 'Пропуск отменён' : 'Наступление пропущено');
        this.reloadAfterOccurrenceChange();
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось изменить наступление.')),
    });
  }

  closeExecute(): void {
    if (!this.isSubmitting()) {
      this.executeOccurrence.set(null);
      this.submitError.set(null);
    }
  }

  saveExecute(request: PlannedOccurrenceExecuteRequest): void {
    const occurrence = this.executeOccurrence();
    if (!occurrence) {
      return;
    }
    this.submit(
      this.planningService.executeOccurrence(occurrence.plannedTransactionId, occurrence.occurrenceDate, request),
      'Не удалось исполнить наступление.',
      () => {
        this.executeOccurrence.set(null);
        this.successMessage.set('Операция создана');
        this.reloadAfterOccurrenceChange();
        this.reloadPlansLookup();
      },
    );
  }

  closeMove(): void {
    if (!this.isSubmitting()) {
      this.moveOccurrence.set(null);
      this.submitError.set(null);
    }
  }

  saveMove(): void {
    const occurrence = this.moveOccurrence();
    if (!occurrence) {
      return;
    }
    if (this.moveForm.invalid) {
      this.moveForm.markAllAsTouched();
      return;
    }
    const date = this.moveForm.getRawValue().date;
    this.submit(this.planningService.moveOccurrence(occurrence.plannedTransactionId, occurrence.occurrenceDate, date), 'Не удалось перенести наступление.', () => {
      this.moveOccurrence.set(null);
      this.successMessage.set(date === occurrence.occurrenceDate ? 'Перенос отменён' : `Перенесено на ${formatDateText(date)}`);
      this.reloadAfterOccurrenceChange();
    });
  }

  /** Moving back to the original schedule date cancels the move. */
  resetMove(): void {
    const occurrence = this.moveOccurrence();
    if (occurrence) {
      this.moveForm.setValue({ date: occurrence.occurrenceDate });
      this.saveMove();
    }
  }

  closeAmount(): void {
    if (!this.isSubmitting()) {
      this.amountOccurrence.set(null);
      this.submitError.set(null);
    }
  }

  saveAmount(reset = false): void {
    const occurrence = this.amountOccurrence();
    if (!occurrence) {
      return;
    }
    if (!reset && this.amountForm.invalid) {
      this.amountForm.markAllAsTouched();
      return;
    }
    const value = this.amountForm.getRawValue();
    const amount = reset ? null : value.amount.trim();
    const applyToFollowing = !reset && value.applyToFollowing;
    this.submit(
      this.planningService.changeOccurrenceAmount(occurrence.plannedTransactionId, occurrence.occurrenceDate, amount, applyToFollowing),
      'Не удалось изменить сумму наступления.',
      () => {
        this.amountOccurrence.set(null);
        this.successMessage.set(
          reset ? 'Сумма плана восстановлена' : applyToFollowing ? 'Сумма изменена для этого и следующих платежей' : 'Сумма наступления изменена',
        );
        this.reloadAfterOccurrenceChange();
        if (applyToFollowing) {
          this.reloadPlansAfterAmountChange(occurrence.plannedTransactionId);
        }
      },
    );
  }

  moveDateError(): string | null {
    return fieldError(this.moveForm.controls.date, 'Укажите дату');
  }

  occurrenceAmountError(): string | null {
    return fieldError(this.amountForm.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  // ---- plans ----

  loadPlans(): void {
    this.plansLoading.set(true);
    this.plansError.set(null);
    const status = this.planFilter.getRawValue().status || undefined;
    this.planningService.list({ status }).subscribe({
      next: (page) => {
        this.plans.set(page.data);
        this.plansNextCursor.set(page.pagination.nextCursor);
        this.plansHasMore.set(page.pagination.hasMore);
        this.plansLoading.set(false);
        this.openPendingPlan();
      },
      error: (error: unknown) => {
        this.plansError.set(extractErrorMessage(error, 'Не удалось загрузить плановые операции.'));
        this.plansLoading.set(false);
      },
    });
  }

  loadMorePlans(): void {
    const cursor = this.plansNextCursor();
    if (!cursor || this.plansLoading()) {
      return;
    }
    this.plansLoading.set(true);
    const status = this.planFilter.getRawValue().status || undefined;
    this.planningService.list({ status, cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.plans(), page);
        this.plans.set(result.items);
        this.plansNextCursor.set(result.nextCursor);
        this.plansHasMore.set(result.hasMore);
        this.plansLoading.set(false);
      },
      error: (error: unknown) => {
        this.plansError.set(extractErrorMessage(error, 'Не удалось загрузить следующую страницу.'));
        this.plansLoading.set(false);
      },
    });
  }

  openCreatePlan(): void {
    this.submitError.set(null);
    this.planFormState.set({ plan: null });
  }

  closePlanForm(): void {
    if (!this.isSubmitting()) {
      this.planFormState.set(null);
      this.submitError.set(null);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  savePlan(request: PlannedTransactionWriteRequest): void {
    const state = this.planFormState();
    if (!state) {
      return;
    }
    const request$ = state.plan ? this.planningService.update(state.plan.id, request) : this.planningService.create(request);
    this.submit(request$, 'Не удалось сохранить плановую операцию.', () => {
      this.recentTypes.recordUsed(request.operationTypeId);
      this.planFormState.set(null);
      this.successMessage.set(state.plan ? 'План сохранён' : 'План создан');
      this.loadPlans();
      this.loadOccurrences();
      this.reloadPlansLookup();
    });
  }

  openPlanActions(plan: PlannedTransaction): void {
    this.rowActionsPlan.set(plan);
  }

  closePlanActions(): void {
    this.nextPlanAction = null;
    this.rowActionsPlan.set(null);
  }

  choosePlanAction(action: PlanAction, plan: PlannedTransaction): void {
    this.nextPlanAction = { action, plan };
    this.rowActionsPlan.set(null);
  }

  onPlanActionsClosed(): void {
    const next = this.nextPlanAction;
    this.nextPlanAction = null;
    if (!next) {
      return;
    }
    this.submitError.set(null);
    switch (next.action) {
      case 'details':
        this.openPlanDetail(next.plan);
        break;
      case 'occurrences':
        this.detailPlan.set(null);
        this.showTab('occurrences');
        this.occurrenceFilter.setValue({ planId: next.plan.id });
        break;
      case 'edit':
        this.planFormState.set({ plan: next.plan });
        break;
      case 'finish':
      case 'delete':
        this.confirmState.set({ action: next.action, plan: next.plan });
        break;
    }
  }

  /**
   * Opens the plan from `?planId=` when it is in the loaded list. There is no GET-by-id for plans, so a plan beyond the
   * loaded pages is not found — then the plans tab is shown with an explanation instead of a silent no-op.
   */
  private openPendingPlan(): void {
    const id = this.pendingPlanId;
    if (!id) {
      return;
    }
    this.pendingPlanId = null;
    const plan = this.plans().find((candidate) => candidate.id === id);
    if (plan) {
      this.openPlanDetail(plan);
      this.planIdInUrl = true;
    } else {
      this.clearPlanIdParam();
      this.activeTab.set('plans');
      this.actionError.set('План не найден');
    }
  }

  /** Plan detail: rule, upcoming occurrences and the execution history in a ±365-day window (API limit 731 days). */
  openPlanDetail(plan: PlannedTransaction): void {
    if (this.detailPlan()?.id !== plan.id) {
      // Another plan's occurrences must not show while this plan's ones load.
      this.detailOccurrences.set([]);
    }
    this.detailPlan.set(plan);
    this.linkError.set(null);
    this.loadFunds();
    this.loadPlanDetail();
  }

  /** R1b: active funds for the plan links (every page; a failure only leaves the fund list empty). */
  private loadFunds(): void {
    if (this.fundsLoaded) {
      return;
    }
    this.fundsLoaded = true;
    const page$ = (cursor?: string) => this.fundsService.list({ limit: 100, cursor });
    page$()
      .pipe(
        expand((page) => (page.pagination.hasMore && page.pagination.nextCursor ? page$(page.pagination.nextCursor) : EMPTY)),
        take(20),
        reduce((all, page) => [...all, ...page.data], [] as Fund[]),
      )
      .subscribe({
        next: (funds) => this.funds.set(funds),
        error: () => {
          this.fundsLoaded = false;
          this.funds.set([]);
        },
      });
  }

  /** R1b: saves/removes a link of the open plan; the detail, the plans and the calendar show the result. */
  private changeLink(request$: Observable<PlannedTransaction>, fallback: string, message: string): void {
    if (this.linkSubmitting()) {
      return;
    }
    this.linkSubmitting.set(true);
    this.linkError.set(null);
    request$.subscribe({
      next: (plan) => {
        this.linkSubmitting.set(false);
        if (this.detailPlan()?.id === plan.id) {
          this.detailPlan.set(plan);
        }
        this.plans.update((list) => list.map((item) => (item.id === plan.id ? plan : item)));
        this.successMessage.set(message);
        this.loadOccurrences();
        this.loadPlanDetail();
      },
      error: (error: unknown) => {
        this.linkSubmitting.set(false);
        this.linkError.set(extractErrorMessage(error, fallback));
      },
    });
  }

  saveLoanLink(plan: PlannedTransaction, request: PlannedLoanLinkRequest): void {
    this.changeLink(this.planningService.setLoanLink(plan.id, request), 'Не удалось сохранить связь с кредитом.', 'Связь с кредитом сохранена');
  }

  removeLoanLink(plan: PlannedTransaction): void {
    this.changeLink(this.planningService.removeLoanLink(plan.id), 'Не удалось убрать связь с кредитом.', 'Связь с кредитом убрана');
  }

  saveFundLink(plan: PlannedTransaction, fundId: string): void {
    this.changeLink(this.planningService.setFundLink(plan.id, { fundId }), 'Не удалось сохранить связь с целью.', 'Связь с целью сохранена');
  }

  removeFundLink(plan: PlannedTransaction): void {
    this.changeLink(this.planningService.removeFundLink(plan.id), 'Не удалось убрать связь с целью.', 'Связь с целью убрана');
  }

  closePlanDetail(): void {
    this.detailRequest?.unsubscribe();
    this.detailLoading.set(false);
    this.detailPlan.set(null);
    this.detailOccurrences.set([]);
    if (this.planIdInUrl) {
      this.planIdInUrl = false;
      this.clearPlanIdParam();
    }
  }

  /** Drops `?planId=` without a new history entry (as debts/loans/funds do with their link parameters). */
  private clearPlanIdParam(): void {
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { planId: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadPlanDetail(): void {
    const plan = this.detailPlan();
    if (!plan) {
      return;
    }
    const today = this.today();
    this.detailLoading.set(true);
    this.detailError.set(null);
    this.detailRequest?.unsubscribe();
    // A late response of a previously opened plan must not overwrite the detail shown now (also covered when
    // the detail was replaced without closePlanDetail, e.g. the «Наступления» action).
    const isCurrent = (): boolean => this.detailPlan()?.id === plan.id;
    this.detailRequest = this.planningService.listOccurrences({ from: addDays(today, -365), to: addDays(today, 365), plannedTransactionId: plan.id }).subscribe({
      next: (list) => {
        if (!isCurrent()) {
          return;
        }
        this.detailOccurrences.set([...list.data].sort((a, b) => a.effectiveDate.localeCompare(b.effectiveDate)));
        this.detailLoading.set(false);
      },
      error: (error: unknown) => {
        if (!isCurrent()) {
          return;
        }
        this.detailError.set(extractErrorMessage(error, 'Не удалось загрузить наступления плана.'));
        this.detailLoading.set(false);
      },
    });
  }

  /** Edit / finish / delete from the plan detail: the detail closes, the usual flow continues. */
  choosePlanDetailAction(action: Exclude<PlanAction, 'details'>, plan: PlannedTransaction): void {
    this.closePlanDetail();
    this.nextPlanAction = { action, plan };
    this.onPlanActionsClosed();
  }

  closeConfirm(): void {
    if (!this.isSubmitting()) {
      this.confirmState.set(null);
      this.submitError.set(null);
    }
  }

  confirm(): void {
    const state = this.confirmState();
    if (!state) {
      return;
    }
    const request$: Observable<PlannedTransaction | null> =
      state.action === 'finish' ? this.planningService.finish(state.plan.id) : this.planningService.delete(state.plan.id);
    this.submit(request$, state.action === 'finish' ? 'Не удалось завершить план.' : 'Не удалось удалить план.', (result) => {
      this.confirmState.set(null);
      if (state.action === 'finish') {
        this.successMessage.set('План завершён');
      } else {
        // DELETE answers 200 with the plan when it had executions — the plan was finished instead (ADR-0010 §8).
        this.successMessage.set(result ? 'У плана есть исполнения — он завершён, а не удалён' : 'План удалён');
      }
      this.loadPlans();
      this.loadOccurrences();
      this.reloadPlansLookup();
    });
  }

  // ---- slots `planning.calendar` and `planning.list` (ADR-0015 §4): view models and intents ----

  readonly calendarVm = computed<PlanningCalendarViewModel>(() => {
    const loading = this.occurrencesLoading();
    const error = this.occurrencesError();
    const status = loading && this.occurrences().length === 0 ? 'loading' : error ? 'error' : 'ready';
    const drag = this.drag();
    const selectedDate = this.selectedDate();
    const tabStop = this.tabStopDate();
    const today = this.today();
    const dayGroups = this.dayGroups();
    const overdueCount = this.overdueCount();
    const totals = this.periodTotals();
    const amounts = this.dayAmounts();
    return {
      view: this.view(),
      status,
      errorMessage: error,
      refreshing: loading && status !== 'loading',
      monthLabel: formatMonthLabel(this.month()),
      totals: totals
        ? [
            {
              currencyId: totals.income.currencyId,
              currencyCode: this.currencyCode(totals.income.currencyId),
              label: PLANNING_TERMS.remaining,
              scopeText: planningScopeText(this.planningState.scope(), this.planningState.walletIds(), this.wallets()),
              incomeText: this.signed('+', totals.income),
              expenseText: this.signed('−', totals.expense),
              subsetLabel: totals.subset ? this.filteredPlanLabel() : null,
              incomplete: totals.incomplete,
            },
          ]
        : [],
      totalsError: totals ? null : this.planningState.error(),
      overdueCount,
      overdueHint: this.overdueAmountsText(),
      loanPayments: this.planFilterId() ? null : { count: this.loanEventCount(), openCount: this.openLoanEventCount() },
      loansError: this.loansError(),
      overdueElsewhere: this.overdueElsewhere().map((entry) => ({ ...entry, label: formatMonthLabel(entry.month) })),
      weekdays: WEEKDAYS,
      weeks: this.weeks().map((week) =>
        week.map((day) => ({
          date: day.date,
          day: day.day,
          inMonth: day.inMonth,
          isToday: day.isToday,
          selected: selectedDate === day.date,
          tabStop: day.date === tabStop,
          dropTarget: drag?.targetDate === day.date,
          ariaLabel: this.dayLabel(day.date, day.events.length, amounts.get(day.date)),
          amounts: this.dayAmountsVm(amounts.get(day.date)),
          chips: day.events.slice(0, DAY_EVENT_LIMIT).map((event) => this.calendarChip(event, drag)),
          moreCount: Math.max(0, day.events.length - DAY_EVENT_LIMIT),
        })),
      ),
      selectedDay: selectedDate
        ? { date: selectedDate, title: describeDate(selectedDate), events: this.selectedDayEvents().map((event) => this.calendarEvent(event)) }
        : null,
      drag: drag
        ? {
            title: drag.title,
            x: drag.x,
            y: drag.y,
            targetText: drag.targetDate && drag.targetDate !== drag.occurrence.effectiveDate ? formatDateText(drag.targetDate) : null,
          }
        : null,
      dayGroups: dayGroups.map((group) => ({
        date: group.date,
        title: describeDate(group.date),
        isToday: group.date === today,
        events: group.events.map((event) => this.calendarEvent(event)),
      })),
      empty:
        dayGroups.length > 0
          ? null
          : this.planFilterId()
            ? { title: 'Нет наступлений плана в этом месяце', description: '' }
            : { title: 'В этом месяце ничего не запланировано', description: '' },
    };
  });

  readonly plansListVm = computed<PlanningListViewModel>(() => {
    const plans = this.visiblePlans();
    const error = this.plansError();
    const status = this.plansLoading() && plans.length === 0 ? 'loading' : error ? 'error' : plans.length === 0 && !this.plansHasMore() ? 'empty' : 'ready';
    return {
      status,
      errorMessage: error,
      empty:
        plans.length > 0
          ? null
          : this.planStatusFilter() || this.planKindFilter()
            ? { title: 'Ничего не найдено', description: '' }
            : { title: 'Плановых операций пока нет', description: '' },
      plans: plans.map((plan) => this.planRow(plan)),
      hasMore: this.plansHasMore(),
      loadingMore: this.plansLoading(),
    };
  });

  onCalendarAction(intent: PlanningCalendarIntent): void {
    switch (intent.type) {
      case 'select-day':
        this.onDayClick(intent.date);
        break;
      case 'grid-keydown': {
        const day = (intent.event.target as HTMLElement | null)?.closest?.<HTMLElement>('[data-date]');
        if (isContextMenuKey(intent.event) && day?.dataset['date']) {
          intent.event.preventDefault();
          this.openDayContextMenu(day.dataset['date'], contextMenuRequest(day));
          break;
        }
        this.onGridKeydown(intent.event);
        this.onDragKeydown(intent.event);
        break;
      }
      case 'day-context-menu':
        this.onDayContextMenu(intent.event, intent.date);
        break;
      case 'chip-pointer':
        if (intent.phase === 'down') {
          const event = this.calendarEventByKey(intent.eventKey);
          if (event) {
            this.onChipPointerDown(intent.event, event);
          }
        } else if (intent.phase === 'move') {
          this.onChipPointerMove(intent.event);
        } else if (intent.phase === 'up') {
          this.onChipPointerUp(intent.event);
        } else {
          this.onChipPointerCancel();
        }
        break;
      case 'chip-touch-move':
        this.onChipTouchMove(intent.event);
        break;
      case 'chip-context-menu': {
        const event = this.calendarEventByKey(intent.eventKey);
        if (event) {
          this.onChipContextMenu(intent.event, event);
        }
        break;
      }
      case 'occurrence-actions': {
        const event = this.calendarEventByKey(intent.eventKey);
        if (event?.kind === 'plan') {
          this.openOccurrenceActions(event.occurrence);
        }
        break;
      }
      case 'go-to-month':
        this.goToMonth(intent.month);
        break;
      case 'retry':
        this.loadOccurrences();
        break;
      case 'retry-loans':
        this.loadLoans();
        break;
      case 'retry-totals':
        this.planningState.refresh();
        break;
    }
  }

  onPlansListAction(intent: PlanningListIntent): void {
    if (intent.type === 'retry') {
      this.loadPlans();
      return;
    }
    if (intent.type === 'load-more') {
      this.loadMorePlans();
      return;
    }
    const plan = this.plans().find((candidate) => candidate.id === intent.planId);
    if (!plan) {
      return;
    }
    if (intent.type === 'details') {
      this.openPlanDetail(plan);
    } else {
      this.openPlanActions(plan);
    }
  }

  private calendarEventByKey(key: string): CalendarEvent | undefined {
    return this.events().find((event) => event.key === key);
  }

  private calendarChip(event: CalendarEvent, drag: OccurrenceDrag | null): PlanningCalendarChipViewModel {
    return {
      key: event.key,
      title: this.eventTitle(event),
      kind: event.kind === 'loan' ? 'loan' : event.occurrence.direction === 'Income' ? 'income' : 'expense',
      attention: this.eventIsAttention(event),
      done: event.kind === 'plan' ? event.occurrence.status === 'Executed' || event.occurrence.status === 'Skipped' : event.item.status === 'Paid',
      draggable: this.isDraggable(event),
      dragging: event.kind === 'plan' && drag?.occurrence === event.occurrence,
    };
  }

  private calendarEvent(event: CalendarEvent): PlanningCalendarEventViewModel {
    const notes: string[] = [];
    let subtitle = this.eventKindLabel(event);
    if (event.kind === 'plan') {
      const occurrence = event.occurrence;
      subtitle += ` · ${occurrence.walletId ? this.walletName(occurrence.walletId) : 'кошелёк не выбран'}`;
      if (occurrence.isMoved) {
        notes.push(`Перенесено с ${formatDateText(occurrence.occurrenceDate)}`);
      }
      if (occurrence.isAmountChanged) {
        notes.push('Сумма изменена для этого наступления');
      }
      if (occurrence.status === 'PartiallyExecuted') {
        notes.push(`Исполнено ${this.money(occurrence.executedAmount)}, ожидается ещё ${this.money(occurrence.expectedAmount)}`);
      }
    } else if (event.item.status === 'Partial') {
      notes.push(`Оплачено ${this.money(event.item.paidAmount)}, осталось ${this.money(event.item.outstandingAmount)}`);
    }
    const loanQuery = this.loanEventQuery(event);
    return {
      key: event.key,
      kind: event.kind,
      title: this.eventTitle(event),
      subtitle,
      notes,
      amountText: this.eventAmount(event),
      positive: event.kind === 'plan' && event.occurrence.direction === 'Income',
      statusLabel: this.eventStatusLabel(event),
      statusTone: this.eventStatusTone(event),
      actionsLabel:
        event.kind === 'plan'
          ? `Действия с наступлением: ${this.planTitle(event.occurrence)}, ${formatDateText(event.occurrence.effectiveDate)}`
          : null,
      loanLink:
        event.kind === 'loan'
          ? { label: loanQuery['action'] === 'pay' ? 'Внести платёж' : 'Открыть кредит', path: '/obligations/loans', query: loanQuery }
          : null,
      loanAmountLink: this.loanAmountLink(event),
    };
  }

  private planRow(plan: PlannedTransaction): PlanRowViewModel {
    const income = plan.direction === 'Income';
    const title = this.planTitle(plan);
    return {
      id: plan.id,
      title,
      subtitle: `${income ? 'Доход' : 'Расход'} · ${this.typeName(plan.operationTypeId)}`,
      amountText: `${income ? '+' : '−'}${this.money(plan.amount)}`,
      positive: income,
      recurrenceText: recurrenceLabel(plan.recurrence, plan.startDate),
      kindLabel: plan.recurrence ? 'Повторяющийся' : 'Разовый',
      once: !plan.recurrence,
      startText: formatDateText(plan.startDate),
      walletText: plan.walletId ? this.walletName(plan.walletId) : 'Не выбран',
      statusLabel: plan.status === 'Active' ? 'Активен' : 'Завершён',
      statusTone: plan.status === 'Active' ? 'accent' : 'neutral',
      actionsLabel: `Действия с планом: ${title}`,
    };
  }

  // ---- display helpers ----

  plan(id: string): PlannedTransaction | undefined {
    return this.allPlans().find((plan) => plan.id === id) ?? this.plans().find((plan) => plan.id === id);
  }

  /** A one-off plan has no following occurrences; an unknown plan keeps the option. */
  hasFollowingOccurrences(planId: string): boolean {
    const plan = this.plan(planId);
    return !plan || !!plan.recurrence;
  }

  isPlanActive(id: string): boolean {
    return this.plan(id)?.status !== 'Finished';
  }

  typeName(id: string): string {
    return this.typeOptions().find((option) => option.type.id === id)?.type.name ?? '—';
  }

  planTitle(plan: { description?: string | null; operationTypeId: string }): string {
    return plan.description?.trim() || this.typeName(plan.operationTypeId);
  }

  planOptionLabel(plan: PlannedTransaction): string {
    return `${this.planTitle(plan)} · ${this.money(plan.amount)}`;
  }

  currencyCode(id: string): string {
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  walletName(id: string | null | undefined): string {
    if (!id) {
      return '—';
    }
    return this.wallets().find((wallet) => wallet.id === id)?.name ?? 'Кошелёк недоступен';
  }

  money(value: Money): string {
    return formatMoney(value, value.currencyCode ?? this.currencyCode(value.currencyId));
  }

  /** A signed sum of the summary; zero has no sign («0 EUR», not «−0 EUR»: a month of executed loan items only, #121). */
  private signed(sign: '+' | '−', value: Money): string {
    return isZeroAmount(value.amount) ? this.money(value) : `${sign}${this.money(value)}`;
  }

  signedMoney(occurrence: PlannedOccurrence, value: Money): string {
    return `${occurrence.direction === 'Income' ? '+' : '−'}${this.money(value)}`;
  }

  // ---- calendar display helpers ----

  eventTitle(event: CalendarEvent): string {
    return event.kind === 'plan' ? this.planTitle(event.occurrence) : `Кредит «${event.loan.name}»`;
  }

  eventKindLabel(event: CalendarEvent): string {
    if (event.kind === 'loan') {
      return 'Платёж по кредиту';
    }
    return `${event.occurrence.direction === 'Income' ? 'Доход' : 'Расход'} · ${this.typeName(event.occurrence.operationTypeId)}`;
  }

  eventAmount(event: CalendarEvent): string {
    return event.kind === 'plan' ? this.signedMoney(event.occurrence, event.occurrence.plannedAmount) : `−${this.money(event.item.amount)}`;
  }

  eventStatusLabel(event: CalendarEvent): string {
    return event.kind === 'plan' ? this.statusLabels[this.displayStatus(event.occurrence)] : loanItemStatusLabel(event.item);
  }

  eventStatusTone(event: CalendarEvent) {
    return event.kind === 'plan' ? this.statusTones[this.displayStatus(event.occurrence)] : this.loanStatusTones[event.item.status];
  }

  eventIsAttention(event: CalendarEvent): boolean {
    return event.kind === 'plan' ? event.occurrence.isOverdue : event.item.status === 'Overdue';
  }

  /** Loan payment link: the loan's own form (03 §3.3 «Кредитный платёж открывает форму кредита»). */
  loanEventQuery(event: CalendarEvent): Record<string, string> {
    if (event.kind !== 'loan') {
      return {};
    }
    return event.loan.status === 'Active' && isLoanItemOpen(event.item) ? { loanId: event.loan.id, action: 'pay' } : { loanId: event.loan.id };
  }

  /** «Изменить сумму платежа» of the event's exact item (by position); the server decides availability (canChangeAmount). */
  loanAmountLink(event: CalendarEvent): PlanningCalendarEventViewModel['loanAmountLink'] {
    if (event.kind !== 'loan' || !event.item.canChangeAmount) {
      return null;
    }
    return {
      label: 'Изменить сумму платежа',
      path: '/obligations/loans',
      query: { loanId: event.loan.id, action: 'change-amount', position: String(event.item.position) },
    };
  }

  dayLabel(date: string, count: number, amounts?: CalendarAmounts): string {
    const sums = this.dayAmountsVm(amounts);
    const parts = [sums?.incomeText, sums?.expenseText].filter((text): text is string => !!text);
    const sumsText = parts.length > 0 ? `, ожидается ${parts.join(' ')}${sums?.incomplete ? ' (неполно)' : ''}` : '';
    return `${describeDate(date)}${count > 0 ? `, событий: ${count}` : ', событий нет'}${sumsText}`;
  }

  /** Signed sums of a day cell (formatting only). */
  private dayAmountsVm(amounts: CalendarAmounts | undefined): PlanningCalendarDayAmountsViewModel | null {
    if (!amounts) {
      return null;
    }
    return {
      incomeText: amounts.income ? this.signed('+', amounts.income) : null,
      expenseText: amounts.expense ? this.signed('−', amounts.expense) : null,
      incomplete: amounts.incomplete,
    };
  }

  /** Overdue sums of the month from the read model (`schedule.overdue*`), signed; '' without them or with a plan filter. */
  private overdueAmountsText(): string {
    const plan = this.planningState.plan();
    if (!plan || this.planFilterId()) {
      return '';
    }
    const { overdueIncome, overdueExpense } = plan.totals.schedule;
    return [
      isZeroAmount(overdueIncome.amount) ? null : `+${this.money(overdueIncome)}`,
      isZeroAmount(overdueExpense.amount) ? null : `−${this.money(overdueExpense)}`,
    ]
      .filter(Boolean)
      .join(' · ');
  }

  /** «План «Аренда»» — the subset label of the totals while the calendar is filtered by one plan. */
  private filteredPlanLabel(): string {
    const plan = this.plan(this.planFilterId());
    return plan ? `План «${this.planTitle(plan)}»` : 'Один план';
  }

  private reloadAfterOccurrenceChange(): void {
    this.loadOccurrences();
    if (this.detailPlan()) {
      this.loadPlanDetail();
    }
  }

  /**
   * A change of this and following amounts changes the plan itself (its amount changes, or its base amount from
   * the first occurrence): cached plans must not keep the old values, or the plan form would write them back.
   */
  private reloadPlansAfterAmountChange(planId: string): void {
    this.loadPlans();
    this.reloadPlansLookup();
    if (this.detailPlan()?.id === planId) {
      this.planningService.get(planId).subscribe({
        next: (plan) => {
          if (this.detailPlan()?.id === plan.id) {
            this.detailPlan.set(plan);
          }
        },
        error: () => undefined,
      });
    }
  }

  private reloadPlansLookup(): void {
    this.planningService.list({ limit: 100 }).subscribe({ next: (page) => this.allPlans.set(page.data), error: () => undefined });
  }

  private submit<T>(request$: Observable<T>, fallback: string, onSuccess: (result: T) => void): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    request$.subscribe({
      next: (result) => {
        this.isSubmitting.set(false);
        onSuccess(result);
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, fallback));
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.loadOccurrences();
        }
      },
    });
  }
}

const DRAG_THRESHOLD_PX = 6;
const TOUCH_DRAG_DELAY_MS = 400;

/** A pointer that went down on a draggable chip but has not started dragging yet. */
interface PendingDrag {
  occurrence: PlannedOccurrence;
  title: string;
  pointerId: number;
  startX: number;
  startY: number;
  element: HTMLElement;
  timer: ReturnType<typeof setTimeout> | null;
}

/** An occurrence being dragged over the month grid. */
export interface OccurrenceDrag {
  occurrence: PlannedOccurrence;
  title: string;
  pointerId: number;
  x: number;
  y: number;
  /** The day under the pointer; null outside the grid. */
  targetDate: string | null;
}

function prefersList(): boolean {
  try {
    return typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia(NARROW_QUERY).matches;
  } catch {
    return false;
  }
}

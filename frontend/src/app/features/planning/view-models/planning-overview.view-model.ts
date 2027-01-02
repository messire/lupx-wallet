import {
  FinancialPlan,
  FinancialPlanExclusionSourceType,
  FinancialPlanMetric,
  FinancialPlanPlannedReserveStatus,
  FinancialPlanScopeKind,
} from '../../../data-access/reporting/financial-plan.models';
import { Money, formatAmount, isZeroAmount } from '@shared/money/money';
import { addDays, formatDateText } from '@shared/ui/date-input/calendar-date';
import { IssueListItem } from '@shared/ui/issue-list/issue-list.component';
import { NO_PLAN_ISSUE_STATE, PlanIssue, PlanIssueNames, PlanIssueState, PlanIssueTarget, buildPlanIssues, valueNote } from './plan-issues.view-model';

/**
 * Slot `planning.overview` — «Планирование → Обзор» (`/planning`, ADR-0017 §5, §11, §13, §14, UC-34): the period
 * panel (month / horizon, calculation currency, wallet scope), first-level cards, the real problems of the calculation
 * with their actions (#142, ADR-0031: no «Неполно» banner, no nameless card badges), the daily chart of the cash trajectory and drill-down links to the matrix, the calendar, plans, loans and funds.
 * Owner: pages/overview-page/PlanningOverviewComponent (PlanningStateService: URL query, request, reload after writes;
 * lookups of currencies and wallets). Default renderer: components/planning-overview/PlanningOverviewViewComponent.
 *
 * Every amount is a server value of the read model (GET /reporting/financial-plan) formatted for display: the client
 * never adds, subtracts or compares money (ADR-0011 п. 9, ADR-0005). First-level values are in the calculation
 * currency; an item's own currency appears only in the details (planned reserves, exclusions). A theme renderer
 * changes the composition, never the definitions: «Запланировано» is `active*` (executed and loan payments included),
 * expected expenses keep their separate «по бюджетам» line, a missing value is «недоступно», never 0.
 *
 * This file is a contract importable by themes: types plus the pure builder used by the owner.
 */

/** A route with query params, for `[routerLink]` + `[queryParams]`. */
export interface PlanningOverviewLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string | readonly string[]>>;
}

/** A labelled value of a card: an amount, a date or a short status text. */
export interface PlanningOverviewLine {
  readonly key: string;
  readonly label: string;
  readonly text: string;
  /** Below zero / a shortfall / a cash gap — the tone adds to the sign and the label, never replaces them. */
  readonly negative: boolean;
  readonly link: PlanningOverviewLink | null;
}

export type PlanningOverviewCardId = 'planned' | 'end' | 'execution' | 'now' | 'expected' | 'actual' | 'reserves' | 'gap';

/**
 * What is known about a value of a card, said at the card (#142): `warning` — an amount left out with its reason
 * («Свободно: не учтено 350 EUR — нет курса EUR → USD»), `info` — a regular limit of the model («история резервов не хранится»).
 */
export interface PlanningOverviewNote {
  readonly key: string;
  readonly text: string;
  readonly tone: 'info' | 'warning';
}

export interface PlanningOverviewCard {
  readonly id: PlanningOverviewCardId;
  readonly title: string;
  /** Named reasons of the card's values; empty — every value is complete. */
  readonly notes: readonly PlanningOverviewNote[];
  /** First-level values (calculation currency). */
  readonly values: readonly PlanningOverviewLine[];
  /** Details: parts of the values, original currencies, items. */
  readonly details: readonly PlanningOverviewLine[];
  readonly link: { readonly label: string; readonly target: PlanningOverviewLink } | null;
}

/** The four headline values of the summary (#164), in this order. */
export type PlanningOverviewSummaryId = 'free-now' | 'net-flow' | 'free-end' | 'min-free';

/**
 * A headline value of the summary (#164): a server amount as it is (never derived from the other values — the end of
 * the period is `balances.freeEnd`, not «free now + net flow»). `value` — an amount (zero included, shown «0 USD»);
 * `unavailable` — no value («недоступно», never 0). An incomplete value keeps its amount and carries the named
 * reason in `note` (#142: no «неполно» badge).
 */
export interface PlanningOverviewSummaryMetric {
  readonly id: PlanningOverviewSummaryId;
  readonly label: string;
  /** The date or the period of the value, from the read model («06.12.2026», «01.12.2026 — 31.12.2026»); null — none. */
  readonly dateText: string | null;
  readonly text: string;
  readonly state: 'value' | 'unavailable';
  readonly negative: boolean;
  /** What is known about the value: an amount left out with its reason, a limit of the model. */
  readonly note: PlanningOverviewNote | null;
}

/**
 * A risk of the period shown with the summary, also while «Расчёт и исполнение» is collapsed (#164): the cash gap with
 * the first negative date and the minimum of cash, free funds going below zero, the shortfall of the fund top-ups.
 * Always a label and a text: the tone only adds to them.
 */
export interface PlanningOverviewAlert {
  readonly key: 'cash-gap' | 'free-negative' | 'reserve-shortfall';
  readonly label: string;
  readonly text: string;
  readonly link: PlanningOverviewLink | null;
}

export interface PlanningOverviewSummary {
  readonly metrics: readonly PlanningOverviewSummaryMetric[];
  readonly alerts: readonly PlanningOverviewAlert[];
  /** «Расчёт и исполнение». */
  readonly detailsTitle: string;
}

/** Title of the disclosure row with the eight groups of the calculation (#164). */
export const PLANNING_DETAILS_TITLE = 'Расчёт и исполнение';

export interface PlanningOverviewOption<T> {
  readonly value: T;
  readonly label: string;
  readonly selected: boolean;
}

/** `month` — the month alone; 3/6/12 — that many months from it (URL param `period`, not the matrix horizon). */
export type PlanningOverviewPeriod = 'month' | 3 | 6 | 12;

export interface PlanningOverviewPanel {
  /** `yyyy-MM`. */
  readonly month: string;
  readonly isCurrentMonth: boolean;
  readonly periods: readonly PlanningOverviewOption<PlanningOverviewPeriod>[];
  /** «01.12.2026 — 31.12.2026». */
  readonly periodText: string;
  /** Selected currency id; null — the server default (display currency of the primary wallet). */
  readonly currencyId: string | null;
  readonly currencies: readonly PlanningOverviewOption<string>[];
  /** Calculation currency of the shown plan (code), '' before the first answer. */
  readonly currencyCode: string;
  readonly scopes: readonly PlanningOverviewOption<FinancialPlanScopeKind>[];
  /** Explicit label of the scope: «Кошельки «в общей сумме»», «Все кошельки», «Кошельки: A, B». */
  readonly scopeText: string;
  /** Active wallets for `scope = Wallets`. */
  readonly wallets: readonly PlanningOverviewOption<string>[];
  /** «Курсы на 06.12.2026», null before the first answer. */
  readonly ratesText: string | null;
}

export interface PlanningOverviewChartDay {
  readonly date: string;
  /** Server strings — plot coordinates only, never summed or compared for display. */
  readonly cash: string;
  readonly free: string;
  readonly cashNegative: boolean;
}

/** Daily cash trajectory (forecast.days): starts at its first server day — no invented history before it. */
export interface PlanningOverviewChart {
  readonly from: string;
  readonly to: string;
  readonly startDate: string;
  readonly days: readonly PlanningOverviewChartDay[];
  /** Server days with `isCashNegative`, `to` inclusive (a balance holds until the next server day). */
  readonly negativePeriods: readonly { readonly from: string; readonly to: string }[];
  readonly minDate: string | null;
  readonly firstNegativeDate: string | null;
  readonly currencyCode: string;
  /** Text labels of the extremes (server strings, formatted). */
  readonly minText: string | null;
  readonly startText: string;
  readonly endText: string | null;
  readonly summary: string;
}

/** Text alternative of the chart: a row per server day. */
export interface PlanningOverviewDayRow {
  readonly date: string;
  readonly dateText: string;
  readonly inflowText: string;
  readonly outflowText: string;
  readonly budgetText: string;
  readonly reserveText: string;
  readonly cashText: string;
  readonly freeText: string;
  readonly negative: boolean;
}

export type PlanningOverviewStatus = 'loading' | 'error' | 'ready';

export interface PlanningOverviewViewModel {
  readonly panel: PlanningOverviewPanel;
  readonly status: PlanningOverviewStatus;
  readonly error: string | null;
  /** A reload with the last plan shown. */
  readonly stale: boolean;
  /** True when the period has no planned items, no facts and no forecast movements. */
  readonly empty: boolean;
  /** Four headline values and the risks of the period (#164); null before the first answer. */
  readonly summary: PlanningOverviewSummary | null;
  /**
   * «Расчёт и исполнение» is expanded (#164): the eight `cards` are shown. Collapsed by default; kept by the owner, so a
   * theme change (another renderer) keeps it, and toggling never reloads the read model.
   */
  readonly detailsOpen: boolean;
  readonly cards: readonly PlanningOverviewCard[];
  readonly chart: PlanningOverviewChart | null;
  readonly days: readonly PlanningOverviewDayRow[];
  /**
   * Real problems only (#142): a missing rate with every amount left out, a loan without a schedule… — each once, with the
   * values it affects and its actions. Empty when nothing needs the user: regular limits of the model are card notes.
   */
  readonly issues: readonly PlanIssue[];
  readonly links: {
    readonly matrix: PlanningOverviewLink;
    readonly calendar: PlanningOverviewLink;
    readonly wallets: PlanningOverviewLink;
  };
}

export type PlanningOverviewIntent =
  | { readonly type: 'month'; readonly month: string }
  | { readonly type: 'shift-month'; readonly delta: number }
  | { readonly type: 'current-month' }
  | { readonly type: 'period'; readonly period: PlanningOverviewPeriod }
  | { readonly type: 'currency'; readonly currencyId: string | null }
  | { readonly type: 'scope'; readonly scope: FinancialPlanScopeKind; readonly walletIds: readonly string[] }
  | { readonly type: 'retry' }
  /** «Расчёт и исполнение» expanded / collapsed (#164): local to the owner, no request. */
  | { readonly type: 'details'; readonly open: boolean }
  /** A command of an issue (`PLAN_ISSUE_ACTIONS`): «Обновить курсы», «Указать вручную». */
  | { readonly type: 'issue'; readonly issueKey: string; readonly actionId: string };

// ------------------------------------------------------------------------------------------------ labels

/**
 * Glossary of short labels of «Планирование» (ADR-0017 §11): the Обзор, the matrix, the calendar and the dashboard use
 * these words for the same read model values, and different values never share a word.
 */
export const PLANNING_TERMS = {
  /** `schedule.active*`. */
  planned: 'Запланировано',
  /** `schedule.executed*`. */
  executed: 'Исполнено',
  /** `schedule.remaining*` — the rest of the schedule to execute (also the calendar totals). */
  remaining: 'Осталось',
  /** `schedule.overdue*`. */
  overdue: 'Просрочено',
  /** `schedule.netPlannedFlow`. */
  netPlannedFlow: 'Чистый плановый поток',
  /** `actual.*`. */
  actual: 'Факт',
  /** `forecast.expected*` = факт + прогноз + бюджеты: уже полученное и ещё ожидаемое вместе, поэтому «Итого», а не «Ожидается». */
  expected: 'Итого',
  /** `forecast.*` without the fact. */
  forecast: 'Прогноз',
  /** `forecast.budgetExpense`. */
  budgets: 'По бюджетам',
  cash: 'Деньги',
  free: 'Свободно',
  reserved: 'Зарезервировано',
  cashStart: 'Деньги на начало',
  cashEnd: 'Деньги на конец',
  reservedStart: 'Зарезервировано на начало',
  reservedEnd: 'Зарезервировано на конец',
  freeStart: 'Свободно на начало',
  freeEnd: 'Свободно на конец',
  minCash: 'Минимум денег',
  minFree: 'Минимум свободных',
  /** Contributions of plan items to funds (#139: the only planned fund top-ups) — one name everywhere. */
  fundTopUps: 'Пополнения фондов',
  fundTopUp: 'Взнос статьи плана',
  toReserve: 'Будет отложено',
  shortfall: 'Дефицит',
  /** Coverage `Partial`. */
  incomplete: 'неполно',
  unavailable: 'недоступно',
} as const;

/** `3 мес.` — one format of a number of months everywhere. */
export function monthsLabel(count: number): string {
  return `${count} мес.`;
}

export const PLANNING_OVERVIEW_PERIODS: readonly { value: PlanningOverviewPeriod; label: string }[] = [
  { value: 'month', label: 'Месяц' },
  { value: 3, label: monthsLabel(3) },
  { value: 6, label: monthsLabel(6) },
  { value: 12, label: monthsLabel(12) },
];

/** Order of the selector: the UI default first. `SpendableIncluded` — the same label as the saved plans. */
export const PLANNING_SCOPE_LABELS: Readonly<Record<FinancialPlanScopeKind, string>> = {
  SpendableIncluded: 'Доступные счета',
  IncludedInTotal: 'В общей сумме',
  AllWallets: 'Все кошельки',
  Wallets: 'Выбранные',
};

export const PLANNING_METRIC_LABELS: Readonly<Record<FinancialPlanMetric, string>> = {
  Schedule: 'Расписание',
  Actual: 'Факт',
  ActualHistorical: 'Факт по курсам дат операций',
  Forecast: 'Прогноз',
  CashBalance: 'Деньги',
  ReservedBalance: 'Резерв',
  FreeBalance: 'Свободно',
  Reconciliation: 'Сверка',
  Budgets: 'Бюджеты',
};

export const PLANNING_EXCLUSION_LABELS: Readonly<Record<FinancialPlanExclusionSourceType, string>> = {
  Account: 'Счёт',
  PlannedOccurrence: 'Плановая операция',
  LoanScheduleItem: 'Платёж по кредиту',
  LoanUnscheduled: 'Кредит без графика',
  Operation: 'Операция',
  FundAllocation: 'Резерв фонда',
  BudgetPlannedExpense: 'План в бюджете',
  BudgetEstimate: 'Оценка бюджета',
  FundReservePlan: PLANNING_TERMS.fundTopUp,
};

export const PLANNED_RESERVE_STATUS_LABELS: Readonly<Record<FinancialPlanPlannedReserveStatus, string>> = {
  Estimated: 'оценка',
};

const UNAVAILABLE = PLANNING_TERMS.unavailable;

// ------------------------------------------------------------------------------------------------ formatting

/** Resolves a currency id to its code ('' when unknown). */
export type CurrencyCodeOf = (currencyId: string) => string;

/** Negative by the sign of the server string (no arithmetic). */
export function isNegativeText(amount: string): boolean {
  const trimmed = amount.trim();
  return trimmed.startsWith('-') && !isZeroAmount(trimmed);
}

/** `1 200 USD`; a negative amount keeps its minus. */
export function formatPlanMoney(money: Money, codeOf: CurrencyCodeOf): string {
  const code = money.currencyCode || codeOf(money.currencyId);
  const text = formatAmount(money.amount, code || null);
  return code ? `${text} ${code}` : text;
}

/** A signed flow: `+2 185 USD` / `-615 USD` / `0 USD`. */
export function formatSignedMoney(money: Money, codeOf: CurrencyCodeOf): string {
  const text = formatPlanMoney(money, codeOf);
  return isZeroAmount(money.amount) || isNegativeText(money.amount) ? text : `+${text}`;
}

/**
 * Negative server days grouped into periods: a run of `isCashNegative` days lasts until the day before the next
 * non-negative server day (the balance holds until then), the last run — until `to`. Dates only, no amounts.
 */
export function negativePeriodsOf(
  days: readonly { date: string; isCashNegative: boolean }[],
  to: string,
): { from: string; to: string }[] {
  const periods: { from: string; to: string }[] = [];
  let start: string | null = null;
  for (const day of days) {
    if (day.isCashNegative && start === null) {
      start = day.date;
    } else if (!day.isCashNegative && start !== null) {
      periods.push({ from: start, to: addDays(day.date, -1) });
      start = null;
    }
  }
  if (start !== null) {
    periods.push({ from: start, to });
  }
  return periods;
}

// ------------------------------------------------------------------------------------------------ builder

export interface PlanningOverviewSource {
  readonly plan: FinancialPlan | null;
  readonly loading: boolean;
  readonly error: string | null;
  readonly month: string;
  readonly currentMonth: string;
  readonly period: PlanningOverviewPeriod;
  /** Selected in the URL (null — server default). */
  readonly currencyId: string | null;
  readonly scope: FinancialPlanScopeKind;
  readonly walletIds: readonly string[];
  readonly currencies: readonly { id: string; code: string }[];
  readonly wallets: readonly { id: string; name: string }[];
  /** Shared query params of the «Планирование» tabs (only non-default ones) — carried by drill-down links. */
  readonly sharedQuery: Readonly<Record<string, string | readonly string[]>>;
  /** Names of planned transactions for the issues (the read model has none); absent — «Плановая операция». */
  readonly plannedTransactions?: readonly { id: string; name: string }[];
  /** State of the issue commands (running, the outcome of the last attempt). */
  readonly issueState?: PlanIssueState;
  /** «Расчёт и исполнение» expanded (#164); absent — collapsed. */
  readonly detailsOpen?: boolean;
}

/** Builds the view model of slot `planning.overview` from the read model; formatting only. */
export function buildPlanningOverviewViewModel(source: PlanningOverviewSource): PlanningOverviewViewModel {
  const codes = new Map(source.currencies.map((currency) => [currency.id, currency.code]));
  const codeOf: CurrencyCodeOf = (id) => codes.get(id) ?? '';
  const plan = source.plan;
  const shared = source.sharedQuery;
  const links = {
    matrix: { path: '/planning/plan', query: shared },
    calendar: { path: '/planning/calendar', query: shared },
    wallets: { path: '/wallets', query: {} },
  };

  let status: PlanningOverviewStatus = 'loading';
  if (source.error) {
    status = 'error';
  } else if (plan) {
    status = 'ready';
  }
  const ready = status === 'ready' && plan !== null;

  return {
    panel: buildPanel(source, codeOf),
    status,
    error: source.error,
    stale: ready && source.loading,
    empty: ready ? isEmptyPlan(plan) : false,
    summary: ready ? buildSummary(plan, codeOf, links, issueNames(plan, source, codeOf)) : null,
    detailsOpen: source.detailsOpen ?? false,
    cards: ready ? buildCards(plan, codeOf, links, issueNames(plan, source, codeOf)) : [],
    chart: ready ? buildChart(plan, codeOf) : null,
    days: ready ? buildDayRows(plan, codeOf) : [],
    issues: ready ? buildIssues(plan, source, codeOf) : [],
    links,
  };
}

/** Explicit label of the wallet scope, the same on every tab: «Кошельки «в общей сумме»», «Все кошельки», «Кошельки: A, B». */
export function planningScopeText(
  scope: FinancialPlanScopeKind,
  walletIds: readonly string[],
  wallets: readonly { id: string; name: string }[],
): string {
  if (scope === 'SpendableIncluded') {
    return PLANNING_SCOPE_LABELS.SpendableIncluded;
  }
  if (scope === 'AllWallets') {
    return 'Все кошельки';
  }
  if (scope === 'Wallets') {
    const names = new Map(wallets.map((wallet) => [wallet.id, wallet.name]));
    return `Кошельки: ${walletIds.map((id) => names.get(id) ?? 'кошелёк').join(', ')}`;
  }
  return 'Кошельки «в общей сумме»';
}

function buildPanel(source: PlanningOverviewSource, codeOf: CurrencyCodeOf): PlanningOverviewPanel {
  const plan = source.plan;
  const selectedCurrency = source.currencyId ?? plan?.currencyId ?? null;
  const scopeText = planningScopeText(source.scope, source.walletIds, source.wallets);
  return {
    month: source.month,
    isCurrentMonth: source.month === source.currentMonth,
    periods: PLANNING_OVERVIEW_PERIODS.map((option) => ({ ...option, selected: option.value === source.period })),
    periodText: plan ? `${formatDateText(plan.from)} — ${formatDateText(plan.to)}` : '',
    currencyId: source.currencyId,
    currencies: source.currencies.map((currency) => ({ value: currency.id, label: currency.code, selected: currency.id === selectedCurrency })),
    currencyCode: plan ? codeOf(plan.currencyId) : '',
    scopes: (Object.keys(PLANNING_SCOPE_LABELS) as FinancialPlanScopeKind[]).map((scope) => ({
      value: scope,
      label: PLANNING_SCOPE_LABELS[scope],
      selected: scope === source.scope,
    })),
    scopeText,
    wallets: source.wallets.map((wallet) => ({ value: wallet.id, label: wallet.name, selected: source.walletIds.includes(wallet.id) })),
    ratesText: plan ? `Курсы на ${formatDateText(plan.latestRatesAsOfDate)}` : null,
  };
}

function isEmptyPlan(plan: FinancialPlan): boolean {
  return (
    plan.scheduled.items.length === 0 &&
    plan.actual.items.length === 0 &&
    plan.forecast.movements.length === 0 &&
    plan.reserves.plannedReserves.length === 0 &&
    plan.scheduled.undatedLoanObligations.length === 0 &&
    isZeroAmount(plan.totals.forecast.budgetExpense.amount)
  );
}

function line(key: string, label: string, text: string, negative = false, link: PlanningOverviewLink | null = null): PlanningOverviewLine {
  return { key, label, text, negative, link };
}

function buildCards(
  plan: FinancialPlan,
  codeOf: CurrencyCodeOf,
  links: { matrix: PlanningOverviewLink; calendar: PlanningOverviewLink },
  names: PlanIssueNames,
): PlanningOverviewCard[] {
  const { schedule, actual, forecast, balances } = plan.totals;
  const money = (value: Money) => formatPlanMoney(value, codeOf);
  const amount = (key: string, label: string, value: Money) => line(key, label, money(value), isNegativeText(value.amount));
  const nullable = (key: string, label: string, value: Money | null) =>
    value ? amount(key, label, value) : line(key, label, UNAVAILABLE);
  const ifNonZero = (key: string, label: string, value: Money) => (isZeroAmount(value.amount) ? [] : [amount(key, label, value)]);
  const targets = planTargets(plan);
  // One note per reason: the values of the card that share it are named together («Деньги, Свободно: …»).
  const notesOf = (metrics: FinancialPlanMetric[]): PlanningOverviewNote[] => {
    const byText = new Map<string, { labels: string[]; tone: 'info' | 'warning' }>();
    for (const metric of metrics) {
      const note = valueNote(targets.find((target) => target.metric === metric), plan.exclusions, names, plan.currencyId);
      if (note) {
        const entry = byText.get(note.text) ?? { labels: [], tone: note.tone };
        entry.labels.push(PLANNING_METRIC_LABELS[metric]);
        byText.set(note.text, entry);
      }
    }
    return [...byText].map(([text, entry], index) => ({
      key: `note-${index}`,
      text: metrics.length > 1 ? `${entry.labels.join(', ')}: ${text}` : text,
      tone: entry.tone,
    }));
  };
  const card = (
    id: PlanningOverviewCardId,
    title: string,
    metrics: FinancialPlanMetric[],
    values: PlanningOverviewLine[],
    details: PlanningOverviewLine[],
    link: PlanningOverviewCard['link'] = null,
  ): PlanningOverviewCard => {
    return { id, title, notes: notesOf(metrics), values, details, link };
  };
  const asOf = formatDateText(plan.asOf);
  const to = formatDateText(plan.to);

  const fullSchedule = !isZeroAmount(schedule.cancelledIncome.amount) || !isZeroAmount(schedule.cancelledExpense.amount);
  // Order (UX-05): the forecast end balance right after «Запланировано», so a phone shows both on the first screen.
  const cards: PlanningOverviewCard[] = [
    card(
      'planned',
      PLANNING_TERMS.planned,
      ['Schedule'],
      [
        amount('active-income', 'Доходы', schedule.activeIncome),
        amount('active-expense', 'Расходы', schedule.activeExpense),
        line('net-flow', PLANNING_TERMS.netPlannedFlow, formatSignedMoney(schedule.netPlannedFlow, codeOf), isNegativeText(schedule.netPlannedFlow.amount)),
      ],
      [
        ...(fullSchedule
          ? [amount('assigned-income', 'Полное расписание доходов', schedule.assignedIncome), amount('assigned-expense', 'Полное расписание расходов', schedule.assignedExpense)]
          : []),
        ...ifNonZero('cancelled-income', 'Отменено доходов', schedule.cancelledIncome),
        ...ifNonZero('cancelled-expense', 'Отменено расходов', schedule.cancelledExpense),
        ...ifNonZero('loan-over-limit', 'Сверх суммы кредита', schedule.loanOverLimit),
      ],
      // No card link: «Финансовый план» and «Календарь» are the section tabs and the links of «Деньги по дням» (UX-05:
      // a phone shows the end of the period on the first screen).
    ),
    card(
      'end',
      `На конец периода · ${to}`,
      ['CashBalance', 'FreeBalance'],
      [nullable('cash-end', PLANNING_TERMS.cash, balances.cashEnd), nullable('free-end', PLANNING_TERMS.free, balances.freeEnd)],
      [
        nullable('reserved-end', PLANNING_TERMS.reserved, balances.reservedEnd),
        ...(plan.reserves.reserveNotReleasedAssumption ? [line('free-assumption', PLANNING_TERMS.free, 'без высвобождения резерва')] : []),
        ...plan.reserves.uncertainReleases.map((release) =>
          line(
            `release-${release.loanId}-${release.position}`,
            `Возможно высвобождение · ${formatDateText(release.projectionDate)}`,
            `до ${money(release.potentialRelease)}`,
            false,
            { path: '/obligations/loans', query: { loanId: release.loanId } },
          ),
        ),
      ],
    ),
    card(
      'execution',
      `${PLANNING_TERMS.executed} и ${PLANNING_TERMS.remaining.toLowerCase()}`,
      ['Schedule'],
      [
        amount('executed-income', `${PLANNING_TERMS.executed} доходов`, schedule.executedIncome),
        amount('remaining-income', `${PLANNING_TERMS.remaining} доходов`, schedule.remainingIncome),
        amount('executed-expense', `${PLANNING_TERMS.executed} расходов`, schedule.executedExpense),
        amount('remaining-expense', `${PLANNING_TERMS.remaining} расходов`, schedule.remainingExpense),
      ],
      [
        ...ifNonZero('overdue-income', `${PLANNING_TERMS.overdue} доходов`, schedule.overdueIncome),
        ...ifNonZero('overdue-expense', `${PLANNING_TERMS.overdue} расходов`, schedule.overdueExpense),
        ...ifNonZero('overpaid-income', 'Переплата доходов', schedule.overpaidIncome),
        ...ifNonZero('overpaid-expense', 'Переплата расходов', schedule.overpaidExpense),
      ],
    ),
    card(
      'now',
      `Сейчас · ${asOf}`,
      [], // the position on asOf; period coverage does not describe it
      [amount('cash-now', PLANNING_TERMS.cash, plan.position.cash), amount('free-now', PLANNING_TERMS.free, plan.position.free)],
      [amount('reserved-now', PLANNING_TERMS.reserved, plan.position.reserved)],
    ),
    card(
      'expected',
      `${PLANNING_TERMS.expected} за период`,
      ['Actual', 'Forecast', 'Budgets'],
      [amount('expected-income', 'Доходы', forecast.expectedIncome), amount('expected-expense', 'Расходы', forecast.expectedExpense)],
      [
        amount('expected-income-actual', `Доходы: ${PLANNING_TERMS.actual.toLowerCase()}`, actual.income),
        amount('expected-income-forecast', `Доходы: ${PLANNING_TERMS.forecast.toLowerCase()}`, forecast.income),
        amount('expected-expense-actual', `Расходы: ${PLANNING_TERMS.actual.toLowerCase()}`, actual.expense),
        amount('expected-expense-forecast', `Расходы: ${PLANNING_TERMS.forecast.toLowerCase()}`, forecast.expense),
        amount('expected-expense-budgets', `Расходы: ${PLANNING_TERMS.budgets.toLowerCase()}`, forecast.budgetExpense),
        ...ifNonZero('carried-overdue-expense', `В т. ч. ${PLANNING_TERMS.overdue.toLowerCase()} расходов`, forecast.carriedOverdueExpense),
        ...ifNonZero('carried-overdue-income', `В т. ч. ${PLANNING_TERMS.overdue.toLowerCase()} доходов`, forecast.carriedOverdueIncome),
      ],
    ),
    card(
      'actual',
      `${PLANNING_TERMS.actual} периода`,
      ['Actual'],
      [amount('actual-income', 'Доходы', actual.income), amount('actual-expense', 'Расходы', actual.expense)],
      actual.incomeHistorical.amount === actual.income.amount && actual.expenseHistorical.amount === actual.expense.amount
        ? []
        : [
            amount('actual-income-historical', 'Доходы по курсам дат операций', actual.incomeHistorical),
            amount('actual-expense-historical', 'Расходы по курсам дат операций', actual.expenseHistorical),
          ],
    ),
    card(
      'reserves',
      PLANNING_TERMS.fundTopUps,
      ['ReservedBalance'],
      [
        amount('planned-reserve', PLANNING_TERMS.toReserve, forecast.plannedReserve),
        line('planned-reserve-shortfall', PLANNING_TERMS.shortfall, money(forecast.plannedReserveShortfall), !isZeroAmount(forecast.plannedReserveShortfall.amount)),
      ],
      plan.reserves.plannedReserves.map((reserve) =>
        line(
          `reserve-${reserve.reservePlanId}-${reserve.originalDate}`,
          `${reserve.fundName} · ${formatDateText(reserve.date)}`,
          `${money(reserve.amount.amount)} · ${PLANNED_RESERVE_STATUS_LABELS[reserve.status]}${
            reserve.shortfall && !isZeroAmount(reserve.shortfall.amount) ? ` · ${PLANNING_TERMS.shortfall.toLowerCase()} ${money(reserve.shortfall)}` : ''
          }`,
          false,
          { path: '/funds', query: { fundId: reserve.fundId } },
        ),
      ),
    ),
    card(
      'gap',
      'Минимум и кассовый разрыв',
      ['CashBalance', 'FreeBalance', 'Forecast'],
      [
        balances.minCash.amount
          ? amount('min-cash', `${PLANNING_TERMS.minCash}${balances.minCash.date ? ` · ${formatDateText(balances.minCash.date)}` : ''}`, balances.minCash.amount)
          : line('min-cash', PLANNING_TERMS.minCash, UNAVAILABLE),
        line(
          'first-negative-cash',
          'Кассовый разрыв',
          balances.firstNegativeCashDate ? `с ${formatDateText(balances.firstNegativeCashDate)}` : 'не ожидается',
          balances.firstNegativeCashDate !== null,
          balances.firstNegativeCashDate ? links.calendar : null,
        ),
      ],
      [
        balances.minFree.amount
          ? amount('min-free', `${PLANNING_TERMS.minFree}${balances.minFree.date ? ` · ${formatDateText(balances.minFree.date)}` : ''}`, balances.minFree.amount)
          : line('min-free', PLANNING_TERMS.minFree, UNAVAILABLE),
        line(
          'first-negative-free',
          'Свободные уходят в минус',
          balances.firstNegativeFreeDate ? `с ${formatDateText(balances.firstNegativeFreeDate)}` : 'не ожидается',
          balances.firstNegativeFreeDate !== null,
        ),
      ],
    ),
  ];
  return cards;
}

/**
 * The summary of #164: free funds on the calculation date (`position.free`), the net planned flow of the period
 * (`schedule.netPlannedFlow`), free funds at the end of the period (`balances.freeEnd`) and the minimum of free funds
 * with its date (`balances.minFree`) — each a server value with its own date; the client adds nothing up.
 */
export function buildSummary(
  plan: FinancialPlan,
  codeOf: CurrencyCodeOf,
  links: { calendar: PlanningOverviewLink },
  names: PlanIssueNames,
): PlanningOverviewSummary {
  const { schedule, forecast, balances } = plan.totals;
  const money = (value: Money) => formatPlanMoney(value, codeOf);
  const targets = planTargets(plan);
  // The reasons of every metric behind the value, each once; a warning wins over an info note.
  const noteOf = (metrics: FinancialPlanMetric[], key: string, extra: string | null = null): PlanningOverviewNote | null => {
    const texts: string[] = [];
    let tone: PlanningOverviewNote['tone'] = 'info';
    for (const metric of metrics) {
      const note = valueNote(targets.find((target) => target.metric === metric), plan.exclusions, names, plan.currencyId);
      if (note && !texts.includes(note.text)) {
        texts.push(note.text);
        tone = note.tone === 'warning' ? 'warning' : tone;
      }
    }
    if (extra) texts.push(extra);
    return texts.length > 0 ? { key, text: texts.join('; '), tone } : null;
  };
  const metric = (
    id: PlanningOverviewSummaryId,
    label: string,
    dateText: string | null,
    value: Money | null,
    note: PlanningOverviewNote | null,
    text = value ? money(value) : UNAVAILABLE,
  ): PlanningOverviewSummaryMetric => ({
    id,
    label,
    dateText,
    text: value ? text : UNAVAILABLE,
    state: value ? 'value' : 'unavailable',
    negative: value ? isNegativeText(value.amount) : false,
    note,
  });

  const metrics: PlanningOverviewSummaryMetric[] = [
    // The position on asOf: the period coverage does not describe it.
    metric('free-now', 'Свободно на дату расчёта', formatDateText(plan.position.date || plan.asOf), plan.position.free, null),
    metric(
      'net-flow',
      PLANNING_TERMS.netPlannedFlow,
      `${formatDateText(plan.from)} — ${formatDateText(plan.to)}`,
      schedule.netPlannedFlow,
      noteOf(['Schedule'], 'net-flow-note'),
      formatSignedMoney(schedule.netPlannedFlow, codeOf),
    ),
    metric(
      'free-end',
      'Свободно на конец периода',
      formatDateText(plan.to),
      balances.freeEnd,
      noteOf(['FreeBalance'], 'free-end-note', plan.reserves.reserveNotReleasedAssumption ? 'без высвобождения резерва' : null),
    ),
    metric(
      'min-free',
      'Минимум свободных средств',
      balances.minFree.date ? formatDateText(balances.minFree.date) : null,
      balances.minFree.amount,
      noteOf(['FreeBalance', 'Forecast'], 'min-free-note'),
    ),
  ];

  const alerts: PlanningOverviewAlert[] = [];
  if (balances.firstNegativeCashDate) {
    const min = balances.minCash.amount
      ? ` · ${PLANNING_TERMS.minCash.toLowerCase()} ${money(balances.minCash.amount)}${balances.minCash.date ? ` на ${formatDateText(balances.minCash.date)}` : ''}`
      : '';
    alerts.push({ key: 'cash-gap', label: 'Кассовый разрыв', text: `с ${formatDateText(balances.firstNegativeCashDate)}${min}`, link: links.calendar });
  }
  if (balances.firstNegativeFreeDate) {
    alerts.push({ key: 'free-negative', label: 'Свободные уходят в минус', text: `с ${formatDateText(balances.firstNegativeFreeDate)}`, link: null });
  }
  if (!isZeroAmount(forecast.plannedReserveShortfall.amount)) {
    alerts.push({ key: 'reserve-shortfall', label: `${PLANNING_TERMS.shortfall} · ${PLANNING_TERMS.fundTopUps.toLowerCase()}`, text: money(forecast.plannedReserveShortfall), link: null });
  }
  return { metrics, alerts, detailsTitle: PLANNING_DETAILS_TITLE };
}

function buildChart(plan: FinancialPlan, codeOf: CurrencyCodeOf): PlanningOverviewChart | null {
  const days = plan.forecast.days;
  if (days.length === 0) {
    return null;
  }
  const code = codeOf(plan.currencyId);
  const { balances } = plan.totals;
  const money = (value: Money) => formatPlanMoney(value, codeOf);
  const startText = money(days[0].cashClose);
  const minText = balances.minCash.amount ? money(balances.minCash.amount) : null;
  const endText = balances.cashEnd ? money(balances.cashEnd) : null;
  const gap = balances.firstNegativeCashDate ? ` Кассовый разрыв с ${formatDateText(balances.firstNegativeCashDate)}.` : ' Кассового разрыва не ожидается.';
  return {
    from: plan.from,
    to: plan.to,
    startDate: days[0].date,
    days: days.map((day) => ({ date: day.date, cash: day.cashClose.amount, free: day.freeClose.amount, cashNegative: day.isCashNegative })),
    negativePeriods: negativePeriodsOf(days, plan.to),
    minDate: balances.minCash.date,
    firstNegativeDate: balances.firstNegativeCashDate,
    currencyCode: code,
    minText,
    startText,
    endText,
    summary:
      `Деньги на конец дня с ${formatDateText(days[0].date)} по ${formatDateText(plan.to)}: сейчас ${startText}` +
      `${minText ? `, минимум ${minText}` : ''}${endText ? `, на конец ${endText}` : ''}.${gap}`,
  };
}

function buildDayRows(plan: FinancialPlan, codeOf: CurrencyCodeOf): PlanningOverviewDayRow[] {
  const money = (value: Money) => formatPlanMoney(value, codeOf);
  return plan.forecast.days.map((day) => ({
    date: day.date,
    dateText: formatDateText(day.date),
    inflowText: money(day.inflow),
    outflowText: money(day.outflow),
    budgetText: money(day.budgetOutflow),
    reserveText: money(day.plannedReserve),
    cashText: money(day.cashClose),
    freeText: money(day.freeClose),
    negative: day.isCashNegative,
  }));
}

/** The period metrics as values of the issues: the end-of-period value by its date, the start apart (#142). */
function planTargets(plan: FinancialPlan): PlanIssueTarget[] {
  const to = formatDateText(plan.to);
  const labels: Readonly<Record<FinancialPlanMetric, string>> = {
    ...PLANNING_METRIC_LABELS,
    CashBalance: `${PLANNING_TERMS.cash} на ${to}`,
    ReservedBalance: `${PLANNING_TERMS.reserved} на ${to}`,
    FreeBalance: `${PLANNING_TERMS.free} на ${to}`,
  };
  const startLabels: Partial<Record<FinancialPlanMetric, string>> = {
    CashBalance: PLANNING_TERMS.cashStart,
    ReservedBalance: PLANNING_TERMS.reservedStart,
    FreeBalance: PLANNING_TERMS.freeStart,
  };
  return plan.totals.coverage.map((entry) => ({
    metric: entry.metric,
    label: labels[entry.metric],
    startLabel: startLabels[entry.metric] ?? null,
    status: entry.status,
    details: entry.details ?? [],
  }));
}

/** Names of the objects behind the exclusions: wallets from the lookup, loans, funds and categories from the read model. */
function issueNames(plan: FinancialPlan, source: PlanningOverviewSource, codeOf: CurrencyCodeOf): PlanIssueNames {
  const wallets = new Map(source.wallets.map((wallet) => [wallet.id, wallet.name]));
  const plans = new Map((source.plannedTransactions ?? []).map((item) => [item.id, item.name]));
  const loans = new Map<string, string>();
  for (const obligation of plan.scheduled.undatedLoanObligations) {
    loans.set(obligation.loanId, obligation.loanName);
  }
  for (const item of plan.scheduled.items) {
    if (item.loanId && item.loanName) {
      loans.set(item.loanId, item.loanName);
    }
  }
  const funds = new Map<string, string>();
  plan.reserves.funds.forEach((fund) => funds.set(fund.fundId, fund.name));
  plan.reserves.plannedReserves.forEach((reserve) => funds.set(reserve.fundId, reserve.fundName));
  const categories = new Map<string, string>();
  for (const month of plan.budgets.months) {
    for (const budget of month.budgets) {
      budget.categories.forEach((category) => categories.set(category.expenseCategoryId, category.name));
    }
  }
  return {
    currencyCode: codeOf,
    wallet: (id) => wallets.get(id) ?? null,
    plannedTransaction: (id) => plans.get(id) ?? null,
    loan: (id) => loans.get(id) ?? null,
    fund: (id) => funds.get(id) ?? null,
    category: (id) => categories.get(id) ?? null,
  };
}

function buildIssues(plan: FinancialPlan, source: PlanningOverviewSource, codeOf: CurrencyCodeOf): PlanIssue[] {
  const targets = planTargets(plan);
  const undated: IssueListItem[] = plan.scheduled.undatedLoanObligations.map((obligation) => ({
    key: `undated-${obligation.loanId}`,
    label: `${obligation.loanName} · без даты`,
    text: `осталось ${formatPlanMoney(obligation.unscheduledRemaining.amount, codeOf)}`,
    link: { path: '/obligations/loans', query: { loanId: obligation.loanId } },
  }));
  return buildPlanIssues({
    targets,
    exclusions: plan.exclusions,
    currencyId: plan.currencyId,
    names: issueNames(plan, source, codeOf),
    metricLabel: (metric) => targets.find((target) => target.metric === metric)?.label ?? PLANNING_METRIC_LABELS[metric],
    itemsByCode: { LoanUnscheduled: undated },
    state: source.issueState ?? NO_PLAN_ISSUE_STATE,
  });
}

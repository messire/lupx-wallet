import {
  FinancialPlan,
  FinancialPlanCoverageStatus,
  FinancialPlanExclusion,
  FinancialPlanExclusionSourceType,
  FinancialPlanMetric,
  FinancialPlanPlannedReserveStatus,
  FinancialPlanScopeKind,
} from '../../../data-access/reporting/financial-plan.models';
import { Money, formatAmount, isZeroAmount } from '@shared/money/money';
import { addDays, formatDateText } from '@shared/ui/date-input/calendar-date';

/**
 * Slot `planning.overview` — «Планирование → Обзор» (`/planning`, ADR-0017 §5, §11, §13, §14, UC-34): the period
 * panel (month / horizon, calculation currency, wallet scope), first-level cards, warnings of incompleteness, the
 * daily chart of the cash trajectory and drill-down links to the matrix, the calendar, plans, loans and funds.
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

export type PlanningOverviewCardId = 'planned' | 'execution' | 'net' | 'actual' | 'now' | 'end' | 'expected' | 'reserves' | 'gap';

export interface PlanningOverviewCard {
  readonly id: PlanningOverviewCardId;
  readonly title: string;
  /** Worst coverage of the card's metrics; `Partial` → «неполные», `Unavailable` → «недоступно». */
  readonly coverage: FinancialPlanCoverageStatus;
  readonly coverageText: string | null;
  /** First-level values (calculation currency). */
  readonly values: readonly PlanningOverviewLine[];
  /** Details: parts of the values, original currencies, items. */
  readonly details: readonly PlanningOverviewLine[];
  readonly link: { readonly label: string; readonly target: PlanningOverviewLink } | null;
}

export interface PlanningOverviewOption<T> {
  readonly value: T;
  readonly label: string;
  readonly selected: boolean;
}

/** `month` — the month alone; 3/6/12 — that many months from it (the matrix horizon). */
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

export interface PlanningOverviewWarnings {
  /** Metrics with `Partial`/`Unavailable` coverage: «Прогноз: неполные» and the server reasons. */
  readonly coverage: readonly { readonly metric: FinancialPlanMetric; readonly text: string; readonly reasons: readonly string[] }[];
  /** Items left out of the totals with their own amounts — the missing sum is not zero. */
  readonly exclusions: readonly PlanningOverviewLine[];
  readonly assumptions: readonly string[];
  /** Loan obligations without a date (not in the trajectory). */
  readonly undatedLoans: readonly PlanningOverviewLine[];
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
  readonly cards: readonly PlanningOverviewCard[];
  readonly chart: PlanningOverviewChart | null;
  readonly days: readonly PlanningOverviewDayRow[];
  readonly warnings: PlanningOverviewWarnings;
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
  | { readonly type: 'retry' };

// ------------------------------------------------------------------------------------------------ labels

export const PLANNING_OVERVIEW_PERIODS: readonly { value: PlanningOverviewPeriod; label: string }[] = [
  { value: 'month', label: 'Месяц' },
  { value: 3, label: '3 мес.' },
  { value: 6, label: '6 мес.' },
  { value: 12, label: '12 мес.' },
];

export const PLANNING_SCOPE_LABELS: Readonly<Record<FinancialPlanScopeKind, string>> = {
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
  FundReservePlan: 'План резервирования',
};

export const PLANNED_RESERVE_STATUS_LABELS: Readonly<Record<FinancialPlanPlannedReserveStatus, string>> = {
  Covered: 'покрыто',
  PartiallyCovered: 'покрыто частично',
  NotCovered: 'не покрыто',
  TargetReached: 'цель достигнута',
  AccountUnavailable: 'счёт недоступен',
};

const UNAVAILABLE = 'недоступно';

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

function worst(statuses: readonly FinancialPlanCoverageStatus[]): FinancialPlanCoverageStatus {
  if (statuses.includes('Unavailable')) {
    return 'Unavailable';
  }
  return statuses.includes('Partial') ? 'Partial' : 'Complete';
}

function coverageText(status: FinancialPlanCoverageStatus): string | null {
  return status === 'Complete' ? null : status === 'Partial' ? 'неполные' : UNAVAILABLE;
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
    cards: ready ? buildCards(plan, codeOf, links) : [],
    chart: ready ? buildChart(plan, codeOf) : null,
    days: ready ? buildDayRows(plan, codeOf) : [],
    warnings: ready ? buildWarnings(plan, codeOf, source.wallets) : { coverage: [], exclusions: [], assumptions: [], undatedLoans: [] },
    links,
  };
}

function buildPanel(source: PlanningOverviewSource, codeOf: CurrencyCodeOf): PlanningOverviewPanel {
  const plan = source.plan;
  const selectedCurrency = source.currencyId ?? plan?.currencyId ?? null;
  const walletNames = new Map(source.wallets.map((wallet) => [wallet.id, wallet.name]));
  let scopeText = 'Кошельки «в общей сумме»';
  if (source.scope === 'AllWallets') {
    scopeText = 'Все кошельки';
  } else if (source.scope === 'Wallets') {
    scopeText = `Кошельки: ${source.walletIds.map((id) => walletNames.get(id) ?? 'кошелёк').join(', ')}`;
  }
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

function buildCards(plan: FinancialPlan, codeOf: CurrencyCodeOf, links: { matrix: PlanningOverviewLink; calendar: PlanningOverviewLink }): PlanningOverviewCard[] {
  const { schedule, actual, forecast, balances } = plan.totals;
  const money = (value: Money) => formatPlanMoney(value, codeOf);
  const amount = (key: string, label: string, value: Money) => line(key, label, money(value), isNegativeText(value.amount));
  const nullable = (key: string, label: string, value: Money | null) =>
    value ? amount(key, label, value) : line(key, label, UNAVAILABLE);
  const ifNonZero = (key: string, label: string, value: Money) => (isZeroAmount(value.amount) ? [] : [amount(key, label, value)]);
  const coverageOf = (...metrics: FinancialPlanMetric[]) =>
    worst(plan.totals.coverage.filter((entry) => metrics.includes(entry.metric)).map((entry) => entry.status));
  const card = (
    id: PlanningOverviewCardId,
    title: string,
    metrics: FinancialPlanMetric[],
    values: PlanningOverviewLine[],
    details: PlanningOverviewLine[],
    link: PlanningOverviewCard['link'] = null,
  ): PlanningOverviewCard => {
    const coverage = coverageOf(...metrics);
    return { id, title, coverage, coverageText: coverageText(coverage), values, details, link };
  };
  const asOf = formatDateText(plan.asOf);
  const to = formatDateText(plan.to);

  const fullSchedule = !isZeroAmount(schedule.cancelledIncome.amount) || !isZeroAmount(schedule.cancelledExpense.amount);
  const cards: PlanningOverviewCard[] = [
    card(
      'planned',
      'Запланировано',
      ['Schedule'],
      [amount('active-income', 'Доходы', schedule.activeIncome), amount('active-expense', 'Расходы', schedule.activeExpense)],
      [
        ...(fullSchedule
          ? [amount('assigned-income', 'Полное расписание доходов', schedule.assignedIncome), amount('assigned-expense', 'Полное расписание расходов', schedule.assignedExpense)]
          : []),
        ...ifNonZero('cancelled-income', 'Отменено доходов', schedule.cancelledIncome),
        ...ifNonZero('cancelled-expense', 'Отменено расходов', schedule.cancelledExpense),
        ...ifNonZero('loan-over-limit', 'Сверх суммы кредита', schedule.loanOverLimit),
      ],
      { label: 'Финансовый план', target: links.matrix },
    ),
    card(
      'execution',
      'Исполнено и осталось',
      ['Schedule'],
      [
        amount('executed-income', 'Исполнено доходов', schedule.executedIncome),
        amount('remaining-income', 'Осталось доходов', schedule.remainingIncome),
        amount('executed-expense', 'Исполнено расходов', schedule.executedExpense),
        amount('remaining-expense', 'Осталось расходов', schedule.remainingExpense),
      ],
      [
        ...ifNonZero('overdue-income', 'Просрочено доходов', schedule.overdueIncome),
        ...ifNonZero('overdue-expense', 'Просрочено расходов', schedule.overdueExpense),
        ...ifNonZero('overpaid-income', 'Переплата доходов', schedule.overpaidIncome),
        ...ifNonZero('overpaid-expense', 'Переплата расходов', schedule.overpaidExpense),
      ],
      { label: 'Календарь', target: links.calendar },
    ),
    card(
      'net',
      'Чистый плановый поток',
      ['Schedule'],
      [line('net-flow', 'Запланированные доходы − расходы',formatSignedMoney(schedule.netPlannedFlow, codeOf), isNegativeText(schedule.netPlannedFlow.amount))],
      [],
    ),
    card(
      'actual',
      'Факт периода',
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
      'now',
      `Сейчас · ${asOf}`,
      [], // the position on asOf; period coverage does not describe it
      [amount('cash-now', 'Деньги', plan.position.cash), amount('free-now', 'Свободно', plan.position.free)],
      [amount('reserved-now', 'Зарезервировано', plan.position.reserved)],
    ),
    card(
      'end',
      `На конец периода · ${to}`,
      ['CashBalance', 'FreeBalance'],
      [nullable('cash-end', 'Деньги', balances.cashEnd), nullable('free-end', 'Свободно', balances.freeEnd)],
      [
        nullable('reserved-end', 'Зарезервировано', balances.reservedEnd),
        ...(plan.reserves.reserveNotReleasedAssumption ? [line('free-assumption', 'Свободно', 'без высвобождения резерва')] : []),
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
      'expected',
      'Ожидается за период',
      ['Actual', 'Forecast', 'Budgets'],
      [amount('expected-income', 'Доходы', forecast.expectedIncome), amount('expected-expense', 'Расходы', forecast.expectedExpense)],
      [
        amount('expected-income-actual', 'Доходы: факт', actual.income),
        amount('expected-income-forecast', 'Доходы: по планам', forecast.income),
        amount('expected-expense-actual', 'Расходы: факт', actual.expense),
        amount('expected-expense-forecast', 'Расходы: по планам', forecast.expense),
        amount('expected-expense-budgets', 'Расходы: по бюджетам', forecast.budgetExpense),
        ...ifNonZero('carried-overdue-expense', 'В т. ч. просрочка на сегодня', forecast.carriedOverdueExpense),
        ...ifNonZero('carried-overdue-income', 'В т. ч. просроченные доходы на сегодня', forecast.carriedOverdueIncome),
      ],
    ),
    card(
      'reserves',
      'Плановые резервы',
      ['ReservedBalance'],
      [
        amount('planned-reserve', 'Будет отложено', forecast.plannedReserve),
        line('planned-reserve-shortfall', 'Дефицит', money(forecast.plannedReserveShortfall), !isZeroAmount(forecast.plannedReserveShortfall.amount)),
      ],
      plan.reserves.plannedReserves.map((reserve) =>
        line(
          `reserve-${reserve.reservePlanId}-${reserve.date}`,
          `${reserve.fundName} · ${formatDateText(reserve.date)}`,
          `${money(reserve.amount.amount)} · ${PLANNED_RESERVE_STATUS_LABELS[reserve.status]}${
            reserve.shortfall && !isZeroAmount(reserve.shortfall.amount) ? ` · дефицит ${money(reserve.shortfall)}` : ''
          }`,
          reserve.status === 'NotCovered' || reserve.status === 'PartiallyCovered' || reserve.status === 'AccountUnavailable',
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
          ? amount('min-cash', `Минимум денег${balances.minCash.date ? ` · ${formatDateText(balances.minCash.date)}` : ''}`, balances.minCash.amount)
          : line('min-cash', 'Минимум денег', UNAVAILABLE),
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
          ? amount('min-free', `Минимум свободных${balances.minFree.date ? ` · ${formatDateText(balances.minFree.date)}` : ''}`, balances.minFree.amount)
          : line('min-free', 'Минимум свободных', UNAVAILABLE),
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

function exclusionLink(exclusion: FinancialPlanExclusion): PlanningOverviewLink | null {
  if (exclusion.plannedTransactionId) {
    return { path: '/planning/plans', query: { planId: exclusion.plannedTransactionId } };
  }
  if (exclusion.loanId) {
    return { path: '/obligations/loans', query: { loanId: exclusion.loanId } };
  }
  if (exclusion.fundId) {
    return { path: '/funds', query: { fundId: exclusion.fundId } };
  }
  return null;
}

function buildWarnings(plan: FinancialPlan, codeOf: CurrencyCodeOf, wallets: readonly { id: string; name: string }[]): PlanningOverviewWarnings {
  const walletNames = new Map(wallets.map((wallet) => [wallet.id, wallet.name]));
  return {
    coverage: plan.totals.coverage
      .filter((entry) => entry.status !== 'Complete')
      .map((entry) => ({
        metric: entry.metric,
        text: `${PLANNING_METRIC_LABELS[entry.metric]}: ${coverageText(entry.status)}`,
        reasons: entry.reasons,
      })),
    exclusions: plan.exclusions.map((exclusion, index) => {
      const date = exclusion.occurrenceDate ?? exclusion.valuationDate;
      const wallet = exclusion.walletId ? walletNames.get(exclusion.walletId) : undefined;
      const label = [PLANNING_EXCLUSION_LABELS[exclusion.sourceType], wallet, date ? formatDateText(date) : null].filter(Boolean).join(' · ');
      return line(`exclusion-${index}`, label, `${formatPlanMoney(exclusion.amount, codeOf)} — ${exclusion.reason}`, false, exclusionLink(exclusion));
    }),
    assumptions: plan.assumptions,
    undatedLoans: plan.scheduled.undatedLoanObligations.map((obligation) =>
      line(
        `undated-${obligation.loanId}`,
        `${obligation.loanName} · без даты`,
        `осталось ${formatPlanMoney(obligation.unscheduledRemaining.amount, codeOf)}`,
        false,
        { path: '/obligations/loans', query: { loanId: obligation.loanId } },
      ),
    ),
  };
}

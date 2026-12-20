import { FinancialPlan, FinancialPlanAmount, FinancialPlanMonth, FinancialPlanMonthRow, FinancialPlanTimeframe, FinancialPlanTotals } from '../../../../data-access/reporting/financial-plan.models';
import { Money, formatAmount, isZeroAmount } from '@shared/money/money';
import {
  PlanningMatrixCellViewModel,
  PlanningMatrixColumnViewModel,
  PlanningMatrixLink,
  PlanningMatrixMode,
  PlanningMatrixRowViewModel,
  PlanningMatrixSectionViewModel,
  PlanningMatrixUndatedViewModel,
  PlanningMatrixViewModel,
} from '../../view-models/planning-matrix.view-model';
import { buildPlanIssues } from '../../view-models/plan-issues.view-model';
import { PLANNING_TERMS } from '../../view-models/planning-overview.view-model';

/** Names of the ids the read model returns (reference data loaded by the page; a missing one falls back to a generic label). */
export interface PlanningMatrixNames {
  readonly operationTypes: ReadonlyMap<string, string>;
  readonly plans: ReadonlyMap<string, string>;
  readonly loans: ReadonlyMap<string, string>;
  readonly currencyCodes: ReadonlyMap<string, string>;
}

export interface PlanningMatrixInput {
  readonly plan: FinancialPlan | null;
  readonly loading: boolean;
  readonly error: string | null;
  readonly mode: PlanningMatrixMode;
  readonly expanded: ReadonlySet<string>;
  readonly names: PlanningMatrixNames;
  /** Wallet scope of the shared state, the same label as on the Обзор («Кошельки «в общей сумме»»); '' — not shown. */
  readonly scopeText?: string;
}

export const PLANNING_MATRIX_MODES: readonly { readonly id: PlanningMatrixMode; readonly label: string }[] = [
  { id: 'actual', label: 'Факт' },
  { id: 'assigned', label: 'План' },
  { id: 'remaining', label: PLANNING_TERMS.remaining },
  { id: 'forecast', label: PLANNING_TERMS.forecast },
];

const SHORT_MONTHS = ['Янв', 'Фев', 'Мар', 'Апр', 'Май', 'Июн', 'Июл', 'Авг', 'Сен', 'Окт', 'Ноя', 'Дек'];
const SHORT_MONTHS_GENITIVE = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];
const TIMEFRAME_LABELS: Record<FinancialPlanTimeframe, string> = { Past: 'Факт', Current: 'Текущий', Future: 'Прогноз' };
const EMPTY_TEXT = '—';

const ROW_VALUE: Record<PlanningMatrixMode, (row: FinancialPlanMonthRow) => Money> = {
  actual: (row) => row.actual,
  assigned: (row) => row.assigned,
  remaining: (row) => row.remaining,
  forecast: (row) => row.forecast,
};

const TOTAL_VALUE: Record<PlanningMatrixMode, { income: (t: FinancialPlanTotals) => Money; expense: (t: FinancialPlanTotals) => Money }> = {
  actual: { income: (t) => t.actual.income, expense: (t) => t.actual.expense },
  assigned: { income: (t) => t.schedule.assignedIncome, expense: (t) => t.schedule.assignedExpense },
  remaining: { income: (t) => t.schedule.remainingIncome, expense: (t) => t.schedule.remainingExpense },
  forecast: { income: (t) => t.forecast.income, expense: (t) => t.forecast.expense },
};

type GroupKey = string;

function groupKey(row: Pick<FinancialPlanMonthRow, 'groupKind' | 'direction' | 'operationTypeId' | 'loanId' | 'expenseCategoryId'>): GroupKey {
  switch (row.groupKind) {
    case 'Loan':
      return `loan:${row.loanId}`;
    case 'Budget':
      return `budget:${row.expenseCategoryId}`;
    default:
      return `type:${row.direction}:${row.operationTypeId ?? 'none'}`;
  }
}

/** One amount of a detail row (a plan occurrence, an operation, a forecast movement) in a month. */
interface DetailEntry {
  readonly month: string;
  readonly detailKey: string;
  readonly label: string;
  readonly link: PlanningMatrixLink | null;
  readonly amount: FinancialPlanAmount;
}

/** Builds the view model of slot `planning.matrix` from the read model; formats only, never sums money. */
export function buildPlanningMatrixViewModel(input: PlanningMatrixInput): PlanningMatrixViewModel {
  const { plan, mode } = input;
  const base = {
    errorMessage: null,
    refreshing: false,
    staleError: null,
    currencyCaption: '',
    mode,
    modes: PLANNING_MATRIX_MODES,
    columns: [],
    sections: [],
    noMovements: true,
    undated: [],
    incompleteNote: null,
  } satisfies Omit<PlanningMatrixViewModel, 'status'>;
  if (plan === null) {
    return input.error !== null && !input.loading ? { ...base, status: 'error', errorMessage: input.error } : { ...base, status: 'loading' };
  }

  const code = input.names.currencyCodes.get(plan.currencyId) ?? plan.position.cash.currencyCode ?? null;
  const fmt = new Formatter(code, input.names.currencyCodes);
  const months = plan.months;
  const common = {
    ...base,
    refreshing: input.loading,
    staleError: input.loading ? null : input.error,
    currencyCaption: [code ? `Суммы в ${code}` : '', input.scopeText ?? ''].filter(Boolean).join(' · '),
  };
  if (months.length === 0) {
    return { ...common, status: 'empty' };
  }

  const columns = months.map((month) => column(month, plan.asOf));
  const names = new NameResolver(plan, input.names);
  const details = detailEntries(plan, mode, names);
  const rowsOf = (keys: readonly GroupKey[], expandable: boolean): PlanningMatrixRowViewModel[] =>
    keys.flatMap((key) => groupRows(key, months, mode, fmt, names, expandable ? (details.get(key) ?? []) : [], input.expanded));

  const groups = collectGroups(months, names);
  const totalRow = (key: string, label: string, kind: 'total' | 'subtotal' | 'balance', value: (t: FinancialPlanTotals) => Money | null) =>
    ({
      key,
      kind,
      label,
      expandable: false,
      expanded: false,
      link: null,
      cells: months.map((month) => fmt.cell(value(month.totals))),
    }) satisfies PlanningMatrixRowViewModel;
  const anyNonZero = (value: (t: FinancialPlanTotals) => Money | null) =>
    months.some((month) => {
      const money = value(month.totals);
      return money !== null && !isZeroAmount(money.amount);
    });

  const overdue = (direction: 'Income' | 'Expense'): PlanningMatrixRowViewModel[] => {
    if (mode === 'actual') return [];
    const value =
      mode === 'forecast'
        ? (t: FinancialPlanTotals) => (direction === 'Income' ? t.forecast.carriedOverdueIncome : t.forecast.carriedOverdueExpense)
        : (t: FinancialPlanTotals) => (direction === 'Income' ? t.schedule.overdueIncome : t.schedule.overdueExpense);
    const label = `в т. ч. ${PLANNING_TERMS.overdue.toLowerCase()}`;
    return anyNonZero(value) ? [totalRow(`overdue:${direction}`, label, 'subtotal', value)] : [];
  };

  const sections: PlanningMatrixSectionViewModel[] = [
    {
      key: 'income',
      title: 'Доходы',
      rows: [...rowsOf(groups.income, true), totalRow('total:income', 'Итого доходы', 'total', TOTAL_VALUE[mode].income), ...overdue('Income')],
    },
    {
      key: 'expense',
      title: 'Расходы',
      rows: [
        ...rowsOf(groups.expense, true),
        ...rowsOf(groups.loans, false),
        totalRow('total:expense', 'Итого расходы', 'total', TOTAL_VALUE[mode].expense),
        ...overdue('Expense'),
      ],
    },
  ];
  if (mode === 'forecast' && (groups.budgets.length > 0 || anyNonZero((t) => t.forecast.budgetExpense))) {
    sections.push({
      key: 'budgets',
      title: PLANNING_TERMS.budgets,
      rows: [...rowsOf(groups.budgets, false), totalRow('total:budgets', `Итого ${PLANNING_TERMS.budgets.toLowerCase()}`, 'total', (t) => t.forecast.budgetExpense)],
    });
  }

  const minRow = (key: string, label: string, pick: (t: FinancialPlanTotals) => { amount: Money | null; date: string | null }) =>
    ({
      key,
      kind: 'balance',
      label,
      expandable: false,
      expanded: false,
      link: null,
      cells: months.map((month) => {
        const { amount, date } = pick(month.totals);
        return { ...fmt.cell(amount), note: amount !== null && date ? shortDate(date) : null };
      }),
    }) satisfies PlanningMatrixRowViewModel;

  sections.push(
    {
      key: 'cash',
      title: PLANNING_TERMS.cash,
      rows: [
        totalRow('cash:start', PLANNING_TERMS.cashStart, 'balance', (t) => t.balances.cashStart),
        totalRow('cash:net', PLANNING_TERMS.netPlannedFlow, 'balance', (t) => t.schedule.netPlannedFlow),
        ...(mode === 'forecast'
          ? [
              totalRow('cash:expected-income', `${PLANNING_TERMS.expected}: доходы`, 'balance', (t) => t.forecast.expectedIncome),
              totalRow('cash:expected-expense', `${PLANNING_TERMS.expected}: расходы`, 'balance', (t) => t.forecast.expectedExpense),
            ]
          : []),
        totalRow('cash:end', PLANNING_TERMS.cashEnd, 'total', (t) => t.balances.cashEnd),
        minRow('cash:min', PLANNING_TERMS.minCash, (t) => t.balances.minCash),
      ],
    },
    {
      key: 'reserves',
      title: PLANNING_TERMS.reserved,
      rows: [
        totalRow('reserved:start', PLANNING_TERMS.reservedStart, 'balance', (t) => t.balances.reservedStart),
        totalRow('reserved:planned', `${PLANNING_TERMS.fundTopUps}: ${PLANNING_TERMS.toReserve.toLowerCase()}`, 'balance', (t) => t.forecast.plannedReserve),
        ...(anyNonZero((t) => t.forecast.plannedReserveShortfall)
          ? [totalRow('reserved:shortfall', `${PLANNING_TERMS.fundTopUps}: ${PLANNING_TERMS.shortfall.toLowerCase()}`, 'subtotal', (t) => t.forecast.plannedReserveShortfall)]
          : []),
        totalRow('reserved:end', PLANNING_TERMS.reservedEnd, 'total', (t) => t.balances.reservedEnd),
      ],
    },
    {
      key: 'free',
      title: PLANNING_TERMS.free,
      rows: [
        totalRow('free:start', PLANNING_TERMS.freeStart, 'balance', (t) => t.balances.freeStart),
        totalRow('free:end', PLANNING_TERMS.freeEnd, 'total', (t) => t.balances.freeEnd),
        minRow('free:min', PLANNING_TERMS.minFree, (t) => t.balances.minFree),
      ],
    },
  );

  const undated: PlanningMatrixUndatedViewModel[] = plan.scheduled.undatedLoanObligations.map((obligation) => ({
    key: `undated:${obligation.loanId}`,
    label: obligation.loanName || names.loan(obligation.loanId),
    amountText: fmt.amount(obligation.unscheduledRemaining),
    link: loanLink(obligation.loanId),
  }));

  // #142 (ADR-0031): the note names the real reasons (a pair without a rate with the number of amounts left out, a loan
  // without a schedule…) and the months they touch — never a bare «Неполно» or a mark explained only on hover; regular
  // limits of the model are not reasons. The actions are on the Обзор.
  const noName = (): string | null => null;
  const issuesOf = (coverage: FinancialPlanTotals['coverage'], exclusions: FinancialPlan['exclusions']) =>
    buildPlanIssues({
      targets: coverage.map((entry) => ({ label: entry.metric, status: entry.status, details: entry.details ?? [] })),
      exclusions,
      currencyId: plan.currencyId,
      names: {
        currencyCode: (id) => input.names.currencyCodes.get(id) ?? '',
        wallet: noName,
        plannedTransaction: noName,
        loan: noName,
        fund: noName,
        category: noName,
      },
    });
  const issues = issuesOf(plan.totals.coverage, plan.exclusions).map((issue) => ({ issue, months: [] as string[] }));
  if (columns.length > 1) {
    plan.months.forEach((month, index) => {
      const referenced = new Set(month.totals.coverage.flatMap((entry) => (entry.details ?? []).flatMap((reason) => reason.exclusionIds)));
      const own = issuesOf(month.totals.coverage, plan.exclusions.filter((exclusion) => exclusion.id !== undefined && referenced.has(exclusion.id)));
      for (const entry of issues) {
        if (own.some((issue) => issue.key === entry.issue.key)) {
          entry.months.push(columns[index].label);
        }
      }
    });
  }
  const noteOf = ({ issue, months }: (typeof issues)[number]): string =>
    [issue.items.length > 0 ? `${issue.text} — не учтено: ${issue.items.length}` : issue.text, months.length > 0 ? ` (${months.join(', ')})` : ''].join('');
  return {
    ...common,
    status: 'ready',
    columns,
    sections,
    noMovements: months.every((month) => month.rows.length === 0) && undated.length === 0,
    undated,
    incompleteNote: issues.length > 0 ? issues.map(noteOf).join(' · ') : null,
  };
}

function column(month: FinancialPlanMonth, asOf: string): PlanningMatrixColumnViewModel {
  const [year, monthNumber] = month.month.split('-').map(Number);
  return {
    month: month.month,
    label: `${SHORT_MONTHS[monthNumber - 1]} ${year}`,
    timeframeLabel: TIMEFRAME_LABELS[month.timeframe],
    isCurrent: asOf.slice(0, 7) === month.month,
    calendarLink: { path: '/planning/calendar', query: { month: month.month } },
  };
}

/** `yyyy-MM-dd` → «27 дек». */
function shortDate(date: string): string {
  const [, month, day] = date.split('-').map(Number);
  return `${day} ${SHORT_MONTHS_GENITIVE[month - 1]}`;
}

function planLink(planId: string): PlanningMatrixLink {
  return { path: '/planning/plans', query: { planId } };
}

function loanLink(loanId: string): PlanningMatrixLink {
  return { path: '/obligations/loans', query: { loanId } };
}

class Formatter {
  constructor(
    private readonly code: string | null,
    private readonly codes: ReadonlyMap<string, string>,
  ) {}

  cell(money: Money | null): PlanningMatrixCellViewModel {
    if (money === null) return { text: EMPTY_TEXT, tone: 'muted', note: null };
    return { text: formatAmount(money.amount, this.code), tone: toneOf(money.amount), note: null };
  }

  /** Converted amount; without a rate — the source amount with its currency code. */
  amount(value: FinancialPlanAmount): string {
    if (value.convertedAmount !== null) return formatAmount(value.convertedAmount.amount, this.code);
    const sourceCode = this.codes.get(value.amount.currencyId) ?? value.amount.currencyCode ?? null;
    const text = formatAmount(value.amount.amount, sourceCode);
    return sourceCode ? `${text} ${sourceCode}` : text;
  }
}

function toneOf(amount: string): PlanningMatrixCellViewModel['tone'] {
  if (isZeroAmount(amount)) return 'muted';
  return amount.trim().startsWith('-') ? 'negative' : 'default';
}

class NameResolver {
  private readonly loanNames = new Map<string, string>();
  private readonly categoryNames = new Map<string, string>();

  constructor(
    plan: FinancialPlan,
    private readonly names: PlanningMatrixNames,
  ) {
    for (const item of plan.scheduled.items) {
      if (item.loanId && item.loanName) this.loanNames.set(item.loanId, item.loanName);
    }
    for (const obligation of plan.scheduled.undatedLoanObligations) {
      this.loanNames.set(obligation.loanId, obligation.loanName);
    }
    for (const month of plan.budgets.months) {
      for (const budget of month.budgets) {
        for (const category of budget.categories) this.categoryNames.set(category.expenseCategoryId, category.name);
      }
    }
  }

  type(id: string | null): string {
    return id === null ? 'Без типа' : (this.names.operationTypes.get(id) ?? 'Тип операции');
  }

  loan(id: string | null): string {
    return (id && (this.names.loans.get(id) ?? this.loanNames.get(id))) || 'Кредит';
  }

  category(id: string | null): string {
    return (id && this.categoryNames.get(id)) || 'Категория';
  }

  plan(id: string): string {
    return this.names.plans.get(id) ?? 'План';
  }

  group(row: FinancialPlanMonthRow): string {
    switch (row.groupKind) {
      case 'Loan':
        return this.loan(row.loanId);
      case 'Budget':
        return this.category(row.expenseCategoryId);
      default:
        return this.type(row.operationTypeId);
    }
  }
}

/** Group keys in display order: by name inside income types, expense types, loans, budget categories. */
function collectGroups(months: readonly FinancialPlanMonth[], names: NameResolver) {
  const seen = new Map<GroupKey, FinancialPlanMonthRow>();
  for (const month of months) {
    for (const row of month.rows) {
      const key = groupKey(row);
      if (!seen.has(key)) seen.set(key, row);
    }
  }
  const pick = (predicate: (row: FinancialPlanMonthRow) => boolean) =>
    [...seen.entries()]
      .filter(([, row]) => predicate(row))
      .sort(([, a], [, b]) => names.group(a).localeCompare(names.group(b), 'ru'))
      .map(([key]) => key);
  return {
    income: pick((row) => row.groupKind === 'OperationType' && row.direction === 'Income'),
    expense: pick((row) => row.groupKind === 'OperationType' && row.direction === 'Expense'),
    loans: pick((row) => row.groupKind === 'Loan'),
    budgets: pick((row) => row.groupKind === 'Budget'),
  };
}

function groupRows(
  key: GroupKey,
  months: readonly FinancialPlanMonth[],
  mode: PlanningMatrixMode,
  fmt: Formatter,
  names: NameResolver,
  entries: readonly DetailEntry[],
  expandedKeys: ReadonlySet<string>,
): PlanningMatrixRowViewModel[] {
  let sample: FinancialPlanMonthRow | undefined;
  const cells = months.map((month) => {
    const row = month.rows.find((candidate) => groupKey(candidate) === key);
    sample ??= row;
    return row ? fmt.cell(ROW_VALUE[mode](row)) : fmt.cell(null);
  });
  const link: PlanningMatrixLink | null =
    sample?.groupKind === 'Loan' && sample.loanId
      ? loanLink(sample.loanId)
      : sample?.groupKind === 'Budget'
        ? { path: '/planning/budgets', query: {} }
        : null;
  const expandable = entries.length > 0;
  const expanded = expandable && expandedKeys.has(key);
  const group: PlanningMatrixRowViewModel = { key, kind: 'group', label: sample ? names.group(sample) : '', expandable, expanded, link, cells };
  if (!expanded) return [group];

  const byDetail = new Map<string, DetailEntry[]>();
  for (const entry of entries) {
    byDetail.set(entry.detailKey, [...(byDetail.get(entry.detailKey) ?? []), entry]);
  }
  const detailRows = [...byDetail.entries()]
    .sort(([, a], [, b]) => a[0].label.localeCompare(b[0].label, 'ru'))
    .map(([detailKey, list]): PlanningMatrixRowViewModel => ({
      key: `${key}|${detailKey}`,
      kind: 'detail',
      label: list[0].label,
      expandable: false,
      expanded: false,
      link: list[0].link,
      cells: months.map((month) => {
        const inMonth = list.filter((entry) => entry.month === month.month);
        // Several items of a plan in one month are listed one by one, never summed on the client (ADR-0011 п. 9).
        return inMonth.length === 0 ? fmt.cell(null) : { text: inMonth.map((entry) => fmt.amount(entry.amount)).join(' · '), tone: 'default', note: null };
      }),
    }));
  return [group, ...detailRows];
}

/** The month (`YYYY-MM` of the matrix) a date falls in, or null outside the period. */
function monthOf(months: readonly FinancialPlanMonth[], date: string | null): string | null {
  if (!date) return null;
  return months.find((month) => date >= month.from && date <= month.to)?.month ?? null;
}

/**
 * Detail entries of the operation-type groups for the mode: plan occurrences by effective date (`assigned`,
 * `remaining`), operations by operation date (`actual`; a loan payment belongs to the loan row), forecast movements by
 * projection date (`forecast`). Only `InScope` items are listed, as in the server's group totals (`Unassigned` and
 * `OutsideScope` are not), and zero amounts are left out.
 */
function detailEntries(plan: FinancialPlan, mode: PlanningMatrixMode, names: NameResolver): Map<GroupKey, DetailEntry[]> {
  const result = new Map<GroupKey, DetailEntry[]>();
  const add = (key: GroupKey, entry: DetailEntry) => {
    const amount = entry.amount.convertedAmount?.amount ?? entry.amount.amount.amount;
    if (isZeroAmount(amount)) return;
    result.set(key, [...(result.get(key) ?? []), entry]);
  };
  const planEntry = (planId: string, month: string, amount: FinancialPlanAmount): DetailEntry => ({
    month,
    detailKey: `plan:${planId}`,
    label: names.plan(planId),
    link: planLink(planId),
    amount,
  });
  const typeKey = (direction: 'Income' | 'Expense', operationTypeId: string | null) =>
    groupKey({ groupKind: 'OperationType', direction, operationTypeId, loanId: null, expenseCategoryId: null });

  if (mode === 'actual') {
    for (const item of plan.actual.items) {
      const month = monthOf(plan.months, item.operationDate);
      if (month === null || item.loanId !== null) continue;
      const key = typeKey(item.kind, item.operationTypeId);
      add(
        key,
        item.plannedTransactionId
          ? planEntry(item.plannedTransactionId, month, item.amount)
          : { month, detailKey: 'unplanned', label: 'Без плана', link: null, amount: item.amount },
      );
    }
    return result;
  }

  if (mode === 'forecast') {
    // Тип берётся из самого движения: просроченное наступление до начала периода перенесено на asOf, но в
    // отфильтрованном по периоду scheduled.items его нет (ревью PR #63).
    for (const movement of plan.forecast.movements) {
      const month = monthOf(plan.months, movement.projectionDate);
      if (month === null || movement.sourceType !== 'PlannedOccurrence' || !movement.plannedTransactionId || movement.scopeMembership !== 'InScope') continue;
      add(typeKey(movement.direction, movement.operationTypeId), planEntry(movement.plannedTransactionId, month, movement.amount));
    }
    return result;
  }

  for (const item of plan.scheduled.items) {
    const month = monthOf(plan.months, item.effectiveDate);
    if (month === null || item.sourceType !== 'PlannedOccurrence' || !item.plannedTransactionId || item.scopeMembership !== 'InScope') continue;
    add(typeKey(item.direction, item.operationTypeId), planEntry(item.plannedTransactionId, month, mode === 'assigned' ? item.assigned : item.remaining));
  }
  return result;
}

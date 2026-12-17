import { HttpErrorResponse } from '@angular/common/http';
import { Params } from '@angular/router';
import {
  SavedPlanEntryKind,
  SavedPlanMatrix,
  SavedPlanMatrixGroupName,
  SavedPlanMatrixItem,
  SavedPlanMatrixMonth,
  SavedPlanMatrixReason,
  SavedPlanMatrixRow,
  SavedPlanOverlap,
} from '../../../data-access/financial-plans/financial-plans-api.models';

/**
 * Pure helpers of the saved plan cabinet (#116, ADR-0025 §4–§5): the mode from the address (deep links, old links), the
 * groups of the editor, the labels of a deviation by the meaning of its group, the reasons of an unknown value and the
 * routes of a linked source. No amount is computed here (ADR-0011 p.9): values are the server's strings, only compared
 * with zero for a label.
 */

/** The modes of the cabinet: the editor, plan/fact and the read-only history of changes. */
export type CabinetTab = 'editor' | 'plan-fact' | 'history';

/** The cabinet state written in the address (ADR-0025 §5 — the address is the source of truth). */
export interface CabinetRoute {
  /** null — no explicit mode: an empty plan opens in the editor, a filled one in plan/fact. */
  tab: CabinetTab | null;
  /** The history record shown (`?entry=N`, old `?revision=N`). */
  entry: number | null;
  /** The selected month (`?month=yyyy-MM`). */
  month: string | null;
  /** The address uses an old form (`?tab=matrix`, `?tab=revisions`, `?revision=N`) and is rewritten (replaceUrl). */
  legacy: boolean;
}

interface QueryLike {
  get(name: string): string | null;
}

const MONTH = /^\d{4}-(0[1-9]|1[0-2])$/;

function positiveInt(value: string | null): number | null {
  if (value === null || !/^\d+$/.test(value)) {
    return null;
  }
  const number = Number(value);
  return number > 0 ? number : null;
}

/** Reads the cabinet state from the query: `?tab=editor|plan-fact|history`, old `matrix`/`revisions`/`?revision=N`. */
export function readCabinetRoute(query: QueryLike): CabinetRoute {
  const raw = query.get('tab');
  const revision = positiveInt(query.get('revision'));
  const entry = positiveInt(query.get('entry')) ?? revision;
  const monthValue = query.get('month');
  const month = monthValue !== null && MONTH.test(monthValue) ? monthValue : null;
  let tab: CabinetTab | null;
  switch (raw) {
    case 'editor':
      tab = 'editor';
      break;
    case 'plan-fact':
    case 'matrix':
      tab = 'plan-fact';
      break;
    case 'history':
    case 'revisions':
      tab = 'history';
      break;
    default:
      tab = null;
  }
  if (revision !== null) {
    // An old link to a revision opens the history with that record — it never sets the base of the comparison (#115).
    tab = 'history';
  }
  return { tab, entry, month, legacy: raw === 'matrix' || raw === 'revisions' || query.get('revision') !== null };
}

/** The mode of a plan opened without an explicit one: an empty plan — the editor, a filled one — plan/fact (#116). */
export function defaultCabinetTab(isEmpty: boolean): CabinetTab {
  return isEmpty ? 'editor' : 'plan-fact';
}

/** The current form of an old address (merged into the query with replaceUrl). */
export function normalizedCabinetQuery(route: CabinetRoute): Params {
  return { tab: route.tab, entry: route.tab === 'history' ? route.entry : null, revision: null };
}

// ---- groups of the editor (UI grouping of existing entities by rows[].group, not a new classification) ----

export interface EditorGroupDefinition {
  group: Exclude<SavedPlanMatrixGroupName, 'Unknown'>;
  title: string;
  /** The label of the add action of the group. */
  add: string;
}

export const EDITOR_GROUPS: readonly EditorGroupDefinition[] = [
  { group: 'Income', title: 'Доходы', add: '+ Доход' },
  { group: 'Payments', title: 'Плановые платежи', add: '+ Платёж' },
  { group: 'Everyday', title: 'Повседневные расходы', add: '+ Лимит' },
  { group: 'Goals', title: 'Цели и накопления', add: '+ Накопление / долги' },
];

export const GROUP_TITLES: Record<SavedPlanMatrixGroupName, string> = {
  Income: 'Доходы',
  Payments: 'Плановые платежи',
  Everyday: 'Повседневные расходы',
  Goals: 'Цели и накопления',
  Unknown: 'Направление неизвестно',
};

/** The kinds an entry of a group can be (create or link): the existing entities of each group. */
export const GROUP_KINDS: Record<Exclude<SavedPlanMatrixGroupName, 'Unknown'>, readonly SavedPlanEntryKind[]> = {
  Income: ['PlannedTransaction'],
  Payments: ['PlannedTransaction', 'Loan'],
  Everyday: ['Everyday', 'BudgetCategory'],
  // #127: a goal saving or the shared debt repayment budget; a legacy link to a fund (its own schedule) stays linkable.
  Goals: ['GoalSaving', 'DebtRepayment', 'Fund'],
};

export function rowKey(row: Pick<SavedPlanMatrixRow, 'kind' | 'sourceId'>): string {
  return `${row.kind}:${row.sourceId}`;
}

/** The cell of a row in a month (excluded or not); null — the entry is not in that month at all. */
export function monthItem(month: SavedPlanMatrixMonth, row: Pick<SavedPlanMatrixRow, 'kind' | 'sourceId'>): SavedPlanMatrixItem | null {
  return month.items.find((item) => item.kind === row.kind && item.sourceId === row.sourceId) ?? null;
}

/** The rows of one group in the order of the API. */
export function groupRows(matrix: Pick<SavedPlanMatrix, 'rows'>, group: SavedPlanMatrixGroupName): SavedPlanMatrixRow[] {
  return matrix.rows.filter((row) => row.group === group);
}

/** The month shown first: the one in the address, else the current month of the period, else its first open month, else the first. */
export function selectedMonth(matrix: Pick<SavedPlanMatrix, 'months'>, requested: string | null): string | null {
  const months = matrix.months;
  return (
    months.find((m) => m.month === requested)?.month ??
    months.find((m) => m.timeframe === 'Current')?.month ??
    months.find((m) => !m.closed)?.month ??
    months[0]?.month ??
    null
  );
}

// ---- values: sign and reasons ----

/** -1, 0 or 1 for a decimal string from the API; null for an unknown value (comparison for a label, not arithmetic). */
export function sign(amount: string | null | undefined): -1 | 0 | 1 | null {
  if (amount === null || amount === undefined) {
    return null;
  }
  const value = Number(amount);
  if (Number.isNaN(value)) {
    return null;
  }
  return value > 0 ? 1 : value < 0 ? -1 : 0;
}

/** Whether two decimal strings of the API name the same amount ("500" and "500.00"). */
export function sameAmount(a: string | null | undefined, b: string | null | undefined): boolean {
  if (a === null || a === undefined || b === null || b === undefined) {
    return a === b;
  }
  return Number(a) === Number(b);
}

/** How the sign of a deviation reads in a group (ADR-0025 §1): the sign is not a mark, the meaning is the group's. */
export type DeviationMeaning = 'income' | 'expense' | 'reserve';

export function groupMeaning(group: SavedPlanMatrixGroupName): DeviationMeaning | null {
  switch (group) {
    case 'Income':
      return 'income';
    case 'Payments':
    case 'Everyday':
      return 'expense';
    case 'Goals':
      return 'reserve';
    default:
      return null;
  }
}

export type DeviationTone = 'success' | 'danger' | 'warning' | 'neutral';

/**
 * The short label and tone of a deviation (`actual − planned` or `forecast − planned`): income + «выше плана», − «ниже плана»;
 * expense + «перерасход», − «меньше плана» (never «сэкономлено»: in the current month an unspent limit is not a saving);
 * a contribution − «недовнесено», + «сверх плана»; 0 — «по плану».
 */
export function deviationLabel(meaning: DeviationMeaning | null, amount: string | null): { text: string; tone: DeviationTone } | null {
  const s = sign(amount);
  if (s === null || meaning === null) {
    return null;
  }
  if (s === 0) {
    return { text: 'по плану', tone: 'neutral' };
  }
  switch (meaning) {
    case 'income':
      return s > 0 ? { text: 'выше плана', tone: 'success' } : { text: 'ниже плана', tone: 'warning' };
    case 'expense':
      return s > 0 ? { text: 'перерасход', tone: 'danger' } : { text: 'меньше плана', tone: 'neutral' };
    default:
      return s < 0 ? { text: 'недовнесено', tone: 'warning' } : { text: 'сверх плана', tone: 'neutral' };
  }
}

/** Why a value is null (ADR-0025 §1) — short, shown instead of a 0. */
export const MATRIX_REASON_LABELS: Record<SavedPlanMatrixReason, string> = {
  FutureMonth: 'будущий месяц',
  NoPlannedAmount: 'без плановой суммы',
  IntentUnknown: 'план не зафиксирован',
  RateMissing: 'нет курса',
  SourceUnavailable: 'источник недоступен',
  NoBudget: 'нет лимита в бюджете месяца',
  Conflict: 'пересечение бюджетов',
  Partial: 'неполные данные',
  Period: 'неприменимо за период',
  NoClosedMonths: 'закрытых месяцев нет',
};

export function reasonLabel(reason: SavedPlanMatrixReason | null | undefined): string {
  return reason ? MATRIX_REASON_LABELS[reason] ?? reason : '';
}

// ---- linked sources: their own pages and the audit (#114, ADR-0025 §4) ----

export interface SourceLink {
  path: string;
  query: Params;
}

/**
 * The page where the source itself is edited (its own form and rules); Everyday is edited in the plan. A budget category opens
 * the budgets of the month of the cell (`?month=`, review S5 R7), not of today.
 */
export function sourceLink(kind: SavedPlanEntryKind, sourceId: string, month: string | null = null): SourceLink | null {
  switch (kind) {
    case 'PlannedTransaction':
      return { path: '/planning/plans', query: { planId: sourceId } };
    case 'Loan':
      return { path: '/obligations/loans', query: { loanId: sourceId } };
    case 'Fund':
    case 'GoalSaving':
      return { path: '/funds', query: { fundId: sourceId } };
    case 'BudgetCategory':
      return { path: '/planning/budgets', query: month ? { month } : {} };
    default:
      return null;
  }
}

/** The existing audit journal of the source (`kind → entityType`, ADR-0025 §4); Everyday — none (the plan's history). */
export function auditLink(kind: SavedPlanEntryKind, sourceId: string): SourceLink | null {
  const entityType: Partial<Record<SavedPlanEntryKind, string>> = {
    PlannedTransaction: 'PlannedTransaction',
    Loan: 'Loan',
    Fund: 'Fund',
    GoalSaving: 'Fund',
    BudgetCategory: 'ExpenseCategory',
  };
  const type = entityType[kind];
  return type ? { path: '/settings/audit', query: { entityType: type, entityId: sourceId } } : null;
}

// ---- 409 of an overlap (#114, ADR-0024 §2) ----

/** The conflicting plans of a `409 financial-plan-period-overlap`; null — another error. */
export function overlapConflicts(error: unknown): SavedPlanOverlap[] | null {
  if (!(error instanceof HttpErrorResponse) || error.status !== 409) {
    return null;
  }
  const body = error.error as { type?: string; conflicts?: unknown } | null;
  if (!body || !Array.isArray(body.conflicts) || !(body.type ?? '').includes('financial-plan-period-overlap')) {
    return null;
  }
  return body.conflicts as SavedPlanOverlap[];
}

/** #126/#127: a `409` of a budget item already in another open plan (its text names the plan and the month) — not a version. */
export function isFundBudgetConflict(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse) || error.status !== 409) {
    return false;
  }
  const body = error.error as { type?: string } | null;
  return (body?.type ?? '').includes('financial-plan-fund-budget-conflict');
}

/** A `409` of an optimistic version (the plan changed since it was read). */
export function isVersionConflict(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 409 && overlapConflicts(error) === null && !isFundBudgetConflict(error);
}

/** The answer of a create was not received: the source may exist (network, timeout, gateway) — never create it again blindly. */
export function isUnknownOutcome(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse)) {
    return error instanceof Error && error.name === 'TimeoutError';
  }
  return error.status === 0 || error.status === 502 || error.status === 503 || error.status === 504;
}

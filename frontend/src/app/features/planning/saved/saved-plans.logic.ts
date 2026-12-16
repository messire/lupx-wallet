import {
  SavedPlan,
  SavedPlanEntry,
  SavedPlanEntryKind,
  SavedPlanEntryWrite,
  SavedPlanHistoryAction,
  SavedPlanHistoryHeader,
  SavedPlanItemStatus,
  SavedPlanMatrixDetailType,
  SavedPlanMatrixItemStatus,
  SavedPlanScope,
  SavedPlanStatus,
} from '../../../data-access/financial-plans/financial-plans-api.models';

/**
 * Pure helpers of «Планирование → Сохранённые планы» (issue #80, ADR-0020 §5): labels, the period of a plan from two
 * months and the template write model. No amount is computed here (ADR-0011 p.9) — the server sends them ready.
 */

export const SAVED_PLAN_STATUS_LABELS: Record<SavedPlanStatus, string> = {
  Open: 'Открыт',
  Archived: 'В архиве',
};

export const SAVED_PLAN_SCOPE_LABELS: Record<SavedPlanScope, string> = {
  SpendableIncluded: 'Доступные счета',
  IncludedInTotal: 'Весь баланс',
};

export const SAVED_PLAN_ITEM_STATUS_LABELS: Record<SavedPlanItemStatus, string> = {
  Ok: '',
  Unavailable: 'Недоступен',
  RateMissing: 'Нет курса',
  OutsideScope: 'Вне области',
  NoBudget: 'Нет бюджета',
  Conflict: 'Пересечение с бюджетом',
  NotForecast: 'Не прогнозируется',
};

/** R5/#115: statuses of a matrix item (the working-plan ones plus a reference excluded in the month). */
export const SAVED_PLAN_MATRIX_STATUS_LABELS: Record<SavedPlanMatrixItemStatus, string> = {
  Ok: SAVED_PLAN_ITEM_STATUS_LABELS.Ok,
  Unavailable: SAVED_PLAN_ITEM_STATUS_LABELS.Unavailable,
  RateMissing: SAVED_PLAN_ITEM_STATUS_LABELS.RateMissing,
  OutsideScope: SAVED_PLAN_ITEM_STATUS_LABELS.OutsideScope,
  NoBudget: SAVED_PLAN_ITEM_STATUS_LABELS.NoBudget,
  Conflict: SAVED_PLAN_ITEM_STATUS_LABELS.Conflict,
  Excluded: 'Исключено в месяце',
};

export const SAVED_PLAN_ENTRY_KIND_LABELS: Record<SavedPlanEntryKind, string> = {
  PlannedTransaction: 'Плановая операция',
  Loan: 'Кредит',
  Fund: 'Фонд',
  BudgetCategory: 'Категория бюджета',
  Everyday: 'Повседневное назначение',
};

export const SAVED_PLAN_DETAIL_LABELS: Record<SavedPlanMatrixDetailType, string> = {
  Scheduled: 'По плану',
  Execution: 'Исполнено',
  Forecast: 'Ожидается',
  Limit: 'Лимит',
  Planned: 'Плановые расходы',
  Estimate: 'Оценка остатка',
  Intent: 'Зафиксированный план',
};

/** The kinds a source can be linked by (Everyday has its own form). */
export const SAVED_PLAN_LINK_KINDS: readonly SavedPlanEntryKind[] = ['PlannedTransaction', 'Loan', 'Fund', 'BudgetCategory'];

const MONTHS = ['январь', 'февраль', 'март', 'апрель', 'май', 'июнь', 'июль', 'август', 'сентябрь', 'октябрь', 'ноябрь', 'декабрь'];

/** «январь 2027» from `yyyy-MM` (or a `yyyy-MM-dd` date). */
export function monthLabel(month: string): string {
  const [year, index] = month.split('-');
  return `${MONTHS[Number(index) - 1] ?? index} ${year}`;
}

/** «январь – декабрь 2027» / «февраль 2028 – январь 2029» / «февраль 2028». */
export function periodLabel(plan: Pick<SavedPlan, 'from' | 'to'>): string {
  const from = plan.from.slice(0, 7);
  const to = plan.to.slice(0, 7);
  if (from === to) {
    return monthLabel(from);
  }
  return from.slice(0, 4) === to.slice(0, 4)
    ? `${MONTHS[Number(from.slice(5, 7)) - 1]} – ${monthLabel(to)}`
    : `${monthLabel(from)} – ${monthLabel(to)}`;
}

/**
 * The inclusive period of the create request from two `yyyy-MM` months: the first day of the first and the last day of
 * the last (calendar arithmetic, not money). Validation (1–12 months, horizon) stays on the server; null — not a month.
 */
export function periodFromMonths(fromMonth: string, toMonth: string): { from: string; to: string } | null {
  const pattern = /^\d{4}-(0[1-9]|1[0-2])$/;
  if (!pattern.test(fromMonth) || !pattern.test(toMonth)) {
    return null;
  }
  const [year, month] = toMonth.split('-').map(Number);
  const lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
  return { from: `${fromMonth}-01`, to: `${toMonth}-${String(lastDay).padStart(2, '0')}` };
}

/** Entries of the working template as a write model (identity — kind + sourceId, so existing assignments keep their key). */
export function templateWrite(template: readonly SavedPlanEntry[]): SavedPlanEntryWrite[] {
  return template.map((entry) =>
    entry.kind === 'Everyday'
      ? { kind: entry.kind, sourceId: entry.sourceId, name: entry.name, amount: entry.amount, operationTypeIds: [...entry.operationTypeIds] }
      : { kind: entry.kind, sourceId: entry.sourceId },
  );
}

/** The template with a new everyday assignment (no sourceId — the server gives it a key). */
export function withEveryday(
  template: readonly SavedPlanEntry[],
  assignment: { name: string; amount: string; operationTypeIds: readonly string[] },
): SavedPlanEntryWrite[] {
  return [
    ...templateWrite(template),
    { kind: 'Everyday', name: assignment.name.trim(), amount: assignment.amount.trim(), operationTypeIds: [...assignment.operationTypeIds] },
  ];
}

/** The template without the entry `sourceId` (a removed entry stops from editFrom; closed months keep it). */
export function withoutEntry(template: readonly SavedPlanEntry[], sourceId: string): SavedPlanEntryWrite[] {
  return templateWrite(template.filter((entry) => entry.sourceId !== sourceId));
}

/** Commands a plan of this status accepts (the server checks them again): #114 — an open plan is archived, only an archived one is deleted. */
export function savedPlanActions(status: SavedPlanStatus): { archive: boolean; remove: boolean; edit: boolean } {
  return {
    archive: status === 'Open',
    remove: status === 'Archived',
    edit: status === 'Open',
  };
}

export const SAVED_PLAN_HISTORY_ACTION_LABELS: Record<SavedPlanHistoryAction, string> = {
  Created: 'Создан',
  ParametersChanged: 'Параметры',
  TemplateChanged: 'Шаблон',
  MonthChanged: 'Месяц',
  Archived: 'В архив',
};

/** The label of a history record: the action of a Change, «Утверждено» for a revision approved before #114. */
export function historyLabel(header: Pick<SavedPlanHistoryHeader, 'kind' | 'action'>): string {
  return header.kind === 'Approved' || header.action === null ? 'Утверждено' : SAVED_PLAN_HISTORY_ACTION_LABELS[header.action];
}

// ---- R5 (issue #81): the editor of the template and of the month overrides (write models only, no amounts computed) ----

/** One entry as a write model (an everyday assignment keeps its key, name, amount and types; a link — only its source). */
export function entryWrite(entry: SavedPlanEntry): SavedPlanEntryWrite {
  if (entry.excluded) {
    return { kind: entry.kind, sourceId: entry.sourceId, excluded: true };
  }
  return entry.kind === 'Everyday'
    ? { kind: entry.kind, sourceId: entry.sourceId, name: entry.name, amount: entry.amount, operationTypeIds: [...entry.operationTypeIds] }
    : { kind: entry.kind, sourceId: entry.sourceId };
}

/** The template with a link to an existing source (no duplicate: the server rejects a source given twice). */
export function withLink(template: readonly SavedPlanEntry[], kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntryWrite[] {
  const entries = templateWrite(template);
  return entries.some((entry) => entry.kind === kind && entry.sourceId === sourceId) ? entries : [...entries, { kind, sourceId }];
}

/** The template with a new amount of the everyday assignment `sourceId` (the user's input, as typed). */
export function withEverydayAmount(template: readonly SavedPlanEntry[], sourceId: string, amount: string): SavedPlanEntryWrite[] {
  return templateWrite(template).map((entry) => (entry.kind === 'Everyday' && entry.sourceId === sourceId ? { ...entry, amount: amount.trim() } : entry));
}

/** The stored override entries of `month` (yyyy-MM) of the plan as write models. */
export function monthOverrideWrite(plan: Pick<SavedPlan, 'overrides'>, month: string): SavedPlanEntryWrite[] {
  return (plan.overrides.find((o) => o.month.slice(0, 7) === month)?.entries ?? []).map(entryWrite);
}

function withoutKey(entries: SavedPlanEntryWrite[], kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntryWrite[] {
  return entries.filter((entry) => !(entry.kind === kind && entry.sourceId === sourceId));
}

/** The month without the source `kind + sourceId` (an excluded entry of the override). */
export function withMonthExcluded(plan: Pick<SavedPlan, 'overrides'>, month: string, kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntryWrite[] {
  return [...withoutKey(monthOverrideWrite(plan, month), kind, sourceId), { kind, sourceId, excluded: true }];
}

/** The month with another amount of an everyday assignment (same key, name and types — only this month). */
export function withMonthAmount(plan: Pick<SavedPlan, 'overrides'>, month: string, entry: SavedPlanEntry, amount: string): SavedPlanEntryWrite[] {
  return [
    ...withoutKey(monthOverrideWrite(plan, month), entry.kind, entry.sourceId),
    { kind: 'Everyday', sourceId: entry.sourceId, name: entry.name, amount: amount.trim(), operationTypeIds: [...entry.operationTypeIds] },
  ];
}

/** The month with a link to a source only in this month (a one-off payment, a goal payment). */
export function withMonthLink(plan: Pick<SavedPlan, 'overrides'>, month: string, kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntryWrite[] {
  return [...withoutKey(monthOverrideWrite(plan, month), kind, sourceId), { kind, sourceId }];
}

/** The month with a new everyday assignment of its own (no key — the server gives one). */
export function withMonthEveryday(
  plan: Pick<SavedPlan, 'overrides'>,
  month: string,
  assignment: { name: string; amount: string; operationTypeIds: readonly string[] },
): SavedPlanEntryWrite[] {
  return [
    ...monthOverrideWrite(plan, month),
    { kind: 'Everyday', name: assignment.name.trim(), amount: assignment.amount.trim(), operationTypeIds: [...assignment.operationTypeIds] },
  ];
}

/** The month back to the template for one source (its override entry removed). */
export function withoutMonthOverride(plan: Pick<SavedPlan, 'overrides'>, month: string, kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntryWrite[] {
  return withoutKey(monthOverrideWrite(plan, month), kind, sourceId);
}

/** Overridden sources of a month (yyyy-MM): changed, excluded or added only in it. */
export function monthOverrideKeys(plan: Pick<SavedPlan, 'overrides'>, month: string): Set<string> {
  return new Set((plan.overrides.find((o) => o.month.slice(0, 7) === month)?.entries ?? []).map((entry) => `${entry.kind}:${entry.sourceId}`));
}

/** Sources excluded in a month (they are not among the resolved entries). */
export function monthExcluded(plan: Pick<SavedPlan, 'overrides'>, month: string): SavedPlanEntry[] {
  return (plan.overrides.find((o) => o.month.slice(0, 7) === month)?.entries ?? []).filter((entry) => entry.excluded);
}

/** An existing source the user can link (R5 editor): its id and display name. */
export interface SavedPlanSourceOption {
  id: string;
  name: string;
}

export type SavedPlanLinkKind = 'PlannedTransaction' | 'Loan' | 'Fund' | 'BudgetCategory';

export type SavedPlanSources = Record<SavedPlanLinkKind, readonly SavedPlanSourceOption[]>;

export const EMPTY_SAVED_PLAN_SOURCES: SavedPlanSources = { PlannedTransaction: [], Loan: [], Fund: [], BudgetCategory: [] };

/** Whether the lists of the sources are read to the end (`ready`), still loading or failed (release blocker #100). */
export type SavedPlanSourcesState = 'loading' | 'ready' | 'error';

/**
 * The display name of an entry: an everyday assignment — its own; a link — the current source name. «Источник недоступен» only
 * when every source is read and this one is not among them; while loading or after a failed load the source is unknown, not
 * unavailable.
 */
export function entryName(
  entry: Pick<SavedPlanEntry, 'kind' | 'sourceId' | 'name'>,
  sources: SavedPlanSources,
  state: SavedPlanSourcesState = 'ready',
): string {
  if (entry.kind === 'Everyday') {
    return entry.name ?? '';
  }
  const found = sources[entry.kind].find((option) => option.id === entry.sourceId)?.name;
  if (found !== undefined) {
    return found;
  }
  return state === 'ready' ? 'Источник недоступен' : state === 'loading' ? 'Загрузка…' : 'Название не загружено';
}

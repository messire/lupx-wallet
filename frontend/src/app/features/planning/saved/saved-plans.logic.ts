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
  NoAmount: 'Без суммы',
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
  Conflict: SAVED_PLAN_ITEM_STATUS_LABELS.Conflict,
  Excluded: 'Исключено в месяце',
};

export const SAVED_PLAN_ENTRY_KIND_LABELS: Record<SavedPlanEntryKind, string> = {
  PlannedTransaction: 'Плановая операция',
  Loan: 'Кредит',
  Fund: 'Фонд',
  BudgetCategory: 'Категория бюджета',
  Everyday: 'Повседневное назначение',
  DebtRepayment: 'Погашение долгов',
  GoalSaving: 'Накопление на цель',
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
      : isFundBudgetKind(entry.kind)
        ? fundBudgetWrite(entry.kind, entry.sourceId, entry.amount ?? '0', entry.currencyId ?? '')
        : entry.kind === 'BudgetCategory'
          ? categoryLimitWrite(entry.sourceId, entry.amount)
          : { kind: entry.kind, sourceId: entry.sourceId },
  );
}

/**
 * #143: the write model of a category limit — the category and the plan's own amount in the plan currency (null — not set
 * yet, «0» — an explicit zero). `currencyId` — only a stored month amount carried over without a rate, sent back as it is.
 */
export function categoryLimitWrite(sourceId: string, amount: string | null | undefined, currencyId: string | null = null): SavedPlanEntryWrite {
  if (amount === null || amount === undefined || amount.trim() === '') {
    return { kind: 'BudgetCategory', sourceId };
  }
  return currencyId ? { kind: 'BudgetCategory', sourceId, amount: amount.trim(), currencyId } : { kind: 'BudgetCategory', sourceId, amount: amount.trim() };
}

/** #126/#127: a plan item with its own amount and currency (DebtRepayment / GoalSaving). */
export function isFundBudgetKind(kind: SavedPlanEntryKind): kind is 'DebtRepayment' | 'GoalSaving' {
  return kind === 'DebtRepayment' || kind === 'GoalSaving';
}

/** #126/#127: the write model of a budget item (only kind, key, amount and currency — no name or types). */
export function fundBudgetWrite(
  kind: 'DebtRepayment' | 'GoalSaving',
  sourceId: string | null,
  amount: string,
  currencyId: string,
): SavedPlanEntryWrite {
  return sourceId === null
    ? { kind, amount: amount.trim(), currencyId }
    : { kind, sourceId, amount: amount.trim(), currencyId };
}

/**
 * #126/#127: the template with a budget item added or changed: a debt repayment is one a month (the existing one keeps its key
 * and gets the new amount and currency), a goal saving is keyed by its fund.
 */
export function withFundBudget(
  template: readonly SavedPlanEntry[],
  item: { kind: 'DebtRepayment' | 'GoalSaving'; sourceId: string | null; amount: string; currencyId: string },
): SavedPlanEntryWrite[] {
  const entries = templateWrite(template);
  const index = entries.findIndex((entry) =>
    item.kind === 'DebtRepayment' ? entry.kind === 'DebtRepayment' : entry.kind === 'GoalSaving' && entry.sourceId === item.sourceId,
  );
  const sourceId = index >= 0 ? (entries[index].sourceId ?? item.sourceId) : item.sourceId;
  const write = fundBudgetWrite(item.kind, sourceId, item.amount, item.currencyId);
  return index >= 0 ? entries.map((entry, i) => (i === index ? write : entry)) : [...entries, write];
}

/**
 * #126/#127: the month with its own amount of a budget item (0 — the month is skipped). The key of the template item is kept,
 * so the month replaces it instead of adding a second one.
 */
export function withMonthFundBudget(
  plan: Pick<SavedPlan, 'overrides'>,
  month: string,
  item: { kind: 'DebtRepayment' | 'GoalSaving'; sourceId: string | null; amount: string; currencyId: string },
): SavedPlanEntryWrite[] {
  const own = monthOverrideWrite(plan, month);
  const rest =
    item.kind === 'DebtRepayment'
      ? own.filter((entry) => entry.kind !== 'DebtRepayment')
      : withoutKey(own, item.kind, item.sourceId ?? '');
  return [...rest, fundBudgetWrite(item.kind, item.sourceId, item.amount, item.currencyId)];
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
    : isFundBudgetKind(entry.kind)
      ? fundBudgetWrite(entry.kind, entry.sourceId, entry.amount ?? '0', entry.currencyId ?? '')
      : entry.kind === 'BudgetCategory'
        ? categoryLimitWrite(entry.sourceId, entry.amount, entry.currencyId ?? null)
        : { kind: entry.kind, sourceId: entry.sourceId };
}

/** The template with a link to an existing source (no duplicate: the server rejects a source given twice). */
export function withLink(template: readonly SavedPlanEntry[], kind: SavedPlanEntryKind, sourceId: string, amount: string | null = null): SavedPlanEntryWrite[] {
  const entries = templateWrite(template);
  return entries.some((entry) => entry.kind === kind && entry.sourceId === sourceId) ? entries : [...entries, linkWrite(kind, sourceId, amount)];
}

/** A link of a source; a category limit carries the plan's own amount (#143). */
function linkWrite(kind: SavedPlanEntryKind, sourceId: string, amount: string | null): SavedPlanEntryWrite {
  return kind === 'BudgetCategory' ? categoryLimitWrite(sourceId, amount) : { kind, sourceId };
}

/** #143: the template with the amount of the category limit `sourceId` (the months without their own amount follow it). */
export function withLimitAmount(template: readonly SavedPlanEntry[], sourceId: string, amount: string): SavedPlanEntryWrite[] {
  return templateWrite(template).map((entry) => (entry.kind === 'BudgetCategory' && entry.sourceId === sourceId ? categoryLimitWrite(sourceId, amount) : entry));
}

/** #143: the month with its own amount of the category limit `sourceId` (the template and the other months are not touched). */
export function withMonthLimitAmount(plan: Pick<SavedPlan, 'overrides'>, month: string, sourceId: string, amount: string): SavedPlanEntryWrite[] {
  return [...withoutKey(monthOverrideWrite(plan, month), 'BudgetCategory', sourceId), categoryLimitWrite(sourceId, amount)];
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
export function withMonthLink(
  plan: Pick<SavedPlan, 'overrides'>,
  month: string,
  kind: SavedPlanEntryKind,
  sourceId: string,
  amount: string | null = null,
): SavedPlanEntryWrite[] {
  return [...withoutKey(monthOverrideWrite(plan, month), kind, sourceId), linkWrite(kind, sourceId, amount)];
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
  /** A short second line (type and amount, currency); null — none. */
  detail?: string | null;
  /** Income/Expense of a planned transaction (a loan — Expense, a fund — Reserve). */
  direction?: 'Income' | 'Expense' | 'Reserve';
  /** Why it cannot be linked (finished, cancelled, closed, archived) — still shown; null — linkable. */
  unavailable?: string | null;
  createdAt?: string | null;
  /** #127: the type of a fund (a goal saving takes only an active Goal). */
  fundKind?: 'Unclassified' | 'Goal' | 'Debt';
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
  if (entry.kind === 'DebtRepayment') {
    return SAVED_PLAN_ENTRY_KIND_LABELS.DebtRepayment;
  }
  const found = sources[entry.kind === 'GoalSaving' ? 'Fund' : entry.kind].find((option) => option.id === entry.sourceId)?.name;
  if (found !== undefined) {
    return found;
  }
  return state === 'ready' ? 'Источник недоступен' : state === 'loading' ? 'Загрузка…' : 'Название не загружено';
}

// ---- #116: the write of a link (create + attach, «Связать существующую») and of an everyday assignment ----

/** What links a source to the plan: the template or one month; null — already linked there (a repeated link is a no-op). */
export type AttachWrite = { scope: 'template'; entries: SavedPlanEntryWrite[] } | { scope: 'month'; month: string; entries: SavedPlanEntryWrite[] };

export function attachWrite(
  plan: Pick<SavedPlan, 'template' | 'overrides'>,
  kind: SavedPlanEntryKind,
  sourceId: string,
  where: { scope: 'template' } | { scope: 'month'; month: string },
  amount: string | null = null,
): AttachWrite | null {
  if (where.scope === 'template') {
    return plan.template.some((entry) => entry.kind === kind && entry.sourceId === sourceId)
      ? null
      : { scope: 'template', entries: withLink(plan.template, kind, sourceId, amount) };
  }
  const own = plan.overrides.find((o) => o.month.slice(0, 7) === where.month)?.entries ?? [];
  return own.some((entry) => entry.kind === kind && entry.sourceId === sourceId && !entry.excluded)
    ? null
    : { scope: 'month', month: where.month, entries: withMonthLink(plan, where.month, kind, sourceId, amount) };
}

/** The template with the everyday assignment `sourceId` changed (name, amount, the explicit set of expense types). */
export function withEverydayChanged(
  template: readonly SavedPlanEntry[],
  sourceId: string,
  assignment: { name: string; amount: string; operationTypeIds: readonly string[] },
): SavedPlanEntryWrite[] {
  return templateWrite(template).map((entry) =>
    entry.kind === 'Everyday' && entry.sourceId === sourceId
      ? { ...entry, name: assignment.name.trim(), amount: assignment.amount.trim(), operationTypeIds: [...assignment.operationTypeIds] }
      : entry,
  );
}

/** The month with the entry back in it (an exclusion removed) — the same as back to the template for this source. */
export const withMonthIncluded = withoutMonthOverride;

/** Whether the source is in the template (else it was added only to some months). */
export function inTemplate(plan: Pick<SavedPlan, 'template'>, kind: SavedPlanEntryKind, sourceId: string): boolean {
  return plan.template.some((entry) => entry.kind === kind && entry.sourceId === sourceId);
}

/** The entry of the plan (template first, else the first month with it) — the name, amount and types of an assignment. */
export function planEntry(plan: Pick<SavedPlan, 'template' | 'months'>, kind: SavedPlanEntryKind, sourceId: string): SavedPlanEntry | null {
  return (
    plan.template.find((entry) => entry.kind === kind && entry.sourceId === sourceId) ??
    plan.months.flatMap((month) => month.entries).find((entry) => entry.kind === kind && entry.sourceId === sourceId) ??
    null
  );
}

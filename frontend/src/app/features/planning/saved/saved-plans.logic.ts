import {
  SavedPlan,
  SavedPlanEntry,
  SavedPlanEntryWrite,
  SavedPlanItemStatus,
  SavedPlanScope,
  SavedPlanStatus,
} from '../../../data-access/financial-plans/financial-plans-api.models';

/**
 * Pure helpers of «Планирование → Сохранённые планы» (issue #80, ADR-0020 §5): labels, the period of a plan from two
 * months and the template write model. No amount is computed here (ADR-0011 p.9) — the server sends them ready.
 */

export const SAVED_PLAN_STATUS_LABELS: Record<SavedPlanStatus, string> = {
  Draft: 'Черновик',
  Active: 'Активный',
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

/** Commands a plan of this status accepts (the server checks them again). */
export function savedPlanActions(status: SavedPlanStatus): { activate: boolean; archive: boolean; approve: boolean; remove: boolean; edit: boolean } {
  return {
    activate: status === 'Draft',
    archive: status === 'Active',
    approve: status !== 'Archived',
    remove: status !== 'Active',
    edit: status !== 'Archived',
  };
}

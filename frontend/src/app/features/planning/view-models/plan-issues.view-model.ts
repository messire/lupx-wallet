import {
  FinancialPlanCoverageReason,
  FinancialPlanCoverageStatus,
  FinancialPlanExclusion,
  FinancialPlanExclusionSourceType,
  FinancialPlanMetric,
} from '../../../data-access/reporting/financial-plan.models';
import { formatAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { IssueListAction, IssueListEntry, IssueListItem, IssueListLink } from '@shared/ui/issue-list/issue-list.component';

/**
 * Real problems of a financial plan calculation (#142, ADR-0031) for the «Обзор», the saved plan editor and its
 * «План/факт»: built from the structured reasons of the read model (`coverage.details`, `exclusions`) — by `kind` and
 * `code`, the server sentences are never parsed. One reason is one issue, with every value it leaves incomplete and every
 * object and amount behind it. A regular limit of the model (`Limitation`) is not an issue: it is said at the value.
 *
 * This file is a contract importable by themes: types plus pure builders used by the owners.
 */

/** The pair a rate is missing for; `date` null — the last known rate (no date is invented). */
export interface PlanIssueRate {
  readonly fromCurrencyId: string;
  readonly toCurrencyId: string;
  readonly fromCode: string;
  readonly toCode: string;
  readonly date: string | null;
}

export interface PlanIssue extends IssueListEntry {
  /** Set for a missing rate: what «Указать вручную» asks for. */
  readonly rate: PlanIssueRate | null;
}

export const PLAN_ISSUE_ACTIONS = {
  refreshRates: 'refresh-rates',
  enterRate: 'enter-rate',
} as const;

/** A value whose completeness is described: a metric of the period, the free balance at the end of a month… */
export interface PlanIssueTarget {
  /** «Свободно на конец периода». */
  readonly label: string;
  /** Values of one kind over several months are named together: «Свободный остаток: дек 2026, янв 2027». */
  readonly group?: string | null;
  /** The same value at the start of the period (reasons of scope `Start`); null — the label itself. */
  readonly startLabel?: string | null;
  readonly metric?: FinancialPlanMetric;
  readonly status: FinancialPlanCoverageStatus;
  readonly details: readonly FinancialPlanCoverageReason[];
}

/** Names of the objects behind the exclusions; a resolver returns null when the name is unknown. */
export interface PlanIssueNames {
  readonly currencyCode: (currencyId: string) => string;
  readonly wallet: (walletId: string) => string | null;
  readonly plannedTransaction: (id: string) => string | null;
  readonly loan: (id: string) => string | null;
  readonly fund: (id: string) => string | null;
  readonly category: (id: string) => string | null;
}

/** State of the issue commands kept by the owner: the running one and the outcome of the last attempts by issue key. */
export interface PlanIssueState {
  readonly busyKey: string | null;
  readonly feedback: Readonly<Record<string, string>>;
}

export const NO_PLAN_ISSUE_STATE: PlanIssueState = { busyKey: null, feedback: {} };

export interface PlanIssueSource {
  readonly targets: readonly PlanIssueTarget[];
  readonly exclusions: readonly FinancialPlanExclusion[];
  /** Calculation currency: the `to` side of a missing rate when the exclusion does not carry the pair. */
  readonly currencyId: string;
  readonly names: PlanIssueNames;
  /** Labels of the metrics an exclusion itself names (`exclusions[].metrics`); null — only the targets are used. */
  readonly metricLabel?: ((metric: FinancialPlanMetric) => string | null) | null;
  /** Extra objects of a reason by its code (loans without a date for `LoanUnscheduled`). */
  readonly itemsByCode?: Readonly<Record<string, readonly IssueListItem[]>>;
  readonly state?: PlanIssueState;
}

const EXCLUSION_LABELS: Readonly<Record<FinancialPlanExclusionSourceType, string>> = {
  Account: 'Счёт',
  PlannedOccurrence: 'Плановая операция',
  LoanScheduleItem: 'Платёж по кредиту',
  LoanUnscheduled: 'Кредит без графика',
  Operation: 'Операция',
  FundAllocation: 'Резерв фонда',
  BudgetPlannedExpense: 'План в бюджете',
  BudgetEstimate: 'Оценка бюджета',
  FundReservePlan: 'Взнос статьи плана',
};

/** Where a reason is fixed, by its code. Codes without an entry have no link. */
const REASON_LINKS: Readonly<Record<string, { label: string; path: string }>> = {
  LoanUnscheduled: { label: 'Кредиты', path: '/obligations/loans' },
  LoanWithoutExpenseType: { label: 'Кредиты', path: '/obligations/loans' },
  PossibleLoanDuplicate: { label: 'Кредиты', path: '/obligations/loans' },
  UnassignedPlans: { label: 'Планы', path: '/planning/plans' },
  BudgetsOverlap: { label: 'Бюджеты', path: '/planning/budgets' },
  BudgetRateMissing: { label: 'Бюджеты', path: '/planning/budgets' },
  ReserveReleaseAccountUnknown: { label: 'Фонды', path: '/funds' },
};

/** Short words of the regular limits of the model, said at the value itself (never a warning). */
const LIMITATION_NOTES: Readonly<Record<string, string>> = {
  ReserveHistoryNotStored: 'история резервов не хранится',
  FutureNotReconciled: 'будущий период не сверяется',
};

/** The note of a regular limit by its code; an unknown code keeps the server text. */
export function limitationNote(reason: FinancialPlanCoverageReason): string {
  return LIMITATION_NOTES[reason.code] ?? reason.text;
}

/** `EUR → USD на 19.12.2026`; without a date — `EUR → USD`. */
export function ratePairText(rate: PlanIssueRate): string {
  const pair = `${rate.fromCode || 'валюта'} → ${rate.toCode || 'валюта'}`;
  return rate.date ? `${pair} на ${formatDateText(rate.date)}` : pair;
}

function exclusionLink(exclusion: FinancialPlanExclusion): IssueListLink | null {
  if (exclusion.plannedTransactionId) {
    return { path: '/planning/plans', query: { planId: exclusion.plannedTransactionId } };
  }
  if (exclusion.loanId) {
    return { path: '/obligations/loans', query: { loanId: exclusion.loanId } };
  }
  if (exclusion.fundId) {
    return { path: '/funds', query: { fundId: exclusion.fundId } };
  }
  if (exclusion.walletId) {
    return { path: '/wallets', query: { walletId: exclusion.walletId } };
  }
  return null;
}

function quoted(name: string | null | undefined): string | null {
  return name ? `«${name}»` : null;
}

/** «Счёт «Deel · EUR»», «Плановая операция «Аренда» · 19.12.2026» — the object by its name, never by a bare type. */
export function exclusionLabel(exclusion: FinancialPlanExclusion, names: PlanIssueNames): string {
  const kind = EXCLUSION_LABELS[exclusion.sourceType];
  const wallet = exclusion.walletId ? names.wallet(exclusion.walletId) : null;
  const code = names.currencyCode(exclusion.amount.currencyId);
  const date = exclusion.occurrenceDate ? formatDateText(exclusion.occurrenceDate) : null;
  let name: string | null = null;
  switch (exclusion.sourceType) {
    case 'Account':
      name = quoted(wallet ? (code ? `${wallet} · ${code}` : wallet) : null);
      return [kind, name].filter(Boolean).join(' ');
    case 'PlannedOccurrence':
      name = quoted(exclusion.plannedTransactionId ? names.plannedTransaction(exclusion.plannedTransactionId) : null);
      break;
    case 'LoanScheduleItem':
    case 'LoanUnscheduled':
      name = quoted(exclusion.loanId ? names.loan(exclusion.loanId) : null);
      break;
    case 'FundAllocation':
    case 'FundReservePlan':
      name = quoted(exclusion.fundId ? names.fund(exclusion.fundId) : null);
      break;
    case 'BudgetPlannedExpense':
    case 'BudgetEstimate':
      name = quoted(exclusion.expenseCategoryId ? names.category(exclusion.expenseCategoryId) : null);
      break;
    case 'Operation':
      break;
  }
  const operationDate = exclusion.sourceType === 'Operation' && exclusion.valuationDate ? formatDateText(exclusion.valuationDate) : null;
  const place = name === null && wallet ? quoted(wallet) : null;
  return [[kind, name].filter(Boolean).join(' '), place, date ?? operationDate].filter(Boolean).join(' · ');
}

function rateOf(exclusion: FinancialPlanExclusion, source: PlanIssueSource): PlanIssueRate {
  // An answer older than the field: the pair is the amount currency to the calculation currency, the last known rate.
  const rate = exclusion.rate ?? { fromCurrencyId: exclusion.amount.currencyId, toCurrencyId: source.currencyId, basis: 'Latest' as const, date: null };
  return {
    fromCurrencyId: rate.fromCurrencyId,
    toCurrencyId: rate.toCurrencyId,
    fromCode: source.names.currencyCode(rate.fromCurrencyId),
    toCode: source.names.currencyCode(rate.toCurrencyId),
    date: rate.basis === 'Historical' ? rate.date : null,
  };
}

function rateKey(rate: PlanIssueRate): string {
  return `rate:${rate.fromCurrencyId}:${rate.toCurrencyId}:${rate.date ?? 'latest'}`;
}

function exclusionAmount(exclusion: FinancialPlanExclusion, names: PlanIssueNames): string {
  const code = exclusion.amount.currencyCode || names.currencyCode(exclusion.amount.currencyId);
  const text = formatAmount(exclusion.amount.amount, code || null);
  return code ? `${text} ${code}` : text;
}

interface Effect {
  readonly group: string | null;
  readonly label: string;
}

function targetEffect(target: PlanIssueTarget, reason: FinancialPlanCoverageReason): Effect {
  return { group: target.group ?? null, label: reason.scope === 'Start' ? (target.startLabel ?? target.label) : target.label };
}

function pushUnique(list: Effect[], value: Effect | null): void {
  if (value && value.label && !list.some((effect) => effect.group === value.group && effect.label === value.label)) {
    list.push(value);
  }
}

/** Effects as texts: ungrouped labels as they are, the labels of a group in one entry. */
function effectTexts(list: readonly Effect[]): string[] {
  const texts: string[] = [];
  const groups = new Map<string, string[]>();
  for (const effect of list) {
    if (effect.group === null) {
      texts.push(effect.label);
    } else if (groups.has(effect.group)) {
      groups.get(effect.group)!.push(effect.label);
    } else {
      groups.set(effect.group, [effect.label]);
    }
  }
  return [...texts, ...[...groups].map(([group, labels]) => `${group}: ${labels.join(', ')}`)];
}

/**
 * Builds the issues: one per pair and date without a rate (every excluded object and amount, every value that refers to
 * them), one per other fixable reason (with every value it is attached to). `Limitation` reasons and `Derived` ones whose
 * roots are shown are left out; a derived reason with no root at all keeps its server text.
 */
export function buildPlanIssues(source: PlanIssueSource): PlanIssue[] {
  const { names } = source;
  const state = source.state ?? NO_PLAN_ISSUE_STATE;
  const issues: PlanIssue[] = [];
  const effects = new Map<string, Effect[]>();
  const finish = (issue: Omit<PlanIssue, 'effects' | 'status' | 'busy'>): void => {
    issues.push({ ...issue, effects: effectTexts(effects.get(issue.key) ?? []), status: state.feedback[issue.key] ?? null, busy: state.busyKey === issue.key });
  };
  const effectsOf = (key: string): Effect[] => {
    let list = effects.get(key);
    if (!list) {
      list = [];
      effects.set(key, list);
    }
    return list;
  };

  // The values that refer to an exclusion say what it leaves incomplete (with the scope); its own `metrics` are used
  // only when no value refers to it.
  const referenced = new Set(source.targets.flatMap((target) => target.details.flatMap((reason) => reason.exclusionIds)));

  // 1. Missing rates: exclusions grouped by pair and date.
  const groups = new Map<string, { rate: PlanIssueRate; exclusions: FinancialPlanExclusion[] }>();
  const keyByExclusionId = new Map<number, string>();
  for (const exclusion of source.exclusions) {
    const rate = rateOf(exclusion, source);
    const key = rateKey(rate);
    const group = groups.get(key) ?? { rate, exclusions: [] };
    group.exclusions.push(exclusion);
    groups.set(key, group);
    if (exclusion.id !== undefined) {
      keyByExclusionId.set(exclusion.id, key);
    }
    if (exclusion.id === undefined || !referenced.has(exclusion.id)) {
      for (const metric of exclusion.metrics) {
        const label = source.metricLabel?.(metric);
        pushUnique(effectsOf(key), label ? { group: null, label } : null);
      }
    }
  }

  // 2. Reasons of the targets: rate reasons add their value to the groups, the others become issues of their own.
  const reasons = new Map<string, { reason: FinancialPlanCoverageReason; key: string }>();
  for (const target of source.targets) {
    for (const reason of target.details) {
      if (reason.kind === 'Limitation') {
        continue;
      }
      const keys = [...new Set(reason.exclusionIds.map((id) => keyByExclusionId.get(id)).filter((key): key is string => key !== undefined))];
      if (keys.length > 0) {
        keys.forEach((key) => pushUnique(effectsOf(key), targetEffect(target, reason)));
        continue;
      }
      if (reason.kind === 'Derived') {
        continue;
      }
      const key = `reason:${reason.code}:${reason.planId ?? ''}:${reason.entryId ?? ''}:${reason.rateCurrencyId ?? ''}:${reason.text}`;
      if (!reasons.has(key)) {
        reasons.set(key, { reason, key });
      }
      pushUnique(effectsOf(key), targetEffect(target, reason));
    }
  }
  // A derived reason is explained by the root reasons shown next to it; with none of them it keeps its own text.
  if (groups.size + reasons.size === 0) {
    for (const target of source.targets) {
      for (const reason of target.details.filter((detail) => detail.kind === 'Derived')) {
        const key = `reason:${reason.code}:${reason.text}`;
        reasons.set(key, { reason, key });
        pushUnique(effectsOf(key), targetEffect(target, reason));
      }
    }
  }

  for (const [key, group] of groups) {
    const actions: IssueListAction[] = [];
    if (group.rate.date === null) {
      // Only the last known rate comes with a refresh: a refresh today never fills a rate of a past date.
      actions.push({ id: PLAN_ISSUE_ACTIONS.refreshRates, label: 'Обновить курсы', link: null });
    }
    actions.push({ id: PLAN_ISSUE_ACTIONS.enterRate, label: 'Указать вручную', link: null });
    finish({
      key,
      text: `Нет курса ${ratePairText(group.rate)}`,
      items: group.exclusions.map((exclusion, index) => ({
        key: `${key}:${exclusion.id ?? index}`,
        label: exclusionLabel(exclusion, names),
        text: exclusionAmount(exclusion, names),
        link: exclusionLink(exclusion),
      })),
      actions,
      rate: group.rate,
    });
  }

  const usedCodes = new Set<string>();
  for (const { reason, key } of reasons.values()) {
    const link = REASON_LINKS[reason.code];
    const actions: IssueListAction[] = [];
    // A reason that names the currency without a rate (an assignment of a saved plan) is a missing last known rate of the
    // pair «that currency → calculation currency»: it can be entered by hand as well.
    const rate: PlanIssueRate | null =
      reason.rateCurrencyId && reason.rateCurrencyId !== source.currencyId
        ? {
            fromCurrencyId: reason.rateCurrencyId,
            toCurrencyId: source.currencyId,
            fromCode: names.currencyCode(reason.rateCurrencyId),
            toCode: names.currencyCode(source.currencyId),
            date: null,
          }
        : null;
    if (reason.kind === 'RateMissing' || reason.rateCurrencyId) {
      actions.push({ id: PLAN_ISSUE_ACTIONS.refreshRates, label: 'Обновить курсы', link: null });
    }
    if (rate) {
      actions.push({ id: PLAN_ISSUE_ACTIONS.enterRate, label: 'Указать вручную', link: null });
    }
    if (link) {
      actions.push({ id: `open:${link.path}`, label: link.label, link: { path: link.path, query: {} } });
    }
    usedCodes.add(reason.code);
    finish({ key, text: reason.text, items: source.itemsByCode?.[reason.code] ?? [], actions, rate });
  }
  // Objects given for a reason the server did not name (an answer older than the codes) are still shown.
  for (const [code, items] of Object.entries(source.itemsByCode ?? {})) {
    if (items.length === 0 || usedCodes.has(code)) {
      continue;
    }
    const link = REASON_LINKS[code];
    finish({
      key: `reason:${code}`,
      text: code === 'LoanUnscheduled' ? 'Кредит без графика платежей — не в прогнозе' : 'Не учтено в расчёте',
      items,
      actions: link ? [{ id: `open:${link.path}`, label: link.label, link: { path: link.path, query: {} } }] : [],
      rate: null,
    });
  }
  return issues;
}

/**
 * Short note of a value by its reasons, for the value itself: a regular limit by its words, a missing rate by the amount
 * left out («не учтено 350 EUR — нет курса EUR → USD»), another reason by its text. null — nothing to say (complete).
 */
export function valueNote(
  target: PlanIssueTarget | null | undefined,
  exclusions: readonly FinancialPlanExclusion[],
  names: PlanIssueNames,
  currencyId: string,
): { text: string; tone: 'info' | 'warning' } | null {
  if (!target || target.status === 'Complete') {
    return null;
  }
  const own = target.details.filter((reason) => reason.scope !== 'Start');
  const real = own.filter((reason) => reason.kind !== 'Limitation');
  if (real.length === 0) {
    const limit = own.find((reason) => reason.kind === 'Limitation');
    return limit ? { text: limitationNote(limit), tone: 'info' } : null;
  }
  const ids = new Set(real.flatMap((reason) => reason.exclusionIds));
  const excluded = exclusions.filter((exclusion) => exclusion.id !== undefined && ids.has(exclusion.id));
  if (excluded.length > 0) {
    const source: PlanIssueSource = { targets: [], exclusions, currencyId, names };
    const pairs = [...new Set(excluded.map((exclusion) => ratePairText(rateOf(exclusion, source))))];
    const amount = excluded.length === 1 ? exclusionAmount(excluded[0], names) : `сумм: ${excluded.length}`;
    return { text: `не учтено ${amount} — нет курса${pairs.length === 1 ? ` ${pairs[0]}` : ''}`, tone: 'warning' };
  }
  const root = real.find((reason) => reason.kind !== 'Derived') ?? real[0];
  return { text: root.text, tone: 'warning' };
}

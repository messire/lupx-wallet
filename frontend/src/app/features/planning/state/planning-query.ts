import { ParamMap, Params } from '@angular/router';
import { FinancialPlanParams, FinancialPlanScopeKind } from '../../../data-access/reporting/financial-plan.models';
import { monthRange, shiftMonth } from '@shared/ui/date-input/calendar-date';

/** Matrix horizons in months (ADR-0017 §11). */
export const PLANNING_HORIZONS = [1, 3, 6, 12] as const;
export type PlanningHorizon = (typeof PLANNING_HORIZONS)[number];
/** Default horizon of the matrix — 3 months (ADR-0017 §11, as the old forecast). */
export const DEFAULT_PLANNING_HORIZON: PlanningHorizon = 3;

const SCOPES: readonly FinancialPlanScopeKind[] = ['SpendableIncluded', 'IncludedInTotal', 'AllWallets', 'Wallets'];
/**
 * UI default — the scope of the main page (ADR-0020 §3), so «Свободно на конец» equals the main `freeEnd`. The API
 * default without `scope` stays IncludedInTotal (legacy), so requests always name the scope.
 */
export const DEFAULT_PLANNING_SCOPE: FinancialPlanScopeKind = 'SpendableIncluded';
const DEFAULT_SCOPE = DEFAULT_PLANNING_SCOPE;
const MONTH_PATTERN = /^\d{4}-(0[1-9]|1[0-2])$/;

/** Periods of the Обзор: the month or 3/6/12 months from it (ADR-0017 §11, URL param `period`). */
export const PLANNING_OVERVIEW_HORIZONS = [3, 6, 12] as const;
export type PlanningOverviewPeriod = 'month' | (typeof PLANNING_OVERVIEW_HORIZONS)[number];

/**
 * Shared parameters of every «Планирование» tab, kept in the URL query (ADR-0017 §11):
 * `month=YYYY-MM`, `horizon=1|3|6|12` (matrix), `period=3|6|12` (Обзор; none — the month), `currencyId`, `scope`,
 * `walletIds` (repeated). The matrix horizon and the Обзор period are separate: one tab never changes the other's.
 */
export interface PlanningQuery {
  /** `YYYY-MM` — the month of the Обзор and the calendar, the first month of the matrix. */
  month: string;
  horizon: PlanningHorizon;
  /** Period of the Обзор. */
  overviewPeriod: PlanningOverviewPeriod;
  /** null — the server default (display currency of the primary wallet). */
  currencyId: string | null;
  scope: FinancialPlanScopeKind;
  /** Non-empty only with `scope = 'Wallets'`. */
  walletIds: string[];
}

/** Which tab asks for the read model: its period is the Обзор `period`, the matrix `horizon` or the calendar month. */
export type PlanningView = 'overview' | 'matrix' | 'calendar';

/**
 * Reads the shared params; an invalid or missing value takes its default (so an old or hand-edited link never ends in a
 * 400): month — `currentMonth`, horizon — 3, scope — SpendableIncluded. `scope=Wallets` without wallets falls back to the
 * default scope; wallets with another scope are dropped (the API rejects both).
 */
export function parsePlanningQuery(params: ParamMap, currentMonth: string): PlanningQuery {
  const month = params.get('month');
  const horizon = Number(params.get('horizon'));
  const period = Number(params.get('period'));
  const scope = params.get('scope') as FinancialPlanScopeKind | null;
  const walletIds = [...new Set(params.getAll('walletIds').filter((id) => id.trim() !== ''))];
  const validScope = scope && SCOPES.includes(scope) && (scope !== 'Wallets' || walletIds.length > 0) ? scope : DEFAULT_SCOPE;
  return {
    month: month && MONTH_PATTERN.test(month) ? month : currentMonth,
    horizon: (PLANNING_HORIZONS as readonly number[]).includes(horizon) ? (horizon as PlanningHorizon) : DEFAULT_PLANNING_HORIZON,
    overviewPeriod: (PLANNING_OVERVIEW_HORIZONS as readonly number[]).includes(period) ? (period as PlanningOverviewPeriod) : 'month',
    currencyId: params.get('currencyId') || null,
    scope: validScope,
    walletIds: validScope === 'Wallets' ? walletIds : [],
  };
}

/**
 * Query params for `router.navigate(…, { queryParamsHandling: 'merge' })`: a default value is written as null, so the
 * URL holds only what differs from the defaults (a link without `month` always means the current month).
 */
export function toPlanningQueryParams(query: PlanningQuery, currentMonth: string): Params {
  return {
    month: query.month === currentMonth ? null : query.month,
    horizon: query.horizon === DEFAULT_PLANNING_HORIZON ? null : String(query.horizon),
    period: query.overviewPeriod === 'month' ? null : String(query.overviewPeriod),
    currencyId: query.currencyId,
    scope: query.scope === DEFAULT_SCOPE ? null : query.scope,
    walletIds: query.scope === 'Wallets' && query.walletIds.length > 0 ? query.walletIds : null,
  };
}

/** Number of calendar months a tab shows from `month`. */
export function planningMonthCount(query: PlanningQuery, view: PlanningView): number {
  if (view === 'matrix') return query.horizon;
  if (view === 'overview' && query.overviewPeriod !== 'month') return query.overviewPeriod;
  return 1;
}

/** The period of a tab: the month, or N calendar months starting with it. */
export function planningPeriod(query: PlanningQuery, view: PlanningView): { from: string; to: string } {
  const from = monthRange(query.month).from;
  const lastMonth = shiftMonth(query.month, planningMonthCount(query, view) - 1);
  return { from, to: monthRange(lastMonth).to };
}

/**
 * GET /reporting/financial-plan params of the query; the period and the scope are always explicit (the server default
 * scope is the legacy IncludedInTotal), the currency default is left to the server.
 */
export function toFinancialPlanParams(query: PlanningQuery, view: PlanningView): FinancialPlanParams {
  return {
    ...planningPeriod(query, view),
    currencyId: query.currencyId ?? undefined,
    scope: query.scope,
    walletIds: query.scope === 'Wallets' ? query.walletIds : undefined,
  };
}

/** Same request (used to skip a reload when an unrelated query param — e.g. `planId` — changes). */
export function sameFinancialPlanParams(a: FinancialPlanParams, b: FinancialPlanParams): boolean {
  return (
    a.from === b.from &&
    a.to === b.to &&
    a.currencyId === b.currencyId &&
    a.scope === b.scope &&
    (a.walletIds ?? []).join(',') === (b.walletIds ?? []).join(',')
  );
}

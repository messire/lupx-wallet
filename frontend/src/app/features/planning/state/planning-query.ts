import { ParamMap, Params } from '@angular/router';
import { FinancialPlanParams, FinancialPlanScopeKind } from '../../../data-access/reporting/financial-plan.models';
import { monthRange, shiftMonth } from '@shared/ui/date-input/calendar-date';

/** Matrix horizons in months (ADR-0017 §11). */
export const PLANNING_HORIZONS = [1, 3, 6, 12] as const;
export type PlanningHorizon = (typeof PLANNING_HORIZONS)[number];
/** Default horizon of the matrix — 3 months (ADR-0017 §11, as the old forecast). */
export const DEFAULT_PLANNING_HORIZON: PlanningHorizon = 3;

const SCOPES: readonly FinancialPlanScopeKind[] = ['IncludedInTotal', 'AllWallets', 'Wallets'];
const DEFAULT_SCOPE: FinancialPlanScopeKind = 'IncludedInTotal';
const MONTH_PATTERN = /^\d{4}-(0[1-9]|1[0-2])$/;

/**
 * Shared parameters of every «Планирование» tab, kept in the URL query (ADR-0017 §11):
 * `month=YYYY-MM`, `horizon=1|3|6|12`, `currencyId`, `scope`, `walletIds` (repeated).
 */
export interface PlanningQuery {
  /** `YYYY-MM` — the month of the Обзор and the calendar, the first month of the matrix. */
  month: string;
  horizon: PlanningHorizon;
  /** null — the server default (display currency of the primary wallet). */
  currencyId: string | null;
  scope: FinancialPlanScopeKind;
  /** Non-empty only with `scope = 'Wallets'`. */
  walletIds: string[];
}

/** Which period a tab asks for: one month (Обзор, Календарь) or `horizon` months from `month` (Финансовый план). */
export type PlanningPeriodMode = 'month' | 'horizon';

/**
 * Reads the shared params; an invalid or missing value takes its default (so an old or hand-edited link never ends in a
 * 400): month — `currentMonth`, horizon — 3, scope — IncludedInTotal. `scope=Wallets` without wallets falls back to the
 * default scope; wallets with another scope are dropped (the API rejects both).
 */
export function parsePlanningQuery(params: ParamMap, currentMonth: string): PlanningQuery {
  const month = params.get('month');
  const horizon = Number(params.get('horizon'));
  const scope = params.get('scope') as FinancialPlanScopeKind | null;
  const walletIds = [...new Set(params.getAll('walletIds').filter((id) => id.trim() !== ''))];
  const validScope = scope && SCOPES.includes(scope) && (scope !== 'Wallets' || walletIds.length > 0) ? scope : DEFAULT_SCOPE;
  return {
    month: month && MONTH_PATTERN.test(month) ? month : currentMonth,
    horizon: (PLANNING_HORIZONS as readonly number[]).includes(horizon) ? (horizon as PlanningHorizon) : DEFAULT_PLANNING_HORIZON,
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
    currencyId: query.currencyId,
    scope: query.scope === DEFAULT_SCOPE ? null : query.scope,
    walletIds: query.scope === 'Wallets' && query.walletIds.length > 0 ? query.walletIds : null,
  };
}

/** The period of a tab: the month, or `horizon` calendar months starting with it. */
export function planningPeriod(query: PlanningQuery, mode: PlanningPeriodMode): { from: string; to: string } {
  const from = monthRange(query.month).from;
  const lastMonth = mode === 'horizon' ? shiftMonth(query.month, query.horizon - 1) : query.month;
  return { from, to: monthRange(lastMonth).to };
}

/** GET /reporting/financial-plan params of the query; the period is always explicit, defaults are left to the server. */
export function toFinancialPlanParams(query: PlanningQuery, mode: PlanningPeriodMode): FinancialPlanParams {
  return {
    ...planningPeriod(query, mode),
    currencyId: query.currencyId ?? undefined,
    scope: query.scope === DEFAULT_SCOPE ? undefined : query.scope,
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

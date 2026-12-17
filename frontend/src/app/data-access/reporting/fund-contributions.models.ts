// Mirrors docs/api/openapi.yaml (Reporting: FundContributions, FundContribution — R3, ADR-0020 §4). Open contributions of
// funds in the shared projection: amounts in the account currency, computed by the backend.

import { Money } from '../../shared/money/money';
import { FinancialPlanMetricCoverage, FinancialPlanPlannedReserveStatus, FundOccurrenceStatus, FundStrategyName } from './financial-plan.models';

export interface FundContribution {
  fundId: string;
  fundName: string;
  scheduleId: string;
  scheduleKind: 'ReservePlan' | 'Strategy';
  revision: number;
  originalDate: string;
  /** The date in the projection: the original date, or asOf for an open remainder of an earlier occurrence. */
  date: string;
  strategy: FundStrategyName;
  priority: number;
  accountId: string | null;
  walletId: string | null;
  /** What is needed (Surplus — what free money allows); null — no rate. */
  required: Money | null;
  /** Already executed part of the occurrence. */
  executed: Money;
  /** The part the account's free money really covers; null — unknown. */
  covered: Money | null;
  shortfall: Money | null;
  coverage: FinancialPlanPlannedReserveStatus;
  occurrenceStatus: FundOccurrenceStatus;
  needsReconciliation: boolean;
}

/**
 * #126/#127 (critic M7): a month (yyyy-MM) where a budget item of an open saved plan is authoritative for the fund — its own
 * occurrences of that month are superseded by the item and are not offered for execution.
 */
export interface FundPlanBudgetMonth {
  fundId: string;
  month: string;
  planId: string;
  planName: string;
  kind: 'DebtRepayment' | 'GoalSaving';
}

export interface FundContributions {
  asOf: string;
  to: string;
  items: FundContribution[];
  coverage: FinancialPlanMetricCoverage;
  planBudgetMonths: FundPlanBudgetMonth[];
}

/** The budget item month that supersedes an occurrence of `fundId` originally dated `originalDate` (critic M7), or null. */
export function planBudgetMonthOf(
  months: readonly FundPlanBudgetMonth[] | null | undefined,
  fundId: string,
  originalDate: string,
): FundPlanBudgetMonth | null {
  const month = originalDate.slice(0, 7);
  return months?.find((m) => m.fundId === fundId && m.month === month) ?? null;
}

/** «по статье «Погашение долгов» плана «X»» — the short note of a superseded occurrence. */
export function planBudgetMonthLabel(month: FundPlanBudgetMonth): string {
  return `по статье «${month.kind === 'DebtRepayment' ? 'Погашение долгов' : 'Накопление на цель'}» плана «${month.planName}»`;
}

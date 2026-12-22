// Mirrors docs/api/openapi.yaml (Reporting: DailyFinance and nested schemas, ADR-0020 §3, R2). Amounts are decimal strings
// (ADR-0005) in the display currency of the primary wallet; the client computes nothing from them.

import { Money } from '../../shared/money/money';

export type DailyFinanceCoverageStatus = 'Complete' | 'Partial';

export interface DailyFinanceCoverage {
  status: DailyFinanceCoverageStatus;
  reasons: string[];
}

export interface DailyFinanceBalances {
  /** Total balance — IncludedInTotal (= total-amount actualAmount). */
  total: Money;
  totalCoverage: DailyFinanceCoverage;
  /** SpendableIncluded cash/reserved/free. */
  cash: Money;
  reserved: Money;
  free: Money;
  /** Reserves above the account balances (Σ per account). */
  deficit: Money;
  freeCoverage: DailyFinanceCoverage;
}

export interface DailyFinanceSpending {
  weekStart: string;
  monthStart: string;
  today: Money;
  week: Money;
  month: Money;
  coverage: DailyFinanceCoverage;
}

export type DailyLimitFactor = 'Trajectory' | 'FreeNow' | 'AssignedBudget';

export interface DailyFinanceDailyLimit {
  /** null — the projection is significantly incomplete. */
  amount: Money | null;
  coverage: DailyFinanceCoverage;
  limitingFactor: DailyLimitFactor | null;
  limitingDate: string | null;
  deficit: Money;
}

/**
 * R4/#114: why B of the plan applicable in the month bounds the limit or not (ADR-0024 §3–4). Conflict — open plans
 * from before #114 overlap in the month: no exact B, the limit is null.
 */
export type DailyAssignedBudgetStatus =
  | 'Applied'
  | 'NoPlan'
  | 'ScopeMismatch'
  | 'CurrencyMismatch'
  | 'NoAssignments'
  | 'Conflict';

export interface DailyFinanceAssignedBudget {
  status: DailyAssignedBudgetStatus;
  planId: string | null;
  planName: string | null;
  /** B — the remaining assigned everyday limit of the month; null — not applied or without a rate. */
  amount: Money | null;
  reasons: string[];
}

/**
 * #138: Native — the report currency (display currency of the primary wallet); Converted — another currency with every
 * amount the report counts; RateMissing — some of them have no rate to it (the numbers must not be shown).
 */
export type DailyFinanceConversionStatus = 'Native' | 'Converted' | 'RateMissing';

export interface DailyFinanceConversion {
  reportCurrencyId: string;
  status: DailyFinanceConversionStatus;
  /** RateMissing: «Нет курса USD → GBP» per lost currency. */
  reasons: string[];
}

export interface DailyFinance {
  asOf: string;
  monthEnd: string;
  daysLeft: number;
  currencyId: string;
  scope: 'SpendableIncluded';
  balances: DailyFinanceBalances;
  spending: DailyFinanceSpending;
  /** «Свободно на конец месяца». */
  freeEnd: Money;
  freeEndCoverage: DailyFinanceCoverage;
  /**
   * «Доступно до конца месяца» (остаток для жизни); null — B of the active plan applies but is unknown (no rate): the value
   * is unknown, `availableCoverage` is Partial (release blocker #99).
   */
  availableToMonthEnd: Money | null;
  availableCoverage: DailyFinanceCoverage;
  dailyLimit: DailyFinanceDailyLimit;
  /** Newest applied rate date (not after asOf) and its source. */
  ratesAsOfDate: string;
  rateSource: string;
  /** R4: B of the active saved plan. */
  assignedBudget: DailyFinanceAssignedBudget;
  /** #138: the report currency and the status of the calculation currency (`currencyId`). */
  conversion: DailyFinanceConversion;
}

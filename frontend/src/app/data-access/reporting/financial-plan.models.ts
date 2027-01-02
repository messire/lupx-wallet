// Mirrors docs/api/openapi.yaml: GET /reporting/financial-plan and the FinancialPlan* schemas (issue #58, ADR-0017).
// Amounts are decimal strings (ADR-0005); every sum is computed by the server — the client only formats it
// (ADR-0011 п. 9).

import { Money } from '../../shared/money/money';

/**
 * Wallet scope of the cash trajectory (ADR-0017 §3, ADR-0020 §3): `SpendableIncluded` — non-archived accounts of
 * non-archived wallets «в общей сумме» (the scope of the main page, the UI default); `IncludedInTotal` — legacy, the API
 * default without the param.
 */
export type FinancialPlanScopeKind = 'SpendableIncluded' | 'IncludedInTotal' | 'AllWallets' | 'Wallets';
export type FinancialPlanTimeframe = 'Past' | 'Current' | 'Future';
export type FinancialPlanDirection = 'Income' | 'Expense';
export type FinancialPlanRateBasis = 'Identity' | 'Latest' | 'Historical';
export type FinancialPlanMetric =
  | 'Schedule'
  | 'Actual'
  | 'ActualHistorical'
  | 'Forecast'
  | 'CashBalance'
  | 'ReservedBalance'
  | 'FreeBalance'
  | 'Reconciliation'
  | 'Budgets';
export type FinancialPlanCoverageStatus = 'Complete' | 'Partial' | 'Unavailable';
export type FinancialPlanScopeMembership = 'InScope' | 'OutsideScope' | 'Unassigned';
export type FinancialPlanBalanceBasis = 'HistoricalClose' | 'ProjectedClose';

/** Query of GET /reporting/financial-plan; omitted fields take the server defaults (current month, primary currency). */
export interface FinancialPlanParams {
  /** First day of the period (inclusive); set together with `to`. */
  from?: string;
  /** Last day of the period (inclusive). */
  to?: string;
  currencyId?: string;
  scope?: FinancialPlanScopeKind;
  /** Only with `scope = 'Wallets'` (non-empty). */
  walletIds?: readonly string[];
}

/** An item amount in its own currency and its valuation in the calculation currency (ADR-0017 §4). */
export interface FinancialPlanAmount {
  amount: Money;
  /** null — no rate: the item is in `exclusions` and not in the totals. */
  convertedAmount: Money | null;
  valuationDate: string | null;
  rateBasis: FinancialPlanRateBasis;
}

export interface FinancialPlanDatedAmount {
  amount: Money | null;
  date: string | null;
}

/** #142 (ADR-0031): Problem — a fixable gap; RateMissing — amounts without a rate (`exclusionIds`); Derived — a consequence of the reasons beside it; Limitation — a regular limit of the model, never a warning. */
export type FinancialPlanReasonKind = 'Problem' | 'RateMissing' | 'Derived' | 'Limitation';
/** `Metric` — the value at the end of the period; `Start` — only the value at the start. */
export type FinancialPlanReasonScope = 'Metric' | 'Start';

/** A structured reason of incomplete coverage (#142): shown by `kind`/`code`, the text is never parsed. */
export interface FinancialPlanCoverageReason {
  /** Stable code (RateMissing, LoanUnscheduled, ReserveHistoryNotStored, …); the list may grow. */
  code: string;
  kind: FinancialPlanReasonKind;
  scope: FinancialPlanReasonScope;
  text: string;
  /** `exclusions[].id` behind a RateMissing/Derived reason. */
  exclusionIds: number[];
  rateCurrencyId: string | null;
  planId: string | null;
  entryId: string | null;
  /** #160: the other side of a reserve pair without a rate (ReserveRateMissing / ReserveReleaseRateMissing); null otherwise. */
  rateToCurrencyId?: string | null;
  /** #160: the amount the missing rate leaves unvalued, in `rateCurrencyId`; null otherwise. */
  amount?: Money | null;
}

export interface FinancialPlanMetricCoverage {
  metric: FinancialPlanMetric;
  status: FinancialPlanCoverageStatus;
  reasons: string[];
  /** #142. Always sent by the server; optional only for fixtures older than the field. */
  details?: FinancialPlanCoverageReason[];
}

/** Schedule by effective / due date: assigned + overpaid = executed + remaining + cancelled. */
export interface FinancialPlanScheduleTotals {
  assignedIncome: Money;
  assignedExpense: Money;
  cancelledIncome: Money;
  cancelledExpense: Money;
  loanOverLimit: Money;
  activeIncome: Money;
  activeExpense: Money;
  /** activeIncome − activeExpense, signed. */
  netPlannedFlow: Money;
  executedIncome: Money;
  executedExpense: Money;
  overpaidIncome: Money;
  overpaidExpense: Money;
  remainingIncome: Money;
  remainingExpense: Money;
  overdueIncome: Money;
  overdueExpense: Money;
}

/** Actual cash flow by operation date in [from, min(to, asOf)]. */
export interface FinancialPlanActualTotals {
  income: Money;
  expense: Money;
  incomeHistorical: Money;
  expenseHistorical: Money;
}

export interface FinancialPlanForecastTotals {
  income: Money;
  expense: Money;
  budgetExpense: Money;
  expectedIncome: Money;
  expectedExpense: Money;
  carriedOverdueIncome: Money;
  carriedOverdueExpense: Money;
  plannedReserve: Money;
  plannedReserveShortfall: Money;
}

export interface FinancialPlanBalances {
  startBasis: FinancialPlanBalanceBasis;
  endBasis: FinancialPlanBalanceBasis;
  cashStart: Money | null;
  cashEnd: Money | null;
  reservedStart: Money | null;
  reservedEnd: Money | null;
  freeStart: Money | null;
  /** #142: why `reservedStart`/`freeStart` are null in the current period (kind Limitation) — not a coverage reason. */
  reservedStartReason?: FinancialPlanCoverageReason | null;
  freeEnd: Money | null;
  otherCashChanges: Money | null;
  minCash: FinancialPlanDatedAmount;
  minFree: FinancialPlanDatedAmount;
  firstNegativeCashDate: string | null;
  firstNegativeFreeDate: string | null;
}

export interface FinancialPlanTotals {
  schedule: FinancialPlanScheduleTotals;
  actual: FinancialPlanActualTotals;
  forecast: FinancialPlanForecastTotals;
  balances: FinancialPlanBalances;
  coverage: FinancialPlanMetricCoverage[];
}

/** A matrix row: items of a month grouped by operation type, loan or budget category. */
export interface FinancialPlanMonthRow {
  groupKind: 'OperationType' | 'Loan' | 'Budget';
  direction: FinancialPlanDirection;
  operationTypeId: string | null;
  loanId: string | null;
  expenseCategoryId: string | null;
  assigned: Money;
  executed: Money;
  remaining: Money;
  actual: Money;
  forecast: Money;
}

export interface FinancialPlanMonth {
  /** `YYYY-MM`. */
  month: string;
  from: string;
  to: string;
  timeframe: FinancialPlanTimeframe;
  totals: FinancialPlanTotals;
  rows: FinancialPlanMonthRow[];
}

export interface FinancialPlanScope {
  kind: FinancialPlanScopeKind;
  walletIds: string[];
  outsideWalletIds: string[];
  usesCurrentInclusionFlags: boolean;
}

/** Position on asOf: current balances of the scope at the latest rates. */
export interface FinancialPlanPosition {
  date: string;
  cash: Money;
  reserved: Money;
  free: Money;
}

export interface FinancialPlanExecution {
  operationId: string;
  operationDate: string | null;
  amount: FinancialPlanAmount;
  isCounted: boolean;
}

export type FinancialPlanScheduleSourceType = 'PlannedOccurrence' | 'LoanScheduleItem' | 'LoanUnscheduled';
export type FinancialPlanScheduleStatus =
  | 'Expected'
  | 'PartiallyExecuted'
  | 'Executed'
  | 'Skipped'
  | 'Overdue'
  | 'Partial'
  | 'Paid'
  | 'Cancelled'
  | 'OverLimit'
  | 'Unscheduled';
export type FinancialPlanLoanItemStatus = 'Expected' | 'Overdue' | 'Partial' | 'Paid' | 'Cancelled';

export interface FinancialPlanScheduleItem {
  sourceType: FinancialPlanScheduleSourceType;
  direction: FinancialPlanDirection;
  plannedTransactionId: string | null;
  occurrenceDate: string | null;
  loanId: string | null;
  loanName?: string | null;
  position: number | null;
  operationTypeId: string | null;
  walletId: string | null;
  scopeMembership: FinancialPlanScopeMembership;
  originalDate: string | null;
  effectiveDate: string | null;
  projectionDate: string | null;
  status: FinancialPlanScheduleStatus;
  originalStatus: FinancialPlanLoanItemStatus | null;
  isOverdue: boolean;
  planFinished: boolean;
  isMoved?: boolean;
  isAmountChanged?: boolean;
  originalAmount: FinancialPlanAmount;
  assigned: FinancialPlanAmount;
  executed: FinancialPlanAmount;
  remaining: FinancialPlanAmount;
  cancelled: FinancialPlanAmount;
  overpaid: FinancialPlanAmount;
  overLimit: FinancialPlanAmount;
  executions: FinancialPlanExecution[];
}

/** Daily schedule aggregate for the calendar (the client never sums cells itself). */
export interface FinancialPlanScheduleDay {
  date: string;
  totals: FinancialPlanScheduleTotals;
  itemCount: number;
  excludedItemCount: number;
}

export interface FinancialPlanSchedulePlanTotals {
  plannedTransactionId: string;
  totals: FinancialPlanScheduleTotals;
  excludedItemCount: number;
}

export interface FinancialPlanUndatedLoanObligation {
  loanId: string;
  loanName: string;
  unscheduled: FinancialPlanAmount;
  unscheduledPaid: FinancialPlanAmount;
  unscheduledRemaining: FinancialPlanAmount;
  overpaid: FinancialPlanAmount;
}

export interface FinancialPlanScheduled {
  items: FinancialPlanScheduleItem[];
  days: FinancialPlanScheduleDay[];
  byPlan: FinancialPlanSchedulePlanTotals[];
  outsideScope: FinancialPlanScheduleTotals;
  unassigned: FinancialPlanScheduleTotals;
  undatedLoanObligations: FinancialPlanUndatedLoanObligation[];
}

export interface FinancialPlanActualItem {
  operationId: string;
  kind: FinancialPlanDirection;
  operationTypeId: string | null;
  operationDate: string;
  walletId: string;
  amount: FinancialPlanAmount;
  amountHistorical: FinancialPlanAmount;
  plannedTransactionId: string | null;
  occurrenceDate: string | null;
  loanId: string | null;
  fundId: string | null;
}

export interface FinancialPlanActual {
  items: FinancialPlanActualItem[];
}

export type FinancialPlanReserveReleaseStatus = 'NotLinked' | 'Released' | 'UnknownSource';

export interface FinancialPlanReserveRelease {
  fundId: string;
  accountId: string;
  amount: FinancialPlanAmount;
  /** #160: the released reserve position and the nominal released in its currency. */
  allocationId?: string | null;
  positionAmount?: Money | null;
}

/** #160: a reserve pair without a rate and the unvalued amount in `fromCurrencyId` (ADR-0032 §3–§4). */
export interface ReserveMissingRate {
  fromCurrencyId: string;
  toCurrencyId: string;
  amount: Money;
  walletId: string | null;
}

export interface FinancialPlanForecastMovement {
  sourceType: 'PlannedOccurrence' | 'LoanScheduleItem';
  direction: FinancialPlanDirection;
  plannedTransactionId: string | null;
  occurrenceDate: string | null;
  loanId: string | null;
  position: number | null;
  /** Plan occurrence type (null for a loan schedule item); present for overdue occurrences outside the period too. */
  operationTypeId: string | null;
  walletId: string | null;
  scopeMembership: 'InScope' | 'Unassigned';
  originalDate: string;
  effectiveDate: string;
  projectionDate: string;
  isOverdue: boolean;
  amount: FinancialPlanAmount;
  reserveRelease: {
    status: FinancialPlanReserveReleaseStatus;
    releases: FinancialPlanReserveRelease[];
    /** #160: pairs without a rate of this release — an incomplete estimate, the reserve is not released. */
    missingRates?: ReserveMissingRate[];
  };
}

export interface FinancialPlanForecastDay {
  date: string;
  inflow: Money;
  outflow: Money;
  budgetOutflow: Money;
  plannedReserve: Money;
  cashClose: Money;
  reservedClose: Money;
  freeClose: Money;
  isCashNegative: boolean;
  isFreeNegative: boolean;
}

export interface FinancialPlanForecast {
  startDate: string | null;
  movements: FinancialPlanForecastMovement[];
  days: FinancialPlanForecastDay[];
}

export interface FinancialPlanFundReserve {
  fundId: string;
  name: string;
  linkedLoanId: string | null;
  target: FinancialPlanAmount;
  remainingToTarget: FinancialPlanAmount;
  reserved: FinancialPlanAmount;
  reservedInScope: Money | null;
}

export interface FinancialPlanUncertainRelease {
  loanId: string;
  position: number;
  projectionDate: string;
  fundIds: string[];
  potentialRelease: Money;
}

/** #126/#127: a monthly estimate of a plan item contribution without an account. #139: the only status (no fund schedules). */
export type FinancialPlanPlannedReserveStatus = 'Estimated';

/** A contribution of a budget item of a saved plan (DebtRepayment/GoalSaving) in the forecast — #139: the only planned reserve. */
export interface FinancialPlanPlannedReserve {
  /** The plan item id. */
  reservePlanId: string;
  fundId: string;
  fundName: string;
  /** Always null — a monthly estimate without an account. */
  accountId: string | null;
  walletId: string | null;
  date: string;
  amount: FinancialPlanAmount;
  reserved: Money | null;
  shortfall: Money | null;
  status: FinancialPlanPlannedReserveStatus;
  originalDate: string;
  strategy: 'PlanBudget';
  priority: number;
}

export interface FinancialPlanReserves {
  available: boolean;
  funds: FinancialPlanFundReserve[];
  plannedReserves: FinancialPlanPlannedReserve[];
  uncertainReleases: FinancialPlanUncertainRelease[];
  reserveNotReleasedAssumption: boolean;
}

export interface FinancialPlanBudgetCategory {
  expenseCategoryId: string;
  name: string;
  limit: Money;
  actual: Money;
  remaining: Money;
  remainingPlannedExpense: Money | null;
  isOverspent: boolean;
  isPlanAboveRemaining: boolean;
  estimate: Money | null;
  estimateFrom: string | null;
  estimateTo: string | null;
  estimateInForecast: boolean;
  /** Owner's rule for the «Бюджеты» tab: max(0, limit − actual); planned expenses are not subtracted (unlike estimate). */
  remainingToSpend: Money;
  /** remainingToSpend / remainingDays, unrounded decimal; null for a past month. */
  remainingPerDay: Money | null;
  /** Days left in the month from asOf inclusive (a future month — all its days); null for a past month. */
  remainingDays: number | null;
}

export interface FinancialPlanBudget {
  budgetId: string;
  currencyId: string;
  categories: FinancialPlanBudgetCategory[];
  unbudgetedActual: Money;
  excludedOperationCount: number;
}

export interface FinancialPlanBudgets {
  months: { month: string; budgets: FinancialPlanBudget[] }[];
}

export type FinancialPlanReconciliationKind =
  | 'TransfersAcrossScope'
  | 'TransferConversionDifference'
  | 'DeltaAdjustments'
  | 'StatedBalanceCorrections'
  | 'OpeningBalancesOfNewAccounts'
  | 'PostingValuationDifference'
  | 'Revaluation'
  | 'Unexplained';

export interface FinancialPlanReconciliationLine {
  kind: FinancialPlanReconciliationKind;
  /** Signed, in the calculation currency (historical basis). */
  amount: Money;
  operationIds: string[];
  accountIds: string[];
}

export interface FinancialPlanReconciliation {
  from: string;
  to: string;
  opening: Money;
  closing: Money;
  income: Money;
  expense: Money;
  lines: FinancialPlanReconciliationLine[];
}

export type FinancialPlanExclusionSourceType =
  | 'Account'
  | 'PlannedOccurrence'
  | 'LoanScheduleItem'
  | 'LoanUnscheduled'
  | 'Operation'
  | 'FundAllocation'
  | 'BudgetPlannedExpense'
  | 'BudgetEstimate'
  | 'FundReservePlan';

/** The pair without a rate (#142): `Latest` — the last known rate, `date` null (no date is invented); `Historical` — the rate on `date`. */
export interface FinancialPlanMissingRate {
  fromCurrencyId: string;
  toCurrencyId: string;
  basis: 'Latest' | 'Historical';
  date: string | null;
}

/** An item left out of the totals (no rate etc.) with its source amount — the missing sum is not zero. */
export interface FinancialPlanExclusion {
  /** #142: number of the exclusion in the answer (from 1), referenced by `coverage.details[].exclusionIds`. Optional only for old fixtures. */
  id?: number;
  reasonCode?: 'RateMissing';
  rate?: FinancialPlanMissingRate;
  sourceType: FinancialPlanExclusionSourceType;
  budgetId?: string | null;
  expenseCategoryId?: string | null;
  reservePlanId?: string | null;
  walletId?: string | null;
  accountId?: string | null;
  plannedTransactionId?: string | null;
  occurrenceDate?: string | null;
  loanId?: string | null;
  position?: number | null;
  operationId?: string | null;
  fundId?: string | null;
  amount: Money;
  valuationDate: string | null;
  reason: string;
  metrics: FinancialPlanMetric[];
}

export interface FinancialPlanAppliedRate {
  fromCurrencyId: string;
  toCurrencyId: string;
  rate: string;
  rateDate: string;
  basis: 'Latest' | 'Historical';
  source: string;
}

/**
 * Actual of the period by a node of the operation type tree (ADR-0018 §2): `own` — the node's own operations, `branch`
 * — the node and all its descendants, each operation once. Only nodes with a non-zero `branch`; the tree is the current
 * reference (`parentId`).
 */
export interface FinancialPlanTypeBranch {
  operationTypeId: string;
  parentId: string | null;
  direction: 'Income' | 'Expense';
  own: Money;
  branch: Money;
}

/** GET /reporting/financial-plan — read model FinancialPlanProjection (ADR-0017). */
export interface FinancialPlan {
  asOf: string;
  from: string;
  to: string;
  timeframe: FinancialPlanTimeframe;
  currencyId: string;
  scope: FinancialPlanScope;
  position: FinancialPlanPosition;
  totals: FinancialPlanTotals;
  months: FinancialPlanMonth[];
  scheduled: FinancialPlanScheduled;
  actual: FinancialPlanActual;
  forecast: FinancialPlanForecast;
  reserves: FinancialPlanReserves;
  budgets: FinancialPlanBudgets;
  reconciliation: FinancialPlanReconciliation | null;
  exclusions: FinancialPlanExclusion[];
  latestRatesAsOfDate: string;
  rateSource: string;
  rates: FinancialPlanAppliedRate[];
  assumptions: string[];
  /** ADR-0018 §2 (issue #65). Always sent by the server; optional only for fixtures older than the field. */
  typeBranches?: FinancialPlanTypeBranch[];
}

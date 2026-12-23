import { FinancialPlanCoverageReason, FinancialPlanExclusion } from '../reporting/financial-plan.models';

// Mirrors docs/api/openapi.yaml (Planning: SavedFinancialPlan* schemas; Reporting: SavedFinancialPlanExpansion, ADR-0020 §5,
// R4). Amounts are decimal strings (ADR-0005) in the plan currency; the client computes nothing from them.

/** #114: a plan is open (applies at once) or archived; there is no draft and no activation. */
export type SavedPlanStatus = 'Open' | 'Archived';
/** Statuses a stored snapshot may carry: approved before #114 (Draft/Active) or recorded after it. */
export type SavedPlanSnapshotStatus = 'Draft' | 'Active' | SavedPlanStatus;
export type SavedPlanHistoryKind = 'Approved' | 'Change';
export type SavedPlanHistoryAction = 'Created' | 'ParametersChanged' | 'TemplateChanged' | 'MonthChanged' | 'Archived';
export type SavedPlanScope = 'SpendableIncluded' | 'IncludedInTotal';
/**
 * #126/#127 (ADR-0027): DebtRepayment — the shared monthly budget over the debt queue (own stable key, one a month);
 * GoalSaving — a monthly saving for a Goal fund (sourceId = the fund). Both carry their own amount and currency.
 */
export type SavedPlanEntryKind = 'PlannedTransaction' | 'Loan' | 'Fund' | 'BudgetCategory' | 'Everyday' | 'DebtRepayment' | 'GoalSaving';

/** The plan items with their own amount and currency (#126/#127). */
export const FUND_BUDGET_KINDS: readonly SavedPlanEntryKind[] = ['DebtRepayment', 'GoalSaving'];

export interface SavedPlanEntry {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string | null;
  amount: string | null;
  operationTypeIds: string[];
  excluded: boolean;
  /**
   * #126/#127: the currency of a DebtRepayment/GoalSaving amount. #143: of a category limit (BudgetCategory) — only an amount
   * carried over from a monthly budget in another currency without a rate; null — the plan currency.
   */
  currencyId?: string | null;
}

export interface SavedPlanEntryWrite {
  kind: SavedPlanEntryKind;
  /** A link: the source id; Everyday: the key of an existing assignment, none — a new one. */
  sourceId?: string | null;
  name?: string | null;
  amount?: string | null;
  operationTypeIds?: string[] | null;
  excluded?: boolean | null;
  /** #126/#127: required for DebtRepayment/GoalSaving. #143: BudgetCategory — only as stored (an amount carried over without a rate). */
  currencyId?: string | null;
}

export interface SavedPlanMonth {
  /** yyyy-MM. */
  month: string;
  closed: boolean;
  hasOverride: boolean;
  entries: SavedPlanEntry[];
}

/** A record of the automatic history (#114); Approved — a revision approved before #114. */
export interface SavedPlanHistoryHeader {
  number: number;
  kind: SavedPlanHistoryKind;
  action: SavedPlanHistoryAction | null;
  recordedAt: string;
  asOf: string;
  planVersion: number | null;
}

/** Another open plan of the same scope over the months of this plan (only data from before #114). */
export interface SavedPlanOverlap {
  planId: string;
  name: string;
  from: string;
  to: string;
  months: string[];
}

export interface SavedPlan {
  id: string;
  name: string;
  from: string;
  to: string;
  currencyId: string;
  scope: SavedPlanScope;
  status: SavedPlanStatus;
  /** Optimistic concurrency token — sent with every command. */
  version: number;
  /** The number of the latest history record. */
  latestRevision: number;
  archivedAt: string | null;
  createdAt: string;
  updatedAt: string;
  /** yyyy-MM: the month a template edit takes effect from. */
  editFrom: string;
  isEmpty: boolean;
  /** Period, currency and scope can still change (an empty plan without closed months and without entries in its history). */
  parametersEditable: boolean;
  template: SavedPlanEntry[];
  overrides: SavedPlanMonth[];
  months: SavedPlanMonth[];
  /** Empty in the list of plans. */
  history: SavedPlanHistoryHeader[];
  overlaps: SavedPlanOverlap[];
}

export interface SavedPlanCreateRequest {
  name: string;
  from: string;
  to: string;
  currencyId: string;
  scope?: SavedPlanScope | null;
}

export interface SavedPlanUpdateRequest {
  version: number;
  name?: string | null;
  from?: string | null;
  to?: string | null;
  currencyId?: string | null;
  scope?: SavedPlanScope | null;
}

/** Unknown (release blocker #98): a deleted planned transaction — neither income nor an assignment. */
export type SavedPlanItemDirection = 'Income' | 'Expense' | 'Reserve' | 'Limit' | 'Unknown';

/** Release blocker #98: the limit of the month an item is inside of (its amount is part of the limit's, not added to the month). */
export interface SavedPlanItemRef {
  kind: 'Everyday' | 'BudgetCategory';
  sourceId: string;
}
/** #143: NoAmount — a category limit without an amount in the month; NoBudget — only in revisions stored before #143. */
export type SavedPlanItemStatus = 'Ok' | 'Unavailable' | 'RateMissing' | 'OutsideScope' | 'NoAmount' | 'NoBudget' | 'Conflict' | 'NotForecast';

export interface SavedPlanExpansionItem {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string;
  direction: SavedPlanItemDirection;
  amount: string | null;
  status: SavedPlanItemStatus;
  reason: string | null;
  includedIn?: SavedPlanItemRef | null;
}

export interface SavedPlanExpansionMonth {
  month: string;
  closed: boolean;
  income: string | null;
  assigned: string | null;
  /** income − assigned, may be negative; not cash/free. */
  unallocated: string | null;
  items: SavedPlanExpansionItem[];
}

export interface SavedPlanExpansion {
  asOf: string;
  currencyId: string;
  ratesAsOfDate: string;
  rateSource: string;
  coverage: { status: 'Complete' | 'Partial' | 'Unavailable'; reasons: string[] };
  months: SavedPlanExpansionMonth[];
}

/** An entry of a history record with the context of its source at the time of the record (#116). */
export interface SavedPlanRevisionEntry extends SavedPlanEntry {
  /** Why the source was unavailable then; null — available or not recorded. */
  unavailableReason: string | null;
  /** Income/Expense of a planned transaction; null — not recorded or another kind. */
  direction: 'Income' | 'Expense' | null;
}

export interface SavedPlanRevisionMonth extends Omit<SavedPlanMonth, 'entries'> {
  entries: SavedPlanRevisionEntry[];
}

export interface SavedPlanRevision {
  financialPlanId: string;
  number: number;
  kind: SavedPlanHistoryKind;
  action: SavedPlanHistoryAction | null;
  planVersion: number | null;
  recordedAt: string;
  approvedAt: string | null;
  asOf: string;
  parameters: {
    name: string;
    from: string;
    to: string;
    currencyId: string;
    scope: SavedPlanScope;
    status: SavedPlanSnapshotStatus;
    version: number;
    months: SavedPlanRevisionMonth[];
  };
  /** Change only: what changed in the plan itself (shape depends on the action). */
  changes: Record<string, unknown> | null;
  /** Approved only. */
  expansion: SavedPlanExpansion | null;
}

// ---- R5 (issue #81, #115): the plan/fact matrix against the current version (Reporting, SavedFinancialPlanMatrix) ----

/** Why a value of SavedPlanMatrixAmounts is null (ADR-0025 §1); null — the value is known. */
export type SavedPlanMatrixReason =
  | 'FutureMonth'
  | 'NoPlannedAmount'
  | 'IntentUnknown'
  | 'RateMissing'
  | 'SourceUnavailable'
  | 'Conflict'
  | 'Partial'
  | 'Period'
  | 'NoClosedMonths';

export interface SavedPlanMatrixUnavailable {
  planned: SavedPlanMatrixReason | null;
  actual: SavedPlanMatrixReason | null;
  remaining: SavedPlanMatrixReason | null;
  deviation: SavedPlanMatrixReason | null;
  forecast: SavedPlanMatrixReason | null;
  forecastDeviation: SavedPlanMatrixReason | null;
}

/** planned — intent of the current version; actual — fact; remaining = planned − actual; deviation = actual − planned; forecast — fact + still expected; forecastDeviation = forecast − planned. */
export interface SavedPlanMatrixAmounts {
  planned: string | null;
  actual: string | null;
  remaining: string | null;
  deviation: string | null;
  forecast: string | null;
  forecastDeviation: string | null;
  unavailable: SavedPlanMatrixUnavailable;
  /**
   * Fact and forecast of the rows without a plan of a sum (groups, months, totals; null on an item or an off-plan line): the
   * planned-based values are over the comparable rows only — deviation = (actual − withoutPlan.actual) − planned.
   */
  withoutPlan: SavedPlanMatrixWithoutPlan | null;
}

export interface SavedPlanMatrixWithoutPlan {
  actual: string | null;
  forecast: string | null;
  unavailable: { actual: SavedPlanMatrixReason | null; forecast: SavedPlanMatrixReason | null };
}

export interface SavedPlanMatrixBalance {
  cash: string | null;
  reserved: string | null;
  free: string | null;
}

export interface SavedPlanMatrixDatedAmount {
  amount: string | null;
  date: string | null;
}

export type SavedPlanMatrixDetailType = 'Scheduled' | 'Execution' | 'Forecast' | 'Limit' | 'Planned' | 'Estimate' | 'Intent';

export interface SavedPlanMatrixDetail {
  type: SavedPlanMatrixDetailType;
  date: string | null;
  amount: string | null;
  status: string | null;
  operationId: string | null;
  label: string | null;
}

export type SavedPlanMatrixItemStatus = Exclude<SavedPlanItemStatus, 'NotForecast' | 'NoAmount' | 'NoBudget'> | 'Excluded';

export type SavedPlanMatrixGroupName = 'Income' | 'Payments' | 'Everyday' | 'Goals' | 'Unknown';

export interface SavedPlanMatrixItem {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string;
  direction: SavedPlanItemDirection;
  group: SavedPlanMatrixGroupName;
  amounts: SavedPlanMatrixAmounts;
  /** The effective assignment of the forecast and «Нераспределено» (not the planned amount). */
  effectiveAssigned: string | null;
  status: SavedPlanMatrixItemStatus;
  reason: string | null;
  details: SavedPlanMatrixDetail[];
  /** Inside this limit of the month: shown, but not added to the month sums (release blocker #98). */
  includedIn: SavedPlanItemRef | null;
  hasOverride: boolean;
  excluded: boolean;
  closed: boolean;
  /** #126/#127: the breakdown of a DebtRepayment/GoalSaving item of the month; null for the other kinds. */
  fundBudget?: SavedPlanMatrixFundBudget | null;
}

export type SavedPlanFundBudgetAllocationStatus = 'Allocated' | 'Covered' | 'AlreadyCovered' | 'Repaid' | 'NotReached' | 'RateMissing';

/** #126: the part of a budget item one fund got (item currency) and what is left to provide after it (fund currency). */
export interface SavedPlanMatrixFundBudgetAllocation {
  fundId: string;
  name: string;
  priority: number;
  fundCurrencyId: string;
  amount: string | null;
  amountInFundCurrency: string | null;
  leftToProvide: string | null;
  status: SavedPlanFundBudgetAllocationStatus;
}

/**
 * #126/#127: a budget item of a month in its own currency: planned, actual contributions, distributed by the forecast, the
 * unallocated rest (free money; null — no rate), the allocations in queue order, the actual returns of the debts (plan currency,
 * never added to the contributions) and the warnings. All server values — the client computes nothing.
 */
export interface SavedPlanMatrixFundBudget {
  currencyId: string;
  planned: string;
  actual: string | null;
  distributed: string | null;
  unallocated: string | null;
  status: 'Ok' | 'Closed' | 'Skipped' | 'NoTargets' | 'RateMissing' | 'OutsideRange';
  allocations: SavedPlanMatrixFundBudgetAllocation[];
  repaid: string | null;
  warnings: string[];
}

/** #126: one debt of the queue with its coverage forecast (fund currency). No repayment date: a debt has no schedule. */
export interface DebtForecast {
  fundId: string;
  name: string;
  priority: number;
  currencyId: string;
  remaining: string;
  /** null — a reserve of the debt has an account without a rate: unknown, never 0 (critic M1). */
  leftToProvide: string | null;
  /** yyyy-MM; null — already covered, beyond the horizon or no rate. */
  coveredMonth: string | null;
  beyondHorizon: boolean;
  rateMissing: boolean;
  targetDate: string | null;
  overdue: boolean;
  overdueRisk: boolean;
  status: 'Repaid' | 'Covered' | 'Forecast' | 'BeyondHorizon' | 'RateMissing';
}

export interface SavedPlanMatrixCoverage {
  status: 'Complete' | 'Partial' | 'Unavailable';
  reasons: string[];
  /** #142 (ADR-0031): structured reasons; optional only for fixtures older than the field. */
  details?: FinancialPlanCoverageReason[];
}

export interface SavedPlanMatrixGroup {
  group: SavedPlanMatrixGroupName;
  amounts: SavedPlanMatrixAmounts;
  effectiveAssigned: string | null;
}

export interface SavedPlanMatrixOffPlanLine {
  amounts: SavedPlanMatrixAmounts;
  details: SavedPlanMatrixDetail[];
}

export interface SavedPlanMatrixReconciliation {
  actualIncome: string | null;
  actualExpense: string | null;
  status: 'Complete' | 'Partial' | 'Unavailable';
  reasons: string[];
  reserveOutsidePlan: { amount: string | null; details: SavedPlanMatrixDetail[] };
}

export interface SavedPlanMatrixMonth {
  /** yyyy-MM. */
  month: string;
  timeframe: 'Past' | 'Current' | 'Future';
  closed: boolean;
  actualAsOf: string | null;
  opening: SavedPlanMatrixBalance;
  closing: SavedPlanMatrixBalance;
  income: SavedPlanMatrixAmounts;
  expense: SavedPlanMatrixAmounts;
  reserve: SavedPlanMatrixAmounts;
  groups: SavedPlanMatrixGroup[];
  offPlan: { income: SavedPlanMatrixOffPlanLine; expense: SavedPlanMatrixOffPlanLine };
  effectiveAssigned: string | null;
  /** income.planned − effectiveAssigned; not cash/free. */
  unallocated: string | null;
  factIncome: string;
  factExpense: string;
  reconciliation: SavedPlanMatrixReconciliation;
  minCash: SavedPlanMatrixDatedAmount;
  minFree: SavedPlanMatrixDatedAmount;
  firstNegativeCashDate: string | null;
  firstNegativeFreeDate: string | null;
  deficit: string | null;
  reserveShortfall: string;
  coverage: SavedPlanMatrixCoverage;
  /** #142: completeness of `closing.free` itself (FreeBalance of the month) — the month `coverage` is not carried onto it. */
  closingFreeCoverage?: SavedPlanMatrixCoverage;
  items: SavedPlanMatrixItem[];
}

export interface SavedPlanMatrixClosedMonths {
  count: number;
  income: string | null;
  expense: string | null;
  reserve: string | null;
  status: 'Complete' | 'Partial' | 'NotApplicable';
  reasons: string[];
  unavailable: { income: SavedPlanMatrixReason | null; expense: SavedPlanMatrixReason | null; reserve: SavedPlanMatrixReason | null };
}

export interface SavedPlanMatrixTotals {
  income: SavedPlanMatrixAmounts;
  expense: SavedPlanMatrixAmounts;
  reserve: SavedPlanMatrixAmounts;
  groups: SavedPlanMatrixGroup[];
  effectiveAssigned: string | null;
  unallocated: string | null;
  factIncome: string;
  factExpense: string;
  closedMonths: SavedPlanMatrixClosedMonths;
  currentMonth: { month: string; actualAsOf: string } | null;
  opening: SavedPlanMatrixBalance;
  closing: SavedPlanMatrixBalance;
  minFree: SavedPlanMatrixDatedAmount;
  firstNegativeCashDate: string | null;
  firstNegativeFreeDate: string | null;
  deficit: string | null;
  reserveShortfall: string;
}

export type SavedPlanMatrixEditActionName =
  | 'EditEverydayAmount'
  | 'EditOccurrenceAmount'
  | 'EditAmountFrom'
  | 'EditLimitAmount'
  | 'EditItemAmount'
  | 'OpenSource'
  | 'None';

export interface SavedPlanMatrixEditAction {
  action: SavedPlanMatrixEditActionName;
  reason: string | null;
  /**
   * The currency of the source's own amount (planned transaction), when known: `Edit*` only in the plan
   * currency; another one — `OpenSource` with the reason (review S5, C3). Null — Everyday, fund, loan or unknown.
   */
  sourceCurrencyId?: string | null;
}

/** An editor row (#116): one per entry of the plan over the period. */
export interface SavedPlanMatrixRow {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string;
  group: SavedPlanMatrixGroupName;
  direction: SavedPlanItemDirection;
  necessary: boolean;
  secondaryLabel: string | null;
  unavailableReason: string | null;
  template: { state: 'Amount' | 'BySchedule' | 'NoAmount' | 'Unknown'; amount: string | null };
  editAction: { template: SavedPlanMatrixEditAction; month: SavedPlanMatrixEditAction };
}

export interface SavedPlanMatrixApplicability {
  /** yyyy-MM. */
  month: string;
  status: 'Applied' | 'Conflict' | 'Archived';
  conflictingPlans: { planId: string; name: string }[];
}

export type SavedPlanMainPageStatus =
  | 'Comparable'
  | 'MonthNotCovered'
  | 'NoPrimaryWallet'
  | 'ScopeMismatch'
  | 'CurrencyMismatch'
  | 'Conflict'
  | 'Archived';

export interface SavedPlanMatrixMainPage {
  status: SavedPlanMainPageStatus;
  month: string | null;
  matrixFreeEnd: string | null;
  freeEnd: string | null;
  availableToMonthEnd: string | null;
  currencyId: string | null;
  matches: boolean | null;
  reason: string | null;
}

export interface SavedPlanMatrix {
  planId: string;
  name: string;
  status: SavedPlanStatus;
  asOf: string;
  from: string;
  to: string;
  currencyId: string;
  scope: SavedPlanScope;
  ratesAsOfDate: string;
  rateSource: string;
  isEmpty: boolean;
  coverage: SavedPlanMatrixCoverage;
  /** #142: amounts left out of the projection for the lack of a rate, referenced by `details[].exclusionIds`. */
  exclusions?: FinancialPlanExclusion[];
  months: SavedPlanMatrixMonth[];
  totals: SavedPlanMatrixTotals;
  rows: SavedPlanMatrixRow[];
  applicability: SavedPlanMatrixApplicability[];
  mainPage: SavedPlanMatrixMainPage;
  /** #126: the debt queue with its coverage forecast over the plan period; empty without a DebtRepayment item. */
  debtQueue?: DebtForecast[];
}

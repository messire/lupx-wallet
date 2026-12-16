// Mirrors docs/api/openapi.yaml (Planning: SavedFinancialPlan* schemas; Reporting: SavedFinancialPlanExpansion, ADR-0020 §5,
// R4). Amounts are decimal strings (ADR-0005) in the plan currency; the client computes nothing from them.

/** #114: a plan is open (applies at once) or archived; there is no draft and no activation. */
export type SavedPlanStatus = 'Open' | 'Archived';
/** Statuses a stored snapshot may carry: approved before #114 (Draft/Active) or recorded after it. */
export type SavedPlanSnapshotStatus = 'Draft' | 'Active' | SavedPlanStatus;
export type SavedPlanHistoryKind = 'Approved' | 'Change';
export type SavedPlanHistoryAction = 'Created' | 'ParametersChanged' | 'TemplateChanged' | 'MonthChanged' | 'Archived';
export type SavedPlanScope = 'SpendableIncluded' | 'IncludedInTotal';
export type SavedPlanEntryKind = 'PlannedTransaction' | 'Loan' | 'Fund' | 'BudgetCategory' | 'Everyday';

export interface SavedPlanEntry {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string | null;
  amount: string | null;
  operationTypeIds: string[];
  excluded: boolean;
}

export interface SavedPlanEntryWrite {
  kind: SavedPlanEntryKind;
  /** A link: the source id; Everyday: the key of an existing assignment, none — a new one. */
  sourceId?: string | null;
  name?: string | null;
  amount?: string | null;
  operationTypeIds?: string[] | null;
  excluded?: boolean | null;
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
export type SavedPlanItemStatus = 'Ok' | 'Unavailable' | 'RateMissing' | 'OutsideScope' | 'NoBudget' | 'Conflict' | 'NotForecast';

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
    months: SavedPlanMonth[];
  };
  /** Change only: what changed in the plan itself (shape depends on the action). */
  changes: Record<string, unknown> | null;
  /** Approved only. */
  expansion: SavedPlanExpansion | null;
}

// ---- R5 (issue #81): the plan/fact matrix (Reporting, SavedFinancialPlanMatrix) ----

/** baseline — revision; planned — working plan; actual — fact; remaining = planned − actual; forecast — fact + expected; deviation = forecast − baseline. */
export interface SavedPlanMatrixAmounts {
  baseline: string | null;
  planned: string | null;
  actual: string | null;
  remaining: string | null;
  forecast: string | null;
  deviation: string | null;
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

export type SavedPlanMatrixDetailType = 'Scheduled' | 'Execution' | 'Forecast' | 'Limit' | 'Planned' | 'Estimate';

export interface SavedPlanMatrixDetail {
  type: SavedPlanMatrixDetailType;
  date: string | null;
  amount: string | null;
  status: string | null;
  operationId: string | null;
}

export type SavedPlanMatrixItemStatus = SavedPlanItemStatus | 'NotInPlan';

export interface SavedPlanMatrixItem {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string;
  direction: SavedPlanItemDirection;
  amounts: SavedPlanMatrixAmounts;
  status: SavedPlanMatrixItemStatus;
  reason: string | null;
  details: SavedPlanMatrixDetail[];
  /** Inside this limit of the month: shown, but not added to the month sums (release blocker #98). */
  includedIn?: SavedPlanItemRef | null;
}

export interface SavedPlanMatrixCoverage {
  status: 'Complete' | 'Partial' | 'Unavailable';
  reasons: string[];
}

export interface SavedPlanMatrixMonth {
  /** yyyy-MM. */
  month: string;
  timeframe: 'Past' | 'Current' | 'Future';
  closed: boolean;
  opening: SavedPlanMatrixBalance;
  closing: SavedPlanMatrixBalance;
  income: SavedPlanMatrixAmounts;
  assigned: SavedPlanMatrixAmounts;
  unallocatedBaseline: string | null;
  /** Income − assigned of the working plan; not cash/free. */
  unallocated: string | null;
  factIncome: string;
  factExpense: string;
  minCash: SavedPlanMatrixDatedAmount;
  minFree: SavedPlanMatrixDatedAmount;
  firstNegativeCashDate: string | null;
  firstNegativeFreeDate: string | null;
  deficit: string | null;
  reserveShortfall: string;
  coverage: SavedPlanMatrixCoverage;
  items: SavedPlanMatrixItem[];
}

export interface SavedPlanMatrixTotals {
  income: SavedPlanMatrixAmounts;
  assigned: SavedPlanMatrixAmounts;
  unallocatedBaseline: string | null;
  unallocated: string | null;
  factIncome: string;
  factExpense: string;
  opening: SavedPlanMatrixBalance;
  closing: SavedPlanMatrixBalance;
  minFree: SavedPlanMatrixDatedAmount;
  firstNegativeCashDate: string | null;
  firstNegativeFreeDate: string | null;
  deficit: string | null;
  reserveShortfall: string;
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
  baseline: { number: number; approvedAt: string; asOf: string; ratesAsOfDate: string } | null;
  coverage: SavedPlanMatrixCoverage;
  months: SavedPlanMatrixMonth[];
  totals: SavedPlanMatrixTotals;
  mainPage: SavedPlanMatrixMainPage;
}

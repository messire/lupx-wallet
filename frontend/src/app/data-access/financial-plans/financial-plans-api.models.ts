// Mirrors docs/api/openapi.yaml (Planning: SavedFinancialPlan* schemas; Reporting: SavedFinancialPlanExpansion, ADR-0020 §5,
// R4). Amounts are decimal strings (ADR-0005) in the plan currency; the client computes nothing from them.

export type SavedPlanStatus = 'Draft' | 'Active' | 'Archived';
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

export interface SavedPlanRevisionHeader {
  number: number;
  approvedAt: string;
  asOf: string;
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
  latestRevision: number;
  activatedAt: string | null;
  archivedAt: string | null;
  createdAt: string;
  updatedAt: string;
  /** yyyy-MM: the month a template edit takes effect from. */
  editFrom: string;
  template: SavedPlanEntry[];
  overrides: SavedPlanMonth[];
  months: SavedPlanMonth[];
  revisions: SavedPlanRevisionHeader[];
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

export type SavedPlanItemDirection = 'Income' | 'Expense' | 'Reserve' | 'Limit';
export type SavedPlanItemStatus = 'Ok' | 'Unavailable' | 'RateMissing' | 'OutsideScope' | 'NoBudget' | 'Conflict' | 'NotForecast';

export interface SavedPlanExpansionItem {
  kind: SavedPlanEntryKind;
  sourceId: string;
  name: string;
  direction: SavedPlanItemDirection;
  amount: string | null;
  status: SavedPlanItemStatus;
  reason: string | null;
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
  approvedAt: string;
  asOf: string;
  parameters: {
    name: string;
    from: string;
    to: string;
    currencyId: string;
    scope: SavedPlanScope;
    status: SavedPlanStatus;
    version: number;
    months: SavedPlanMonth[];
  };
  expansion: SavedPlanExpansion;
}

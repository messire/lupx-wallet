/**
 * Spending plans (issue #67, ADR-0019): the plan parameters of the Planning module and the pacing read model of
 * Reporting. Contract — docs/api/openapi.yaml («Планы расходов»), docs/PROGRESS.md «ПЛАН: issue #67».
 *
 * Money is a decimal string without rounding (ADR-0005), dates are `yyyy-MM-dd` (calendar days; «today» is the business date, ADR-0020 §1).
 * The client computes nothing financial: every limit, deviation and remainder comes from the server, the UI formats it.
 */

/** Computed status (ADR-0019 §8): `Future` — starts after today, `Completed` — ended or finished early. */
export type SpendingPlanStatus = 'Future' | 'Active' | 'Completed';

/** A value is `Partial` when some fact or account had no exchange rate and was left out (ADR-0019 §5). */
export type SpendingPlanCoverage = 'Complete' | 'Partial';

/** State of a plan day relative to today (ADR-0019 §6). */
export type SpendingPlanDayState = 'Completed' | 'Current' | 'Future';

/** Parameters of a plan (`SpendingPlanResponse`). Empty `walletIds` — all wallets, empty `operationTypeIds` — all expenses. */
export interface SpendingPlan {
  readonly id: string;
  readonly name: string;
  readonly currencyId: string;
  readonly amount: string;
  readonly startDate: string;
  readonly endDate: string;
  /** Set when the plan was finished early (`finishedOn = asOf` of the finish). */
  readonly finishedOn: string | null;
  readonly walletIds: readonly string[];
  readonly operationTypeIds: readonly string[];
  readonly status: SpendingPlanStatus;
  readonly createdAt: string;
  readonly updatedAt: string;
}

/** POST /spending-plans. Dates — both or none (none: today … end of the month, computed and stored by the server). */
export interface SpendingPlanCreateRequest {
  readonly name: string;
  readonly currencyId: string;
  readonly amount: string;
  readonly startDate?: string;
  readonly endDate?: string;
  readonly walletIds: readonly string[];
  readonly operationTypeIds: readonly string[];
}

/**
 * PATCH /spending-plans/{id}: only the given fields change. Any field but `name` needs `confirmRecalculation: true`
 * (otherwise 409) — the plan history is recalculated by the new parameters (ADR-0019 §8).
 */
export interface SpendingPlanUpdateRequest {
  readonly name?: string;
  readonly currencyId?: string;
  readonly amount?: string;
  readonly startDate?: string;
  readonly endDate?: string;
  readonly walletIds?: readonly string[];
  readonly operationTypeIds?: readonly string[];
  readonly confirmRecalculation?: boolean;
}

/** A wallet of the plan scope; a deleted wallet keeps its id in the filter, `name` may be null then (ADR-0019 §9). */
export interface SpendingPlanScopeWallet {
  readonly id: string;
  readonly name: string | null;
  readonly isDeleted: boolean;
}

/** An operation type of the plan scope with its path in the current tree (descendants are included, ADR-0019 §3). */
export interface SpendingPlanScopeOperationType {
  readonly id: string;
  readonly name: string;
  readonly path: string;
  readonly isArchived: boolean;
}

export interface SpendingPlanScope {
  readonly wallets: readonly SpendingPlanScopeWallet[];
  readonly operationTypes: readonly SpendingPlanScopeOperationType[];
}

/** Summary of one plan (ADR-0019 §6). */
export interface SpendingPlanSummary {
  readonly plan: SpendingPlan;
  readonly daysTotal: number;
  readonly daysCompleted: number;
  /** Days left including today; 0 for a completed plan, `daysTotal` for a future one. */
  readonly daysLeft: number;
  /** Fixed daily limit `B / N`. */
  readonly dailyLimit: string;
  readonly spent: string;
  /** `B − spent`, may be negative (overspend). */
  readonly remaining: string;
  /** `max(0, −remaining)`. */
  readonly deficit: string;
  readonly plannedToDate: string;
  /** Plan minus fact over the completed days: plus — savings, minus — overspend. */
  readonly deviationToDate: string;
  /** Dynamic limit at the end of the last completed day; null when not applicable. */
  readonly dynamicLimit: string | null;
  /** «В среднем на день, включая сегодня» — only for an active plan. */
  readonly todayAverageLimit: string | null;
  readonly todaySpent: string | null;
  readonly coverage: SpendingPlanCoverage;
  readonly scope: SpendingPlanScope;
}

/** GET /reporting/spending-plans. */
export interface SpendingPlansReport {
  readonly asOf: string;
  readonly items: readonly SpendingPlanSummary[];
}

/** One day of the plan (ADR-0019 §6). `Future` days have no actual values; `Current` has no dynamic limit. */
export interface SpendingPlanDay {
  readonly date: string;
  readonly index: number;
  readonly state: SpendingPlanDayState;
  readonly plan: string;
  readonly plannedCumulative: string;
  readonly actual: string | null;
  readonly actualCumulative: string | null;
  readonly dailyDeviation: string | null;
  readonly cumulativeDeviation: string | null;
  readonly dynamicLimit: string | null;
  readonly partial: boolean;
}

/** A fact left out of the sums for a missing rate (ADR-0019 §5). */
export interface SpendingPlanExclusion {
  readonly operationId: string;
  readonly date: string;
  readonly amount: string;
  readonly currencyId: string;
  readonly reason: string;
}

/** GET /reporting/spending-plans/{id}. */
export interface SpendingPlanPacing {
  readonly asOf: string;
  readonly summary: SpendingPlanSummary;
  readonly days: readonly SpendingPlanDay[];
  readonly exclusions: readonly SpendingPlanExclusion[];
}

/** GET /reporting/spending-plans/available-amount — free funds of the wallets in the plan currency (ADR-0019 §7). */
export interface SpendingPlanAvailableAmount {
  readonly currencyId: string;
  readonly amount: string;
  readonly coverage: SpendingPlanCoverage;
  readonly excludedAccountIds: readonly string[];
  readonly ratesAsOfDate: string;
}

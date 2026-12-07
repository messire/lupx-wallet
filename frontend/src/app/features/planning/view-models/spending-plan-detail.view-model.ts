import { SpendingPlanDayState, SpendingPlanStatus } from '../../../data-access/spending-plans/spending-plans-api.models';
import { SpendingTone } from '@shared/spending-plans/spending-plan-text';

/**
 * Slot `planning.spending-detail` — the detail of a spending plan (`/planning/spending/:id`, issue #67, ADR-0019 §11):
 * header metrics, the scope, the «неполные данные» mark with the exclusions, four charts and the table by dates.
 * Owner: pages/spending-plan-detail-page/SpendingPlanDetailPageComponent (request, edit/finish/delete dialogs).
 * Default renderer: components/spending-plan-detail/SpendingPlanDetailComponent.
 *
 * Every amount is a server value (ADR-0019 §6) formatted for display; chart coordinates are parsed from the same
 * strings only for plotting. Savings and overspend are told by colour AND by the sign/word.
 */

export interface SpendingMetricViewModel {
  readonly key: string;
  /** Short label (≤ 6 words). */
  readonly label: string;
  readonly value: string;
  readonly tone: SpendingTone | 'neutral';
  /** A short second line (e.g. «перерасход», «на конец 6 дек»), or null. */
  readonly note: string | null;
}

export interface SpendingScopeChipViewModel {
  readonly key: string;
  readonly label: string;
  /** Deleted wallet / archived type — shown muted with the mark in the label. */
  readonly muted: boolean;
}

/** One day for the charts: server strings, plotted as they are (future days have no actual values). */
export interface SpendingChartDayViewModel {
  readonly date: string;
  readonly state: SpendingPlanDayState;
  readonly plan: string;
  readonly plannedCumulative: string;
  readonly actual: string | null;
  readonly actualCumulative: string | null;
  readonly dailyDeviation: string | null;
  readonly cumulativeDeviation: string | null;
  readonly dynamicLimit: string | null;
}

export interface SpendingChartsViewModel {
  readonly days: readonly SpendingChartDayViewModel[];
  /** The fixed daily limit `B / N` (reference line of the dynamic limit chart). */
  readonly dailyLimit: string;
  /** Accessible summaries of the four charts (the table below is their data alternative). */
  readonly dailySummary: string;
  readonly cumulativeSummary: string;
  readonly dynamicSummary: string;
  readonly deviationSummary: string;
}

export interface SpendingDayRowViewModel {
  readonly date: string;
  /** «7 дек, пн». */
  readonly dateText: string;
  readonly state: SpendingPlanDayState;
  readonly planText: string;
  /** «—» for a future day. */
  readonly actualText: string;
  readonly dailyDeviationText: string;
  readonly dailyDeviationTone: SpendingTone;
  readonly cumulativeDeviationText: string;
  readonly cumulativeDeviationTone: SpendingTone;
  readonly dynamicLimitText: string;
  /** Some facts of the day had no rate. */
  readonly partial: boolean;
}

export interface SpendingPlanDetailDataViewModel {
  readonly status: SpendingPlanStatus;
  readonly statusLabel: string;
  readonly periodText: string;
  readonly daysText: string;
  readonly daysWidth: number;
  /** «Досрочно завершён 10 дек», or null. */
  readonly finishedText: string | null;
  readonly metrics: readonly SpendingMetricViewModel[];
  readonly wallets: readonly SpendingScopeChipViewModel[];
  readonly operationTypes: readonly SpendingScopeChipViewModel[];
  /** Specific types are selected: they count with their subtypes. */
  readonly typesWithSubtypes: boolean;
  readonly partial: boolean;
  /** Facts left out for a missing rate. */
  readonly exclusions: readonly { readonly id: string; readonly text: string }[];
  readonly charts: SpendingChartsViewModel;
  readonly rows: readonly SpendingDayRowViewModel[];
}

export interface SpendingPlanDetailViewModel {
  readonly status: 'loading' | 'error' | 'ready';
  readonly errorMessage: string | null;
  readonly data: SpendingPlanDetailDataViewModel | null;
}

/** `retry` — reload the plan. Edit/finish/delete are page actions. */
export type SpendingPlanDetailIntent = { readonly type: 'retry' };

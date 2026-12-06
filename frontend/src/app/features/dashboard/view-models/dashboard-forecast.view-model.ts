import { ForecastDay, NegativePeriod } from '../../../data-access/reporting/reporting-api.models';
import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.forecast` — D05 «Прогноз баланса» (1 month) on «Обзор» (docs/design/v2/02-dashboard.md,
 * ADR-0015 §4). Owner: pages/dashboard-page/DashboardComponent. Default renderer:
 * components/dashboard-forecast/DashboardForecastComponent. Not rendered without a primary wallet.
 *
 * Figures are the server's values as text (ADR-0005). `chart` is the server forecast as it came, for plotting only:
 * the balance holds until the next server point (a step line, no interpolation); labels come from the server strings,
 * never from plot numbers. Plan/forecast is not a fact.
 */

export interface DashboardForecastChartViewModel {
  /** Today and every date with movements, ascending (server `days`). */
  readonly days: readonly ForecastDay[];
  readonly from: string;
  readonly to: string;
  readonly negativePeriods: readonly NegativePeriod[];
  readonly currencyCode: string;
  /**
   * Server `minBalanceDate` (ISO): the ONLY place of the minimum marker — a theme never searches for the lowest day
   * itself (review CRITICAL-5). `minText`/`minDateText` of the summary are its texts.
   */
  readonly minBalanceDate: string | null;
  /** Server `firstNegativeDate` (ISO), or null. */
  readonly firstNegativeDate: string | null;
}

export interface DashboardForecastSummaryViewModel {
  /** Expected balance at the end of the horizon and the date text («на 5 янв.»). */
  readonly endText: string;
  readonly endNegative: boolean;
  readonly toText: string;
  readonly minText: string;
  readonly minNegative: boolean;
  readonly minDateText: string;
  /** First date below zero, or null when the balance stays non-negative. */
  readonly firstNegativeDateText: string | null;
  /** Some wallets or planned amounts have no exchange rate and are not counted. */
  readonly incomplete: boolean;
  readonly chart: DashboardForecastChartViewModel;
}

export interface DashboardForecastViewModel extends DashboardBlockViewModel {
  /** Present when the server returned at least one forecast point. */
  readonly forecast: DashboardForecastSummaryViewModel | null;
  readonly links: { readonly forecast: string; readonly planning: string };
}

export type DashboardForecastIntent = DashboardRetryIntent;

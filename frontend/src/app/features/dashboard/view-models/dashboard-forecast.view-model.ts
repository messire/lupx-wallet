import { ForecastMovementKind, NegativePeriod } from '../../../data-access/reporting/reporting-api.models';
import { Money } from '@shared/money/money';
import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.forecast` — D05 «Прогноз баланса» to the end of the current month on «Обзор»
 * (docs/design/v2/02-dashboard.md, ADR-0015 §4). Source: GET /reporting/financial-plan with the server defaults
 * (ADR-0017 §10, Q4) — the same figures as «Планирование → Обзор». Owner: pages/dashboard-page/DashboardComponent. Default renderer:
 * components/dashboard-forecast/DashboardForecastComponent. Not rendered without a primary wallet.
 *
 * Figures are the server's values as text (ADR-0005). `chart` is the server forecast as it came, for plotting only:
 * the balance holds until the next server point (a step line, no interpolation); labels come from the server strings,
 * never from plot numbers. Plan/forecast is not a fact.
 */

/** A server forecast day (`forecast.days`): `expectedBalance` is the server `cashClose`. */
export interface DashboardForecastChartDay {
  readonly date: string;
  readonly expectedBalance: Money;
  readonly isNegative: boolean;
  /** Kinds of the planned movements of the day (server `forecast.movements` by `projectionDate`), for markers only. */
  readonly movements: readonly { readonly kind: ForecastMovementKind }[];
}

export interface DashboardForecastChartViewModel {
  /** asOf and every date with movements, ascending (server `forecast.days`). */
  readonly days: readonly DashboardForecastChartDay[];
  readonly from: string;
  readonly to: string;
  readonly negativePeriods: readonly NegativePeriod[];
  readonly currencyCode: string;
  /**
   * Server `minCash.date` (ISO): the ONLY place of the minimum marker — a theme never searches for the lowest day
   * itself (review CRITICAL-5). `minText`/`minDateText` of the summary are its texts.
   */
  readonly minBalanceDate: string | null;
  /** Server `firstNegativeCashDate` (ISO), or null. */
  readonly firstNegativeDate: string | null;
}

export interface DashboardForecastSummaryViewModel {
  /** Expected money (`cashEnd`) at the end of the current month and the date text («на 31 дек.»); «—» when unavailable. */
  readonly endText: string;
  readonly endNegative: boolean;
  /** Expected free balance (`freeEnd`) at the end of the month; «—» when unavailable. */
  readonly freeEndText: string;
  readonly freeEndNegative: boolean;
  readonly toText: string;
  /** Server `minCash`; «—» when unavailable. */
  readonly minText: string;
  readonly minNegative: boolean;
  readonly minDateText: string;
  /** First date of a cash gap (`firstNegativeCashDate`), or null. */
  readonly firstNegativeDateText: string | null;
  /** Forecast / cash / free coverage is not complete, or items are excluded from them. */
  readonly incomplete: boolean;
  readonly chart: DashboardForecastChartViewModel;
}

export interface DashboardForecastViewModel extends DashboardBlockViewModel {
  /** Present when the server returned at least one forecast point. */
  readonly forecast: DashboardForecastSummaryViewModel | null;
  readonly links: { readonly forecast: string; readonly planning: string };
}

export type DashboardForecastIntent = DashboardRetryIntent;

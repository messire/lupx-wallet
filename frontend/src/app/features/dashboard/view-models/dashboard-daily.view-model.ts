import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.daily` — the daily metrics of the main page (ADR-0020 §3, R2): the daily limit, spending today / week /
 * month, «Свободно на конец месяца» and «Доступно до конца месяца». Owner: pages/dashboard-page/DashboardComponent (builds
 * it from GET /reporting/daily-finance with dashboard-daily.ts). Default renderer: components/dashboard-daily.
 *
 * Everything is display-ready: amounts are the server's values as text (ADR-0005, ADR-0011 p.9 — no client math), flags
 * tell what is negative or incomplete. A renderer must show loading, error with retry, stale data and partial values.
 */

export interface DashboardDailyAmount {
  readonly text: string;
  readonly negative: boolean;
  /** The value leaves something out (no rate, a possible duplicate…): mark it, the reasons are in `reasons`. */
  readonly partial: boolean;
}

export interface DashboardDailyMetrics {
  /** The daily limit; `text` is «—» when the server could not compute it (`unavailable`). */
  readonly limit: DashboardDailyAmount & {
    readonly unavailable: boolean;
    /** «20 дн. · до 31 декабря» — the days left and what bounds the limit. */
    readonly caption: string;
    /** Deficit of the mandatory trajectory (the limit is then 0), or null. */
    readonly deficitText: string | null;
  };
  readonly today: DashboardDailyAmount;
  readonly week: DashboardDailyAmount;
  readonly month: DashboardDailyAmount;
  /** «с 7 декабря» — the first day of the ISO week. */
  readonly weekCaption: string;
  readonly freeEnd: DashboardDailyAmount;
  readonly available: DashboardDailyAmount;
  /** «на 31 декабря». */
  readonly monthEndCaption: string;
  /** Distinct reasons of every partial value. */
  readonly reasons: readonly string[];
  /** R4: B of the active saved plan; null — no active plan (the limit as before R4). */
  readonly plan: DashboardDailyPlan | null;
}

/** R4: the active saved plan and its effect on the limit (ADR-0020 §3/§5). */
export interface DashboardDailyPlan {
  /** «План «Год 2027»». */
  readonly title: string;
  /** «Остаток назначенного 600 $» when B applies, otherwise why it does not («Область плана — весь баланс»). */
  readonly text: string;
  /** B bounds the limit. */
  readonly applied: boolean;
  /** The plan does not apply because of a mismatch the user should see (scope, currency). */
  readonly mismatch: boolean;
  readonly link: string;
}

export interface DashboardDailyViewModel extends DashboardBlockViewModel {
  readonly metrics: DashboardDailyMetrics | null;
  readonly links: { readonly planning: string; readonly operations: string };
}

export type DashboardDailyIntent = DashboardRetryIntent;

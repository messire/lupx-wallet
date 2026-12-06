/**
 * State shared by the block slots of «Обзор» (`dashboard.payments`, `dashboard.forecast`, `dashboard.wallets`,
 * `dashboard.funds`, `dashboard.budget`, `dashboard.recent`; ADR-0015 §4). Every block loads independently
 * (06-frontend-and-api.md «Data fetching»), so every view model carries its own request state.
 *
 * - `loading` — the first request is running (never shown as zeros);
 * - `success` / `empty` — the server answered; `empty` is a confirmed absence of data;
 * - `no-primary` — there is no primary wallet yet (only `dashboard.wallets` is shown in this state);
 * - `error` — the request failed: show `error` with a retry when `hasData` is false, otherwise keep the last data
 *   and mark it `stale`.
 */
export type DashboardBlockStatus = 'loading' | 'success' | 'empty' | 'no-primary' | 'error';

export interface DashboardBlockViewModel {
  readonly status: DashboardBlockStatus;
  /** Error text of the last failed request. */
  readonly error: string | null;
  /** The shown data is the last successful answer while a newer request is running (`loading`) or failed (`error`). */
  readonly stale: boolean;
  /** The block has data to show (possibly stale). */
  readonly hasData: boolean;
}

/** `retry` — repeat the block's request (after an error, or from the «Данные устарели» note). */
export type DashboardRetryIntent = { readonly type: 'retry' };

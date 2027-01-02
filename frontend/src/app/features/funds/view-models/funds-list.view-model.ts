/**
 * Slot `funds.list` — the fund cards of «Фонды» (docs/design/v2/03 §3.5, ADR-0010, ADR-0015 §4).
 * Owner: pages/funds-page/FundsPageComponent (loading/error/empty states, «Загрузить ещё», dialogs, writes).
 * Default renderer: components/funds-list/FundsListComponent.
 *
 * Amounts are the server's values formatted for display (ADR-0005). Semantics a theme must keep (ADR-0010):
 * `reached` is «цель достигнута расходами» (server `isReached`), not «резерв покрыт»; `toReserveText` is what is
 * still to set aside; a closed fund offers no actions but «Действия».
 */

import { ReservePositionViewModel } from '@shared/ui/reserve-positions/reserve-positions.component';

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface FundRouteLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

/** #125: the fund type — Goal, Debt, or Unclassified (created before #125, the user chooses). */
export type FundCardKind = 'Goal' | 'Debt' | 'Unclassified';

export interface FundCardViewModel {
  readonly id: string;
  readonly name: string;
  /** #125: the explicit type; themes must not guess a debt from the creditor any more. */
  readonly kind: FundCardKind;
  /** «Накопление» / «Долг» / «Тип не выбран». */
  readonly kindLabel: string;
  /** #125: a debt whose return date passed with something left to return (server `isOverdue`). */
  readonly overdue: boolean;
  readonly active: boolean;
  /** Goal reached by expenses (server `isReached`). */
  readonly reached: boolean;
  readonly creditorName: string | null;
  /** Linked loan/plan: label and route, if any. */
  readonly link: { readonly label: string; readonly target: FundRouteLink } | null;
  readonly reservedText: string;
  readonly toReserveText: string;
  /** Coverage `(spent + reserved) / target` as percent text (server progress) and as a 0–100 bar width. */
  readonly percentText: string;
  readonly progress: number;
  readonly targetText: string;
  /** Spent and remaining to the goal — only when something was spent. */
  readonly spending: { readonly spentText: string; readonly remainingText: string } | null;
  /** Reserve coverage deficit, or null when there is none. */
  readonly deficitText: string | null;
  /** Exchange-rate note: `missing` — some amounts have no rate (warning tone). */
  readonly ratesNote: { readonly text: string; readonly missing: boolean } | null;
  /**
   * #161 (ADR-0032 §2–§3): the reserve positions — nominal, current equivalent, covered part, shortfall, missing rate pairs
   * (server values; a theme shows them through `app-reserve-positions`, never recomputes them).
   */
  readonly positions: readonly ReservePositionViewModel[];
  readonly canSpend: boolean;
  readonly canReserve: boolean;
  /** «Внести платёж по кредиту» of a fund linked to a loan. */
  readonly loanPayment: FundRouteLink | null;
}

export interface FundsListViewModel {
  readonly funds: readonly FundCardViewModel[];
}

/**
 * `details` — open the fund detail; `spend` — «Расход в счёт фонда»; `reserve` — «Зарезервировать»;
 * `more` — the full list of the fund's actions (edit, release, close, delete, history…).
 */
export type FundsListIntent = { readonly type: 'details' | 'spend' | 'reserve' | 'more'; readonly fundId: string };

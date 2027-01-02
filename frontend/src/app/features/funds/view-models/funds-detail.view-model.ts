import { FundRouteLink } from './funds-list.view-model';

/**
 * Slot `funds.detail` — the body of the fund detail dialog («Резервы и расходы», `?fundId=<id>`, docs/design/v2/03
 * §3.5, ADR-0010, ADR-0012, ADR-0015 §4). Owner: pages/funds-page/FundsPageComponent (the fund, dialogs, writes, query
 * params). Default renderer: components/fund-detail/FundDetailComponent.
 *
 * Amounts are the server's values formatted for display (ADR-0005). Semantics a theme must keep (ADR-0010): `reached`
 * is «цель достигнута расходами» (server `isReached`), not «резерв покрыт»; a reserve is not an expense; amounts in
 * other currencies are converted by the server (`ratesNote` names the date or the missing rates).
 *
 * The dialog itself (title, footer with the actions) is shared dialog chrome and stays in the owner: its footer offers
 * `actions` and handles the same intents, so a renderer shows the body and may emit any of these intents too.
 * DOM contract (e2e): the expenses table is a `role="region"` named «История расходов в счёт фонда».
 */

export interface FundDetailAllocationViewModel {
  /** The position id (#157). */
  readonly id: string;
  /** «Наличные · USD» — wallet and account currency; «Наличные · весь кошелёк» — a position without an account (#161). */
  readonly label: string;
  readonly amountText: string;
  /** The reserve in the fund currency: amount text, «—» (same currency) or «нет курса». */
  readonly convertedText: string;
  readonly deficitText: string | null;
}

export interface FundDetailSpendingViewModel {
  readonly operationId: string;
  readonly dateText: string;
  readonly walletName: string;
  readonly amountText: string;
  /** The expense in the fund currency with its rate, «—» (same currency) or «нет курса». */
  readonly convertedText: string;
  /** Counted against the fund (false — the operation was deleted or is no longer an expense). */
  readonly counted: boolean;
  readonly stateText: string;
  /** Why a not-counted expense is not counted, or null. */
  readonly hint: string | null;
}

/**
 * The goal's deadline and the place in the debt queue, as the server computed them (#139: a fund has no contribution schedule
 * — no strategy, no reserve plans, no nearest contribution; planned contributions are items of a financial plan). `coveredText`
 * is min(target, spent + reserved): reserved and spent stay separate rows (reserve 400 + repaid 100 ≠ repaid 500).
 */
export interface FundDetailPlanningViewModel {
  readonly coveredText: string;
  readonly targetDateText: string | null;
  readonly priorityText: string;
}

export interface FundDetailActionsViewModel {
  readonly canEdit: boolean;
  /** «Снять резерв»: the fund has reserves. */
  readonly canRelease: boolean;
  readonly canSpend: boolean;
  readonly canReserve: boolean;
  /** «Внести платёж по кредиту» of an active fund linked to a loan. */
  readonly loanPayment: FundRouteLink | null;
  /** «История изменений» (audit of the fund). */
  readonly audit: FundRouteLink;
}

export interface FundDetailViewModel {
  readonly id: string;
  readonly name: string;
  readonly active: boolean;
  /** Goal reached by expenses (server `isReached`). */
  readonly reached: boolean;
  /** Coverage `(spent + reserved) / target` as percent text (server progress) and as a 0–100 bar width. */
  readonly percentText: string;
  readonly progress: number;
  readonly creditorName: string | null;
  /** #125: «Накопление» / «Долг» / «Тип не выбран». */
  readonly kindLabel: string;
  /** #125: Debt — the target date is the return date. */
  readonly isDebt: boolean;
  /** #125: a debt past its return date with something left to return. */
  readonly overdue: boolean;
  /** Read-only (#125): the business date of the creation, or the stored date of an old fund. */
  readonly startDateText: string | null;
  readonly targetText: string;
  readonly spentText: string;
  /** Left to the goal (target − spent, server). */
  readonly remainingText: string;
  readonly reservedText: string;
  /** Still to set aside. */
  readonly toReserveText: string;
  /** Reserve coverage deficit, or null when there is none. */
  readonly deficitText: string | null;
  /** Linked loan: label and route, or null. */
  readonly link: { readonly label: string; readonly target: FundRouteLink } | null;
  /** Exchange-rate note: `missing` — some amounts have no rate (warning tone). */
  readonly ratesNote: { readonly text: string; readonly missing: boolean } | null;
  /** The fund holds or spent money in other currencies: show the «В валюте фонда» column. */
  readonly showConverted: boolean;
  readonly allocations: readonly FundDetailAllocationViewModel[];
  /** Expenses against the fund (history), as the server orders them. */
  readonly spendings: readonly FundDetailSpendingViewModel[];
  /** Active and the goal is covered by expenses and reserve — nothing more to set aside. */
  readonly fullyCovered: boolean;
  readonly planning: FundDetailPlanningViewModel;
  readonly actions: FundDetailActionsViewModel;
}

/**
 * `edit`/`release`/`spend`/`reserve` — the detail closes and the chosen flow opens; `more` — the fund's full action
 * list (close, delete…); `dismiss` — close the detail.
 */
export type FundDetailIntent = { readonly type: 'edit' | 'release' | 'spend' | 'reserve' | 'more' | 'dismiss' };

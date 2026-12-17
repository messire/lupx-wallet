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
  readonly accountId: string;
  /** «Наличные · USD» — wallet and account currency. */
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

/** A planned top-up of the fund (ADR-0017 §14): it reserves nothing itself, only the forecast counts it. */
export interface FundDetailReservePlanViewModel {
  readonly id: string;
  /** In the account currency. */
  readonly amountText: string;
  /** «Наличные · USD», «Счёт удалён»; « · в архиве» for an archived wallet or account. */
  readonly accountLabel: string;
  readonly startDateText: string;
  /** «один раз» | «ежемесячно». */
  readonly frequencyText: string;
  /** Monthly: «до 31.12.2027» or «бессрочно»; once — null. */
  readonly endText: string | null;
  /** The fund is active (a plan of a closed fund can only be deleted). */
  readonly canEdit: boolean;
}

/** Block «Планы пополнения» (`status` — loading of `GET /funds/{id}/reserve-plans`). */
export interface FundDetailReservePlansViewModel {
  readonly status: 'loading' | 'error' | 'ready';
  readonly errorText: string | null;
  readonly items: readonly FundDetailReservePlanViewModel[];
  /** «Добавить план» — an active fund only. */
  readonly canCreate: boolean;
}

/**
 * R3 (ADR-0020 §4): the goal's deadline, strategy and the nearest contribution, all computed by the server. `coveredText`
 * is min(target, spent + reserved): reserved and spent stay separate rows (reserve 400 + repaid 100 ≠ repaid 500).
 */
export interface FundDetailPlanningViewModel {
  readonly coveredText: string;
  readonly targetDateText: string | null;
  /** «Вручную» | «Фиксированный взнос» | «К сроку» | «Из свободного остатка». */
  readonly strategyText: string;
  /** Automatic: «Карта · RUB, 15-го числа, по 150 RUB»; « · счёт недоступен» without an active account. Manual — null. */
  readonly scheduleText: string | null;
  readonly priorityText: string;
  /** «15.01.2027 · 300 RUB», «… · частично исполнен», «… · требует сверки»; null — none. */
  readonly nextContributionText: string | null;
  /** Deadline: amount no date is left for before the deadline; null — none. */
  readonly scheduleDeficitText: string | null;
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
  readonly reservePlans: FundDetailReservePlansViewModel;
  readonly planning: FundDetailPlanningViewModel;
  readonly actions: FundDetailActionsViewModel;
}

/**
 * `edit`/`release`/`spend`/`reserve` — the detail closes and the chosen flow opens; `more` — the fund's full action
 * list (close, delete…); `dismiss` — close the detail. Reserve plans (the detail stays open): `plan-create`,
 * `plan-edit`/`plan-delete` of `planId`, `plan-retry` — reload the plans after an error.
 */
export type FundDetailIntent =
  | { readonly type: 'edit' | 'release' | 'spend' | 'reserve' | 'more' | 'dismiss' | 'plan-create' | 'plan-retry' }
  | { readonly type: 'plan-edit' | 'plan-delete'; readonly planId: string };

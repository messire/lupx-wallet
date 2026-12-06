/**
 * Slot `liquidity.wallets` — «По кошелькам» on «Обзор → Свободные средства» (#12, ADR-0010 §7, ADR-0012, ADR-0015 §4).
 * Owner: pages/free-funds-page/FreeFundsComponent (request, loading/error/no-primary states, summary, lookups).
 * Default renderer: components/liquidity-wallets/LiquidityWalletsComponent. Shown only when the free funds are loaded.
 *
 * Amounts are the server's values formatted for display (ADR-0005): a wallet in its display currency, its accounts
 * (only for a wallet of several accounts) in the account currency. Free = balance − reserve; the reserve does not
 * change the wallet balance; a deficit never blocks expenses.
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface LiquidityRouteLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

/** An amount ready to show; `negative` — below zero, `warning` — a non-zero deficit. */
export interface LiquidityAmountViewModel {
  readonly text: string;
  readonly negative: boolean;
}

export interface LiquidityAmountsViewModel {
  readonly balance: LiquidityAmountViewModel;
  readonly reservedText: string;
  readonly free: LiquidityAmountViewModel;
  readonly deficit: { readonly text: string; readonly warning: boolean };
}

export interface LiquidityAccountViewModel extends LiquidityAmountsViewModel {
  readonly accountId: string;
  /** «Счёт USD». */
  readonly label: string;
  readonly archived: boolean;
  /** No rate to the wallet display currency — not in the wallet amounts. */
  readonly excluded: boolean;
}

export interface LiquidityWalletViewModel extends LiquidityAmountsViewModel {
  readonly walletId: string;
  readonly name: string;
  /** The wallet on «Кошельки». */
  readonly link: LiquidityRouteLink;
  readonly primary: boolean;
  readonly includeInTotal: boolean;
  /** Empty for a wallet of one account. */
  readonly accounts: readonly LiquidityAccountViewModel[];
}

export interface LiquidityWalletsViewModel {
  readonly wallets: readonly LiquidityWalletViewModel[];
  readonly ratesAsOfText: string;
  readonly rateSource: string;
  /** Applied rates, «1 USD = 92.5 RUB · курс от …». */
  readonly rates: readonly { readonly fromCurrencyId: string; readonly text: string }[];
}

/** The block has no actions of its own: wallet names are links (`link`). */
export type LiquidityWalletsIntent = never;

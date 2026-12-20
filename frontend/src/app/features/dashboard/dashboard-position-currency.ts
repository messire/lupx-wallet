import { DashboardPositionCurrencyCode } from './view-models/dashboard-position.view-model';

/** #138: the currencies of the card «Финансовое положение», in the order of the switch. */
export const POSITION_CURRENCIES: readonly DashboardPositionCurrencyCode[] = ['USD', 'EUR', 'RSD'];

export function isPositionCurrency(code: string): code is DashboardPositionCurrencyCode {
  return (POSITION_CURRENCIES as readonly string[]).includes(code);
}

/** The default of the switch: the report currency when it is in the list, otherwise USD. */
export function defaultPositionCurrency(reportCurrencyCode: string): DashboardPositionCurrencyCode {
  return isPositionCurrency(reportCurrencyCode) ? reportCurrencyCode : 'USD';
}

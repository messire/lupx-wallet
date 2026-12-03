import {
  AppliedRate,
  ExcludedAccount,
  ExcludedWallet,
  ForecastHorizon,
  ForecastMovementKind,
  UpcomingPaymentKind,
} from '../../data-access/reporting/reporting-api.models';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { formatRate } from '@shared/money/rate-math';

export const FORECAST_HORIZONS: { value: ForecastHorizon; label: string }[] = [
  { value: 1, label: '1 мес.' },
  { value: 3, label: '3 мес.' },
  { value: 6, label: '6 мес.' },
  { value: 12, label: '12 мес.' },
];

/** `?months=` of the forecast URL → a supported horizon; anything else → the default 3 months. */
export function parseHorizon(value: string | null | undefined): ForecastHorizon {
  const parsed = Number(value);
  return FORECAST_HORIZONS.some((option) => option.value === parsed) ? (parsed as ForecastHorizon) : 3;
}

export const UPCOMING_DAY_OPTIONS = ['7', '30', '90'] as const;

export const UPCOMING_KIND_LABELS: Record<UpcomingPaymentKind, string> = {
  PlannedExpense: 'Плановый расход',
  LoanPayment: 'Платёж по кредиту',
};

export const MOVEMENT_KIND_LABELS: Record<ForecastMovementKind, string> = {
  PlannedIncome: 'Плановый доход',
  PlannedExpense: 'Плановый расход',
  LoanPayment: 'Платёж по кредиту',
};

/** True for a negative decimal string ("-0.01"); "-0" is not negative. */
export function isNegativeAmount(amount: string): boolean {
  const trimmed = amount.trim();
  return trimmed.startsWith('-') && !/^-0+(\.0+)?$/.test(trimmed);
}

/** "1 USD = 92.5 RUB · курс от 13.11.2026, Frankfurter". */
export function rateLabel(rate: AppliedRate, currencyCode: (id: string) => string): string {
  return `1 ${currencyCode(rate.fromCurrencyId)} = ${formatRate(rate.rate)} ${currencyCode(rate.toCurrencyId)} · курс от ${formatDateText(rate.rateDate)}, ${rate.source}`;
}

/**
 * Plot-only approximation of a decimal string (ADR-0005 forbids `number` for money arithmetic and display; a chart
 * coordinate is neither — the labels next to the chart always show the exact string).
 */
export function amountToPlotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

/**
 * Accounts left out of a total for a missing rate whose wallet still counts with its other accounts (ADR-0012); a wholly
 * excluded wallet is listed once, among the excluded wallets. Tolerates a response without `excludedAccounts`.
 */
export function partiallyExcludedAccounts(excludedWallets: ExcludedWallet[], excludedAccounts: ExcludedAccount[] | undefined): ExcludedAccount[] {
  const wholeWallets = new Set(excludedWallets.map((excluded) => excluded.walletId));
  return (excludedAccounts ?? []).filter((excluded) => !wholeWallets.has(excluded.walletId));
}

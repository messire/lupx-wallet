import { FundAllocation } from '../../../data-access/funds/funds-api.models';
import { Money, formatMoney, isPositiveAmount } from '../../money/money';
import {
  ReservePositionMissingRateViewModel,
  ReservePositionViewModel,
} from './reserve-positions.component';

/**
 * The one mapping of a reserve position as the server gives it (`FundAllocation`, #161, ADR-0032 §2–§3) to what
 * `app-reserve-positions` shows — used by the fund card, the fund detail and the wallet detail (#163), so both places show
 * the same nominal, equivalent, coverage, shortfall and missing pairs:
 * - the nominal in its currency;
 * - the equivalent in the fund currency (`convertedAmount`) when the currencies differ;
 * - the current coverage by account in the account currencies (listed, never added; a part in another currency than the
 *   position also shows its value in the position currency);
 * - the shortfall (`deficit`);
 * - the pairs without a rate (`missingRates`, plus position → fund currency when `convertedAmount` is null) instead of a
 *   zero.
 * Nothing is recomputed on the client.
 */
export function reservePositionView(
  allocation: FundAllocation,
  fundCurrencyId: string,
  label: string,
  currencyCode: (currencyId: string) => string,
): ReservePositionViewModel {
  const code = (currencyId: string) => currencyCode(currencyId) || currencyId;
  const money = (value: Money) =>
    formatMoney(value, value.currencyCode ?? currencyCode(value.currencyId));
  const currencyId = allocation.amount.currencyId;
  const otherCurrency = currencyId !== fundCurrencyId;
  const missingRates: ReservePositionMissingRateViewModel[] = (allocation.missingRates ?? []).map(
    (pair) => ({
      pairText: `${code(pair.fromCurrencyId)} → ${code(pair.toCurrencyId)}`,
      amountText: money(pair.amount),
    }),
  );
  if (otherCurrency && !allocation.convertedAmount) {
    const pairText = `${code(currencyId)} → ${code(fundCurrencyId)}`;
    if (!missingRates.some((missing) => missing.pairText === pairText)) {
      missingRates.push({ pairText, amountText: money(allocation.amount) });
    }
  }
  const coverage = allocation.coverage ?? [];
  return {
    id: allocation.id,
    label,
    nominalText: money(allocation.amount),
    equivalentText:
      otherCurrency && allocation.convertedAmount ? money(allocation.convertedAmount) : null,
    coveredText:
      coverage.length > 0
        ? coverage
            .map((part) =>
              part.amount.currencyId === currencyId
                ? money(part.amount)
                : `${money(part.amount)} (${money(part.positionAmount)})`,
            )
            .join(' + ')
        : null,
    deficitText: isPositiveAmount(allocation.deficit.amount) ? money(allocation.deficit) : null,
    missingRates,
  };
}

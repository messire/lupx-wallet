import { FundAllocation } from '../../../data-access/funds/funds-api.models';
import { reservePositionView } from './reserve-position-view';

const codes: Record<string, string> = {
  'c-usd': 'USD',
  'c-eur': 'EUR',
  'c-jpy': 'JPY',
  'c-gbp': 'GBP',
};
const code = (id: string) => codes[id] ?? '';
const money = (amount: string, currencyId: string) => ({ amount, currencyId });

const allocation = (overrides: Partial<FundAllocation>): FundAllocation => ({
  id: 'a-1',
  walletId: 'w-1',
  accountId: null,
  amount: money('300.00', 'c-eur'),
  convertedAmount: money('300.00', 'c-eur'),
  deficit: money('0', 'c-eur'),
  coverage: [
    {
      accountId: 'w-1',
      amount: money('330.00', 'c-usd'),
      positionAmount: money('300.00', 'c-eur'),
    },
  ],
  missingRates: [],
  ...overrides,
});

/** The one mapping of a reserve position for the fund card, the fund detail and the wallet detail (#161, #163). */
describe('reservePositionView', () => {
  it('a position in the fund currency: the nominal and the coverage in the account currency with its value in the position currency', () => {
    const view = reservePositionView(allocation({}), 'c-eur', 'Отпуск · весь кошелёк', code);
    expect(view).toEqual({
      id: 'a-1',
      label: 'Отпуск · весь кошелёк',
      nominalText: '300.00 EUR',
      equivalentText: null,
      coveredText: '330.00 USD (300.00 EUR)',
      deficitText: null,
      missingRates: [],
    });
  });

  it('a position in another currency than the fund: the equivalent in the fund currency', () => {
    const view = reservePositionView(
      allocation({ convertedAmount: money('255.00', 'c-gbp') }),
      'c-gbp',
      'x',
      code,
    );
    expect(view.equivalentText).toBe('255.00 GBP');
    expect(view.missingRates).toEqual([]);
  });

  it('no rate to the fund currency: the pair and the nominal instead of a zero equivalent, not listed twice', () => {
    const view = reservePositionView(
      allocation({
        convertedAmount: null,
        missingRates: [
          {
            walletId: 'w-1',
            fromCurrencyId: 'c-eur',
            toCurrencyId: 'c-jpy',
            amount: money('300.00', 'c-eur'),
          },
        ],
      }),
      'c-jpy',
      'x',
      code,
    );
    expect(view.equivalentText).toBeNull();
    expect(view.missingRates).toEqual([{ pairText: 'EUR → JPY', amountText: '300.00 EUR' }]);

    const derived = reservePositionView(
      allocation({ convertedAmount: null, missingRates: [] }),
      'c-jpy',
      'x',
      code,
    );
    expect(derived.missingRates).toEqual([{ pairText: 'EUR → JPY', amountText: '300.00 EUR' }]);
  });

  it('a shortfall in the position currency; parts of the coverage listed, never added', () => {
    const view = reservePositionView(
      allocation({
        deficit: money('4.35', 'c-eur'),
        coverage: [
          {
            accountId: 'a-eur',
            amount: money('100.00', 'c-eur'),
            positionAmount: money('100.00', 'c-eur'),
          },
          {
            accountId: 'a-usd',
            amount: money('215.00', 'c-usd'),
            positionAmount: money('195.65', 'c-eur'),
          },
        ],
      }),
      'c-eur',
      'x',
      code,
    );
    expect(view.deficitText).toBe('4.35 EUR');
    expect(view.coveredText).toBe('100.00 EUR + 215.00 USD (195.65 EUR)');
  });

  it('an old server without coverage: no covered figure', () => {
    expect(
      reservePositionView(allocation({ coverage: undefined }), 'c-eur', 'x', code).coveredText,
    ).toBeNull();
  });
});

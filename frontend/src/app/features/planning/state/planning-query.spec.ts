import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { parsePlanningQuery, planningPeriod, toFinancialPlanParams, toPlanningQueryParams } from './planning-query';

const CURRENT = '2026-12';

describe('planning query (ADR-0017 §11)', () => {
  it('takes the defaults without params: current month, horizon 3, IncludedInTotal, server currency', () => {
    expect(parsePlanningQuery(convertToParamMap({}), CURRENT)).toEqual({
      month: '2026-12',
      horizon: 3,
      currencyId: null,
      scope: 'IncludedInTotal',
      walletIds: [],
    });
  });

  it('reads valid params, repeated walletIds included', () => {
    const query = parsePlanningQuery(
      convertToParamMap({ month: '2027-02', horizon: '12', currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1', 'w-2', 'w-1'] }),
      CURRENT,
    );
    expect(query).toEqual({ month: '2027-02', horizon: 12, currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1', 'w-2'] });
  });

  it('replaces invalid values by the defaults instead of sending a request the API rejects', () => {
    const query = parsePlanningQuery(convertToParamMap({ month: '2026-13', horizon: '5', scope: 'Everything', walletIds: 'w-1' }), CURRENT);
    expect(query).toEqual({ month: '2026-12', horizon: 3, currencyId: null, scope: 'IncludedInTotal', walletIds: [] });
    expect(parsePlanningQuery(convertToParamMap({ scope: 'Wallets' }), CURRENT).scope).toBe('IncludedInTotal');
  });

  it('writes only what differs from the defaults (null removes the param on merge)', () => {
    expect(toPlanningQueryParams({ month: CURRENT, horizon: 3, currencyId: null, scope: 'IncludedInTotal', walletIds: [] }, CURRENT)).toEqual({
      month: null,
      horizon: null,
      currencyId: null,
      scope: null,
      walletIds: null,
    });
    expect(toPlanningQueryParams({ month: '2027-01', horizon: 6, currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1'] }, CURRENT)).toEqual({
      month: '2027-01',
      horizon: '6',
      currencyId: 'c-1',
      scope: 'Wallets',
      walletIds: ['w-1'],
    });
  });

  it('the period is the month or horizon calendar months from it (across a year end)', () => {
    const query = { month: '2026-11', horizon: 3 as const, currencyId: null, scope: 'IncludedInTotal' as const, walletIds: [] };
    expect(planningPeriod(query, 'month')).toEqual({ from: '2026-11-01', to: '2026-11-30' });
    expect(planningPeriod(query, 'horizon')).toEqual({ from: '2026-11-01', to: '2027-01-31' });
    expect(planningPeriod({ ...query, month: '2027-01', horizon: 12 }, 'horizon')).toEqual({ from: '2027-01-01', to: '2027-12-31' });
    expect(planningPeriod({ ...query, month: '2028-02', horizon: 1 }, 'horizon')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });

  it('request params leave the defaults to the server and send wallets only for scope=Wallets', () => {
    const query = { month: '2026-12', horizon: 3 as const, currencyId: null, scope: 'IncludedInTotal' as const, walletIds: [] };
    expect(toFinancialPlanParams(query, 'month')).toEqual({ from: '2026-12-01', to: '2026-12-31', currencyId: undefined, scope: undefined, walletIds: undefined });
    expect(toFinancialPlanParams({ ...query, scope: 'Wallets', walletIds: ['w-1'], currencyId: 'c-1' }, 'month')).toEqual({
      from: '2026-12-01',
      to: '2026-12-31',
      currencyId: 'c-1',
      scope: 'Wallets',
      walletIds: ['w-1'],
    });
  });
});

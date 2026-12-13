import { convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { parsePlanningQuery, planningPeriod, toFinancialPlanParams, toPlanningQueryParams } from './planning-query';

const CURRENT = '2026-12';

describe('planning query (ADR-0017 §11)', () => {
  it('takes the defaults without params: current month, horizon 3, SpendableIncluded (ADR-0020 §3), server currency', () => {
    expect(parsePlanningQuery(convertToParamMap({}), CURRENT)).toEqual({
      month: '2026-12',
      horizon: 3,
      overviewPeriod: 'month',
      currencyId: null,
      scope: 'SpendableIncluded',
      walletIds: [],
    });
  });

  it('reads every scope explicitly: SpendableIncluded, legacy IncludedInTotal and AllWallets (deep link, refresh)', () => {
    expect(parsePlanningQuery(convertToParamMap({ scope: 'SpendableIncluded' }), CURRENT).scope).toBe('SpendableIncluded');
    expect(parsePlanningQuery(convertToParamMap({ scope: 'IncludedInTotal' }), CURRENT).scope).toBe('IncludedInTotal');
    expect(parsePlanningQuery(convertToParamMap({ scope: 'AllWallets' }), CURRENT).scope).toBe('AllWallets');
    expect(parsePlanningQuery(convertToParamMap({ scope: 'IncludedInTotal', walletIds: 'w-1' }), CURRENT).walletIds).toEqual([]);
  });

  it('reads valid params, repeated walletIds included', () => {
    const query = parsePlanningQuery(
      convertToParamMap({ month: '2027-02', horizon: '12', period: '6', currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1', 'w-2', 'w-1'] }),
      CURRENT,
    );
    expect(query).toEqual({ month: '2027-02', horizon: 12, overviewPeriod: 6, currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1', 'w-2'] });
  });

  it('replaces invalid values by the defaults instead of sending a request the API rejects', () => {
    const query = parsePlanningQuery(convertToParamMap({ month: '2026-13', horizon: '5', period: '1', scope: 'Everything', walletIds: 'w-1' }), CURRENT);
    expect(query).toEqual({ month: '2026-12', horizon: 3, overviewPeriod: 'month', currencyId: null, scope: 'SpendableIncluded', walletIds: [] });
    expect(parsePlanningQuery(convertToParamMap({ scope: 'Wallets' }), CURRENT).scope).toBe('SpendableIncluded');
  });

  it('writes only what differs from the defaults (null removes the param on merge)', () => {
    expect(toPlanningQueryParams({ month: CURRENT, horizon: 3, overviewPeriod: 'month', currencyId: null, scope: 'SpendableIncluded', walletIds: [] }, CURRENT)).toEqual({
      month: null,
      horizon: null,
      period: null,
      currencyId: null,
      scope: null,
      walletIds: null,
    });
    expect(
      toPlanningQueryParams({ month: CURRENT, horizon: 3, overviewPeriod: 'month', currencyId: null, scope: 'IncludedInTotal', walletIds: [] }, CURRENT)['scope'],
    ).toBe('IncludedInTotal');
    expect(toPlanningQueryParams({ month: '2027-01', horizon: 6, overviewPeriod: 12, currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1'] }, CURRENT)).toEqual({
      month: '2027-01',
      horizon: '6',
      period: '12',
      currencyId: 'c-1',
      scope: 'Wallets',
      walletIds: ['w-1'],
    });
  });

  it('the period of a tab: calendar — the month, matrix — horizon, Обзор — its own period (across a year end)', () => {
    const query = { month: '2026-11', horizon: 3 as const, overviewPeriod: 'month' as const, currencyId: null, scope: 'IncludedInTotal' as const, walletIds: [] };
    expect(planningPeriod(query, 'calendar')).toEqual({ from: '2026-11-01', to: '2026-11-30' });
    expect(planningPeriod(query, 'overview')).toEqual({ from: '2026-11-01', to: '2026-11-30' });
    expect(planningPeriod(query, 'matrix')).toEqual({ from: '2026-11-01', to: '2027-01-31' });
    expect(planningPeriod({ ...query, overviewPeriod: 6 }, 'overview')).toEqual({ from: '2026-11-01', to: '2027-04-30' });
    expect(planningPeriod({ ...query, overviewPeriod: 6 }, 'calendar')).toEqual({ from: '2026-11-01', to: '2026-11-30' });
    expect(planningPeriod({ ...query, month: '2027-01', horizon: 12 }, 'matrix')).toEqual({ from: '2027-01-01', to: '2027-12-31' });
    expect(planningPeriod({ ...query, month: '2028-02', horizon: 1 }, 'matrix')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });

  it('request params always name the scope (the API default stays legacy IncludedInTotal) and send wallets only for scope=Wallets', () => {
    const query = { month: '2026-12', horizon: 3 as const, overviewPeriod: 'month' as const, currencyId: null, scope: 'SpendableIncluded' as const, walletIds: [] };
    expect(toFinancialPlanParams(query, 'calendar')).toEqual({
      from: '2026-12-01',
      to: '2026-12-31',
      currencyId: undefined,
      scope: 'SpendableIncluded',
      walletIds: undefined,
    });
    expect(toFinancialPlanParams({ ...query, scope: 'IncludedInTotal' }, 'calendar').scope).toBe('IncludedInTotal');
    expect(toFinancialPlanParams({ ...query, scope: 'Wallets', walletIds: ['w-1'], currencyId: 'c-1' }, 'calendar')).toEqual({
      from: '2026-12-01',
      to: '2026-12-31',
      currencyId: 'c-1',
      scope: 'Wallets',
      walletIds: ['w-1'],
    });
  });
});

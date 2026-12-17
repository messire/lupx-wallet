import { describe, expect, it } from 'vitest';
import { SavedPlanEntry } from '../../../data-access/financial-plans/financial-plans-api.models';
import { GROUP_KINDS, auditLink, sourceLink } from './saved-plan-cabinet.logic';
import {
  SAVED_PLAN_ENTRY_KIND_LABELS,
  EMPTY_SAVED_PLAN_SOURCES,
  entryName,
  entryWrite,
  templateWrite,
  withFundBudget,
  withLink,
  withMonthFundBudget,
} from './saved-plans.logic';

const debt: SavedPlanEntry = { kind: 'DebtRepayment', sourceId: 'd-key', name: null, amount: '100', operationTypeIds: [], excluded: false, currencyId: 'c-usd' };
const bike: SavedPlanEntry = { kind: 'GoalSaving', sourceId: 'f-bike', name: null, amount: '100', operationTypeIds: [], excluded: false, currencyId: 'c-usd' };
const link: SavedPlanEntry = { kind: 'Fund', sourceId: 'f-old', name: null, amount: null, operationTypeIds: [], excluded: false };

/** #126/#127: the plan's own budget items keep their amount and currency through every write; the debt budget is one a month. */
describe('saved plans logic — goal saving and debt repayment items', () => {
  it('a rewrite of the template keeps the amount and currency of the items (no name, no types)', () => {
    expect(templateWrite([debt, bike, link])).toEqual([
      { kind: 'DebtRepayment', sourceId: 'd-key', amount: '100', currencyId: 'c-usd' },
      { kind: 'GoalSaving', sourceId: 'f-bike', amount: '100', currencyId: 'c-usd' },
      { kind: 'Fund', sourceId: 'f-old' },
    ]);
    expect(withLink([debt], 'PlannedTransaction', 'p-1')[0]).toEqual({ kind: 'DebtRepayment', sourceId: 'd-key', amount: '100', currencyId: 'c-usd' });
    expect(entryWrite({ ...bike, excluded: true })).toEqual({ kind: 'GoalSaving', sourceId: 'f-bike', excluded: true });
  });

  it('the debt budget is added without a key, a second one replaces the first (its key kept)', () => {
    expect(withFundBudget([link], { kind: 'DebtRepayment', sourceId: null, amount: ' 200 ', currencyId: 'c-eur' })).toEqual([
      { kind: 'Fund', sourceId: 'f-old' },
      { kind: 'DebtRepayment', amount: '200', currencyId: 'c-eur' },
    ]);
    expect(withFundBudget([debt, bike], { kind: 'DebtRepayment', sourceId: null, amount: '0', currencyId: 'c-usd' })).toEqual([
      { kind: 'DebtRepayment', sourceId: 'd-key', amount: '0', currencyId: 'c-usd' },
      { kind: 'GoalSaving', sourceId: 'f-bike', amount: '100', currencyId: 'c-usd' },
    ]);
  });

  it('a goal saving is keyed by its fund: the same goal changes, another goal is added', () => {
    expect(withFundBudget([bike], { kind: 'GoalSaving', sourceId: 'f-bike', amount: '150', currencyId: 'c-usd' })).toEqual([
      { kind: 'GoalSaving', sourceId: 'f-bike', amount: '150', currencyId: 'c-usd' },
    ]);
    expect(withFundBudget([bike], { kind: 'GoalSaving', sourceId: 'f-car', amount: '50', currencyId: 'c-usd' })).toHaveLength(2);
  });

  it('a month override replaces the item only in that month (0 — skip), other override entries stay', () => {
    const plan = {
      overrides: [
        {
          month: '2027-03',
          closed: false,
          entries: [
            { ...debt, amount: '50' },
            { kind: 'Everyday' as const, sourceId: 'e-1', name: 'Еда', amount: '400', operationTypeIds: ['t'], excluded: false },
          ],
        },
      ],
    } as never;
    expect(withMonthFundBudget(plan, '2027-03', { kind: 'DebtRepayment', sourceId: 'd-key', amount: '0', currencyId: 'c-usd' })).toEqual([
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '400', operationTypeIds: ['t'] },
      { kind: 'DebtRepayment', sourceId: 'd-key', amount: '0', currencyId: 'c-usd' },
    ]);
    expect(withMonthFundBudget(plan, '2027-04', { kind: 'GoalSaving', sourceId: 'f-bike', amount: '30', currencyId: 'c-usd' })).toEqual([
      { kind: 'GoalSaving', sourceId: 'f-bike', amount: '30', currencyId: 'c-usd' },
    ]);
  });

  it('names, the group kinds and the links of the items', () => {
    expect(SAVED_PLAN_ENTRY_KIND_LABELS.DebtRepayment).toBe('Погашение долгов');
    expect(SAVED_PLAN_ENTRY_KIND_LABELS.GoalSaving).toBe('Накопление на цель');
    expect(GROUP_KINDS.Goals).toEqual(['GoalSaving', 'DebtRepayment', 'Fund']);
    const sources = { ...EMPTY_SAVED_PLAN_SOURCES, Fund: [{ id: 'f-bike', name: 'Велосипед' }] };
    expect(entryName(debt, sources)).toBe('Погашение долгов');
    expect(entryName(bike, sources)).toBe('Велосипед');
    expect(sourceLink('GoalSaving', 'f-bike')).toEqual({ path: '/funds', query: { fundId: 'f-bike' } });
    expect(auditLink('GoalSaving', 'f-bike')?.query).toEqual({ entityType: 'Fund', entityId: 'f-bike' });
    expect(sourceLink('DebtRepayment', 'd-key')).toBeNull();
  });
});

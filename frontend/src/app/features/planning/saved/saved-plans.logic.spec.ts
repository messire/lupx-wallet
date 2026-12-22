import { SavedPlanEntry } from '../../../data-access/financial-plans/financial-plans-api.models';
import {
  attachWrite,
  entryWrite,
  monthExcluded,
  monthLabel,
  monthOverrideKeys,
  periodFromMonths,
  periodLabel,
  historyLabel,
  savedPlanActions,
  templateWrite,
  withEveryday,
  withEverydayAmount,
  withLimitAmount,
  withLink,
  withMonthLimitAmount,
  withMonthAmount,
  withMonthEveryday,
  withMonthExcluded,
  withMonthLink,
  withoutEntry,
  withoutMonthOverride,
} from './saved-plans.logic';

const everyday: SavedPlanEntry = { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-1'], excluded: false };
const link: SavedPlanEntry = { kind: 'PlannedTransaction', sourceId: 'p-1', name: null, amount: null, operationTypeIds: [], excluded: false };

describe('saved plans logic', () => {
  it('builds the period from two months, including a leap February', () => {
    expect(periodFromMonths('2028-01', '2028-12')).toEqual({ from: '2028-01-01', to: '2028-12-31' });
    expect(periodFromMonths('2028-02', '2028-02')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
    expect(periodFromMonths('2027-02', '2027-02')).toEqual({ from: '2027-02-01', to: '2027-02-28' });
    expect(periodFromMonths('2028-02', '2029-01')).toEqual({ from: '2028-02-01', to: '2029-01-31' });
    expect(periodFromMonths('2027-13', '2027-12')).toBeNull();
    expect(periodFromMonths('', '2027-12')).toBeNull();
  });

  it('labels months and periods', () => {
    expect(monthLabel('2027-01')).toBe('январь 2027');
    expect(periodLabel({ from: '2027-01-01', to: '2027-12-31' })).toBe('январь – декабрь 2027');
    expect(periodLabel({ from: '2028-02-01', to: '2029-01-31' })).toBe('февраль 2028 – январь 2029');
    expect(periodLabel({ from: '2028-02-01', to: '2028-02-29' })).toBe('февраль 2028');
  });

  it('keeps the keys of the template entries and adds a new assignment without one', () => {
    expect(templateWrite([everyday, link])).toEqual([
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-1'] },
      { kind: 'PlannedTransaction', sourceId: 'p-1' },
    ]);
    expect(withEveryday([link], { name: ' Кафе ', amount: '200 ', operationTypeIds: ['t-2'] })).toEqual([
      { kind: 'PlannedTransaction', sourceId: 'p-1' },
      { kind: 'Everyday', name: 'Кафе', amount: '200', operationTypeIds: ['t-2'] },
    ]);
    expect(withoutEntry([everyday, link], 'e-1')).toEqual([{ kind: 'PlannedTransaction', sourceId: 'p-1' }]);
  });

  it('offers the commands of each status', () => {
    // #114: an open plan is edited and archived; only an archived plan is deleted.
    expect(savedPlanActions('Open')).toEqual({ archive: true, remove: false, edit: true });
    expect(savedPlanActions('Archived')).toEqual({ archive: false, remove: true, edit: false });
  });

  it('labels a history record by its action, a revision approved before #114 as approved', () => {
    expect(historyLabel({ kind: 'Change', action: 'TemplateChanged' })).toBe('Шаблон');
    expect(historyLabel({ kind: 'Change', action: 'Archived' })).toBe('В архив');
    expect(historyLabel({ kind: 'Approved', action: null })).toBe('Утверждено');
  });

  it('links an existing source once and edits an everyday amount in the template', () => {
    expect(withLink([everyday], 'Loan', 'l-1')).toEqual([
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-1'] },
      { kind: 'Loan', sourceId: 'l-1' },
    ]);
    expect(withLink([everyday, link], 'PlannedTransaction', 'p-1')).toHaveLength(2);
    expect(withEverydayAmount([everyday, link], 'e-1', ' 750 ')[0]).toEqual(
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '750', operationTypeIds: ['t-1'] },
    );
  });

  it('writes the overrides of one month without touching the others', () => {
    const plan = {
      overrides: [
        { month: '2027-02', closed: false, hasOverride: true, entries: [{ ...link, excluded: true }] },
        { month: '2027-03', closed: false, hasOverride: true, entries: [{ ...everyday, amount: '900' }] },
      ],
    };
    expect(withMonthExcluded(plan, '2027-03', 'Loan', 'l-1')).toEqual([
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-1'] },
      { kind: 'Loan', sourceId: 'l-1', excluded: true },
    ]);
    expect(withMonthAmount(plan, '2027-02', everyday, '300')).toEqual([
      { kind: 'PlannedTransaction', sourceId: 'p-1', excluded: true },
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '300', operationTypeIds: ['t-1'] },
    ]);
    expect(withMonthLink(plan, '2027-04', 'PlannedTransaction', 'p-9')).toEqual([{ kind: 'PlannedTransaction', sourceId: 'p-9' }]);
    expect(withMonthEveryday(plan, '2027-04', { name: ' Одежда ', amount: '400', operationTypeIds: ['t-2'] })).toEqual([
      { kind: 'Everyday', name: 'Одежда', amount: '400', operationTypeIds: ['t-2'] },
    ]);
    expect(withoutMonthOverride(plan, '2027-02', 'PlannedTransaction', 'p-1')).toEqual([]);
    expect([...monthOverrideKeys(plan, '2027-03')]).toEqual(['Everyday:e-1']);
    expect(monthExcluded(plan, '2027-02').map((entry) => entry.sourceId)).toEqual(['p-1']);
  });

  describe('#143: a category limit keeps the plan\'s own amount', () => {
    const category = (amount: string | null, currencyId?: string): SavedPlanEntry => ({ kind: 'BudgetCategory', sourceId: 'cat', name: null, amount, operationTypeIds: [], excluded: false, currencyId });

    it('the amount of the template is sent back with every write (an explicit 0 too); a limit without an amount stays without it', () => {
      expect(templateWrite([category('100'), category('0'), category(null)])).toEqual([
        { kind: 'BudgetCategory', sourceId: 'cat', amount: '100' },
        { kind: 'BudgetCategory', sourceId: 'cat', amount: '0' },
        { kind: 'BudgetCategory', sourceId: 'cat' },
      ]);
      // Another entry of the template changes: the limit of the category is not lost.
      expect(withEverydayAmount([everyday, category('100')], 'e-1', '700')[1]).toEqual({ kind: 'BudgetCategory', sourceId: 'cat', amount: '100' });
    });

    it('the template amount and the month amount are written apart; the other months and entries are not touched', () => {
      expect(withLimitAmount([everyday, category(null)], 'cat', ' 120 ')).toEqual([
        { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-1'] },
        { kind: 'BudgetCategory', sourceId: 'cat', amount: '120' },
      ]);
      const plan = { overrides: [{ month: '2027-02', closed: false, hasOverride: true, entries: [category('150'), { ...everyday, amount: '900' }] }] };
      expect(withMonthLimitAmount(plan, '2027-02', 'cat', '0')).toEqual([
        { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-1'] },
        { kind: 'BudgetCategory', sourceId: 'cat', amount: '0' },
      ]);
      expect(withMonthLimitAmount(plan, '2027-03', 'cat', '80')).toEqual([{ kind: 'BudgetCategory', sourceId: 'cat', amount: '80' }]);
      // «Вернуть к шаблону»: only the month amount of the category goes.
      expect(withoutMonthOverride(plan, '2027-02', 'BudgetCategory', 'cat')).toEqual([
        { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-1'] },
      ]);
    });

    it('a month amount carried over in the budget currency (no rate) is sent back as stored when another entry of the month changes', () => {
      expect(entryWrite(category('90', 'c-gbp'))).toEqual({ kind: 'BudgetCategory', sourceId: 'cat', amount: '90', currencyId: 'c-gbp' });
      const plan = { overrides: [{ month: '2027-02', closed: false, hasOverride: true, entries: [category('90', 'c-gbp')] }] };
      expect(withMonthExcluded(plan, '2027-02', 'Loan', 'l-1')[0]).toEqual({ kind: 'BudgetCategory', sourceId: 'cat', amount: '90', currencyId: 'c-gbp' });
    });

    it('a category is linked with its amount (the template or one month); linked again — nothing to write', () => {
      expect(withLink([everyday], 'BudgetCategory', 'cat', '100')[1]).toEqual({ kind: 'BudgetCategory', sourceId: 'cat', amount: '100' });
      expect(withLink([everyday], 'BudgetCategory', 'cat')[1]).toEqual({ kind: 'BudgetCategory', sourceId: 'cat' });
      expect(withLink([everyday], 'Loan', 'l-1', '100')[1]).toEqual({ kind: 'Loan', sourceId: 'l-1' });
      const plan = { template: [everyday], overrides: [] };
      expect(attachWrite(plan, 'BudgetCategory', 'cat', { scope: 'month', month: '2027-02' }, '70')).toEqual({
        scope: 'month',
        month: '2027-02',
        entries: [{ kind: 'BudgetCategory', sourceId: 'cat', amount: '70' }],
      });
      expect(attachWrite({ template: [category('100')], overrides: [] }, 'BudgetCategory', 'cat', { scope: 'template' }, '70')).toBeNull();
    });
  });
});

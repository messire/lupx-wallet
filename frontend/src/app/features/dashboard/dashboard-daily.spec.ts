import { DailyFinance } from '../../data-access/reporting/daily-finance.models';
import { BlockState } from './dashboard.models';
import { buildDashboardDailyViewModel } from './dashboard-daily';
import { dailyFinanceFixture, usd } from './dashboard.testing';

const money = (value: { amount: string }) => `${value.amount} USD`;
const success = (data: DailyFinance): BlockState<DailyFinance> => ({ status: 'success', data, error: null, stale: false });
const limit = (overrides: Partial<DailyFinance['dailyLimit']>) => ({ ...dailyFinanceFixture().dailyLimit, ...overrides });

describe('buildDashboardDailyViewModel', () => {
  it('passes the server amounts through as text without computing anything', () => {
    const metrics = buildDashboardDailyViewModel(success(dailyFinanceFixture()), money).metrics!;
    expect(metrics.limit.text).toBe('80 USD');
    expect(metrics.today.text).toBe('100.00 USD');
    expect(metrics.week.text).toBe('250.00 USD');
    expect(metrics.month.text).toBe('900.00 USD');
    expect(metrics.freeEnd.text).toBe('1200.00 USD');
    expect(metrics.available.text).toBe('1600.00 USD');
    expect(metrics.limit.caption).toBe('20 дн. · до 31 декабря');
    expect(metrics.weekCaption).toBe('с 7 декабря');
    expect(metrics.monthEndCaption).toBe('на 31 декабря');
    expect(metrics.limit.deficitText).toBeNull();
    expect(metrics.reasons).toEqual([]);
  });

  it.each([
    [limit({ limitingFactor: 'FreeNow', limitingDate: null }), '20 дн. · по свободному остатку'],
    [limit({ limitingFactor: 'AssignedBudget', limitingDate: null }), '20 дн. · по плану'],
    [limit({ limitingFactor: 'Trajectory', limitingDate: '2026-12-20' }), '20 дн. · ограничение 20 декабря'],
    [limit({ amount: null, limitingFactor: null, limitingDate: null }), '20 дн. · данные неполные'],
  ])('names what bounds the limit (%#)', (dailyLimit, caption) => {
    const vm = buildDashboardDailyViewModel(success(dailyFinanceFixture({ dailyLimit })), money);
    expect(vm.metrics!.limit.caption).toBe(caption);
  });

  it('marks an unavailable limit, a negative month end and collects distinct reasons of partial values', () => {
    const partial = { status: 'Partial' as const, reasons: ['Счета без курса не учтены'] };
    const vm = buildDashboardDailyViewModel(
      success(
        dailyFinanceFixture({
          freeEnd: usd('-50.00'),
          freeEndCoverage: partial,
          spending: { ...dailyFinanceFixture().spending, coverage: { status: 'Partial', reasons: ['Расходы без курса не учтены: 1'] } },
          dailyLimit: limit({ amount: null, coverage: partial, deficit: usd('50.00') }),
        }),
      ),
      money,
    );
    const metrics = vm.metrics!;
    expect(metrics.limit.text).toBe('—');
    expect(metrics.limit.unavailable).toBe(true);
    expect(metrics.limit.deficitText).toBe('50.00 USD');
    expect(metrics.freeEnd.negative).toBe(true);
    expect(metrics.freeEnd.partial).toBe(true);
    expect(metrics.today.partial).toBe(true);
    expect(metrics.reasons).toEqual(['Расходы без курса не учтены: 1', 'Счета без курса не учтены']);
  });

  it('#99: unknown B — «Доступно до конца месяца» is «—» and partial, never the mandatory free as exact; freeEnd stays', () => {
    const partial = { status: 'Partial' as const, reasons: ['«Еда»: Нет курса для части сумм'] };
    const vm = buildDashboardDailyViewModel(
      success(
        dailyFinanceFixture({
          availableToMonthEnd: null,
          availableCoverage: partial,
          dailyLimit: limit({ amount: null, coverage: partial }),
        }),
      ),
      money,
    );
    const metrics = vm.metrics!;
    expect(metrics.available.text).toBe('—');
    expect(metrics.available.partial).toBe(true);
    expect(metrics.available.negative).toBe(false);
    expect(metrics.freeEnd.text).toBe('1200.00 USD');
    expect(metrics.reasons).toEqual(['«Еда»: Нет курса для части сумм']);
  });

  it('#99: B = 0 is shown as an exact 0, not as unknown', () => {
    const vm = buildDashboardDailyViewModel(success(dailyFinanceFixture({ availableToMonthEnd: usd('0') })), money);
    expect(vm.metrics!.available.text).toBe('0 USD');
    expect(vm.metrics!.available.partial).toBe(false);
  });

  it('shows no plan line without an active saved plan (the limit as before R4)', () => {
    expect(buildDashboardDailyViewModel(success(dailyFinanceFixture()), money).metrics!.plan).toBeNull();
  });

  it('shows B of the active plan and links to the plan', () => {
    const assignedBudget = { status: 'Applied' as const, planId: 'fp-1', planName: 'Год', amount: usd('600'), reasons: [] };
    const plan = buildDashboardDailyViewModel(success(dailyFinanceFixture({ assignedBudget })), money).metrics!.plan!;
    expect(plan).toEqual({ title: 'План «Год»', text: 'Остаток назначенного 600 USD', applied: true, mismatch: false, link: '/planning/saved/fp-1' });
  });

  it('makes a scope or currency mismatch visible with the server reason', () => {
    const assignedBudget = { status: 'ScopeMismatch' as const, planId: 'fp-1', planName: 'Год', amount: null, reasons: ['Область плана — весь баланс'] };
    const plan = buildDashboardDailyViewModel(success(dailyFinanceFixture({ assignedBudget })), money).metrics!.plan!;
    expect(plan.mismatch).toBe(true);
    expect(plan.applied).toBe(false);
    expect(plan.text).toBe('Область плана — весь баланс');

    const empty = { status: 'NoAssignments' as const, planId: 'fp-1', planName: 'Год', amount: null, reasons: [] };
    const noAssignments = buildDashboardDailyViewModel(success(dailyFinanceFixture({ assignedBudget: empty })), money).metrics!.plan!;
    expect(noAssignments).toEqual(expect.objectContaining({ mismatch: false, applied: false, text: 'В этом месяце нет повседневных назначений' }));

    // #114: no plan in the month — no line; open plans from before #114 overlap — no exact B, the server's reason is shown.
    const none = { status: 'NoPlan' as const, planId: null, planName: null, amount: null, reasons: [] };
    expect(buildDashboardDailyViewModel(success(dailyFinanceFixture({ assignedBudget: none })), money).metrics!.plan).toBeNull();
    const reason = 'Пересекаются планы «Год» и «Черновик» (2026-12)';
    const conflict = { status: 'Conflict' as const, planId: null, planName: null, amount: null, reasons: [reason] };
    expect(buildDashboardDailyViewModel(success(dailyFinanceFixture({ assignedBudget: conflict })), money).metrics!.plan).toEqual(
      expect.objectContaining({ title: 'Планы пересекаются', text: reason, applied: false, mismatch: true, link: '/planning/saved' }),
    );
  });

  it('has no metrics while loading or without a primary wallet', () => {
    expect(buildDashboardDailyViewModel({ status: 'loading', data: null, error: null, stale: false }, money).metrics).toBeNull();
    expect(buildDashboardDailyViewModel({ status: 'no-primary', data: null, error: null, stale: false }, money).metrics).toBeNull();
  });
});

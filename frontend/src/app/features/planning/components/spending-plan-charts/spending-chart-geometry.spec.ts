import { ORACLE_DAYS } from '../../spending/spending-plans.testing';
import { CHART_WIDTH, spendingChartGeometry } from './spending-chart-geometry';

const days = ORACLE_DAYS.map(({ index: _index, partial: _partial, ...day }) => day);

describe('spending chart geometry', () => {
  it('daily: a plan bar for every day, actual bars only up to today; the future is marked from day 7', () => {
    const geometry = spendingChartGeometry('daily', days, '50')!;
    expect(geometry.bars.filter((bar) => bar.kind === 'plan')).toHaveLength(20);
    expect(geometry.bars.filter((bar) => bar.kind === 'actual')).toHaveLength(6);
    expect(geometry.futureX).toBe((CHART_WIDTH / 20) * 6);
    expect(geometry.today).toEqual({ x: (CHART_WIDTH / 20) * 5, width: CHART_WIDTH / 20 });
  });

  it('deviation: overspend days go below the zero line', () => {
    const geometry = spendingChartGeometry('deviation', days, '50')!;
    const overspend = geometry.bars.filter((bar) => bar.kind === 'overspend');
    expect(overspend).toHaveLength(2);
    overspend.forEach((bar) => expect(bar.y).toBeGreaterThanOrEqual(geometry.zeroY - 0.001));
    expect(geometry.lineA.startsWith('M')).toBe(true);
  });

  it('cumulative and dynamic lines stop where the server has no value', () => {
    const cumulative = spendingChartGeometry('cumulative', days, '50')!;
    expect(cumulative.lineB.split('L')).toHaveLength(6);
    const dynamic = spendingChartGeometry('dynamic', days, '50')!;
    expect(dynamic.lineB.split('L')).toHaveLength(5);
  });

  it('draws nothing without days', () => {
    expect(spendingChartGeometry('daily', [], '50')).toBeNull();
  });
});

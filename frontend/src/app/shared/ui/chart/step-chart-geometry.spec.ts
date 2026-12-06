import { describe, expect, it } from 'vitest';
import { daysBetween, domainFittedAbove, middleDate, plotValue, stepChartGeometry } from './step-chart-geometry';

const day = (date: string, amount: string) => ({ date, expectedBalance: { amount }, isNegative: amount.startsWith('-') });

describe('stepChartGeometry', () => {
  it('returns null without days', () => {
    expect(stepChartGeometry({ days: [], from: '2026-12-01', to: '2026-12-31' }, { width: 100, height: 100 })).toBeNull();
  });

  it('draws a step line (H then V), extended to the right edge, zero inside the default scale', () => {
    const g = stepChartGeometry(
      { days: [day('2026-12-01', '100'), day('2026-12-11', '-100')], from: '2026-12-01', to: '2026-12-21' },
      { width: 200, height: 100 },
    )!;
    expect(g.linePath).toBe('M 0 0 H 100 V 100 H 200');
    expect(g.zeroY).toBe(50);
    expect(g.areaTo(50)).toBe('M 0 0 H 100 V 100 H 200 V 50 H 0 Z');
  });

  it('places the minimum ONLY on the server minBalanceDate — equal lows never pick the client-side first one', () => {
    const days = [day('2026-12-01', '500'), day('2026-12-05', '100'), day('2026-12-09', '100'), day('2026-12-12', '300')];
    const withServer = stepChartGeometry({ days, from: '2026-12-01', to: '2026-12-31', minBalanceDate: '2026-12-09' }, { width: 300, height: 100 })!;
    expect(withServer.minPoint?.date).toBe('2026-12-09');
    const without = stepChartGeometry({ days, from: '2026-12-01', to: '2026-12-31' }, { width: 300, height: 100 })!;
    expect(without.minPoint).toBeNull();
    const absent = stepChartGeometry({ days, from: '2026-12-01', to: '2026-12-31', minBalanceDate: '2027-01-15' }, { width: 300, height: 100 })!;
    expect(absent.minPoint).toBeNull();
  });

  it('shades negative periods with an inclusive `to` and a 2px minimum', () => {
    const g = stepChartGeometry(
      { days: [day('2026-12-01', '-1')], from: '2026-12-01', to: '2026-12-11', negativePeriods: [{ from: '2026-12-01', to: '2026-12-01' }, { from: '2026-12-11', to: '2026-12-11' }] },
      { width: 100, height: 10 },
    )!;
    expect(g.negativeAreas).toEqual([
      { x: 0, width: 10 },
      { x: 100, width: 2 },
    ]);
  });

  it('a single day spans the frame; padding and fitted domain keep zero out when all positive', () => {
    const g = stepChartGeometry(
      { days: [day('2026-12-01', '50')], from: '2026-12-01', to: '2026-12-01' },
      { width: 100, height: 100, padTop: 10, padBottom: 10, padLeft: 5, padRight: 5, domain: domainFittedAbove(0.25) },
    )!;
    expect(g.linePath).toBe('M 5 10 H 95');
    expect(g.zeroY).toBeNull();
    expect(g.left).toBe(5);
    expect(g.right).toBe(95);
  });

  it('marks the first negative date and the scale extremes', () => {
    const g = stepChartGeometry(
      { days: [day('2026-12-01', '10'), day('2026-12-03', '-5'), day('2026-12-05', '20')], from: '2026-12-01', to: '2026-12-05', firstNegativeDate: '2026-12-03' },
      { width: 40, height: 10 },
    )!;
    expect(g.firstNegativeX).toBe(20);
    expect(g.highest.date).toBe('2026-12-05');
    expect(g.lowest.date).toBe('2026-12-03');
  });
});

describe('date helpers', () => {
  it('daysBetween / middleDate in UTC', () => {
    expect(daysBetween('2026-03-28', '2026-03-30')).toBe(2);
    expect(middleDate('2026-12-01', '2026-12-31')).toBe('2026-12-16');
  });

  it('plotValue is 0 for malformed amounts', () => {
    expect(plotValue('12.50')).toBe(12.5);
    expect(plotValue('x')).toBe(0);
  });
});

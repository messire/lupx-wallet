import { TestBed } from '@angular/core/testing';
import { ForecastDay } from '../../../../data-access/reporting/reporting-api.models';
import { formatAmount } from '@shared/money/money';
import { ForecastChartComponent, buildForecastGeometry, daysBetween, middleDate } from './forecast-chart.component';

function day(date: string, balance: string): ForecastDay {
  return {
    date,
    netChange: { amount: '0', currencyId: 'c' },
    expectedBalance: { amount: balance, currencyId: 'c' },
    isNegative: balance.startsWith('-'),
    movements: [],
  };
}

const mixed = [day('2026-11-14', '1000.00'), day('2026-11-24', '-250.50'), day('2026-12-04', '400.00')];

describe('forecast chart geometry', () => {
  it('counts whole days between ISO dates across months', () => {
    expect(daysBetween('2026-11-14', '2026-12-14')).toBe(30);
    expect(daysBetween('2026-11-14', '2026-11-14')).toBe(0);
    expect(middleDate('2026-11-14', '2026-12-14')).toBe('2026-11-29');
  });

  it('returns null without days (no invented line)', () => {
    expect(buildForecastGeometry([], '2026-11-14', '2026-12-14', [])).toBeNull();
  });

  it('builds a step line from the server days only: horizontal holds and vertical jumps, no diagonals', () => {
    const geometry = buildForecastGeometry(mixed, '2026-11-14', '2026-12-14', [])!;

    expect(geometry.linePath).toMatch(/^M 0 [\d.]+ H 333\.3 V [\d.]+ H 666\.7 V [\d.]+ H 1000$/);
    expect(geometry.linePath).not.toContain(' L ');
    expect(geometry.areaPath.startsWith(geometry.linePath)).toBe(true);
    expect(geometry.areaPath).toContain(` V ${geometry.zeroY} `);
  });

  it('keeps exact string labels and puts zero between the max and the min', () => {
    const geometry = buildForecastGeometry(mixed, '2026-11-14', '2026-12-14', [{ from: '2026-11-24', to: '2026-12-03' }])!;

    expect(geometry.maxLabel).toBe(formatAmount('1000.00'));
    expect(geometry.minLabel).toBe('-250.50');
    expect(geometry.topLabel).toBe(geometry.maxLabel);
    expect(geometry.bottomLabel).toBe('-250.50');
    expect(geometry.points.map((point) => point.negative)).toEqual([false, true, false]);
    expect(geometry.zeroY).toBeGreaterThan(geometry.points[0].y);
    expect(geometry.zeroY).toBeLessThan(geometry.points[1].y);
    expect(geometry.zeroPercent).toBeGreaterThan(0);
    expect(geometry.zeroPercent).toBeLessThan(100);
  });

  it('shades a negative period through its inclusive last day', () => {
    const geometry = buildForecastGeometry(mixed, '2026-11-14', '2026-12-14', [{ from: '2026-11-24', to: '2026-12-03' }])!;
    expect(geometry.negativeAreas).toHaveLength(1);
    expect(geometry.negativeAreas[0].x).toBeCloseTo(333.3, 1);
    expect(geometry.negativeAreas[0].width).toBeCloseTo(333.3, 0);
  });

  it('uses zero as the bottom edge when nothing is negative and as the top edge when everything is', () => {
    const positive = buildForecastGeometry([day('2026-11-14', '500'), day('2026-11-20', '700')], '2026-11-14', '2026-12-14', [])!;
    expect(positive.bottomLabel).toBe('0');
    expect(positive.zeroY).toBeGreaterThan(positive.points[0].y);

    const negative = buildForecastGeometry([day('2026-11-14', '-10'), day('2026-11-20', '-40')], '2026-11-14', '2026-12-14', [])!;
    expect(negative.topLabel).toBe('0');
    expect(negative.bottomLabel).toBe('-40');
    expect(negative.zeroY).toBeLessThan(negative.points[0].y);
  });

  it('marks the server minimum and the first negative date', () => {
    const geometry = buildForecastGeometry(mixed, '2026-11-14', '2026-12-14', [], {
      minBalanceDate: '2026-11-24',
      firstNegativeDate: '2026-11-24',
    })!;
    expect(geometry.minMarker).toEqual({ x: geometry.points[1].x, y: geometry.points[1].y });
    expect(geometry.firstNegativeX).toBeCloseTo(333.3, 1);

    const none = buildForecastGeometry(mixed, '2026-11-14', '2026-12-14', [], { minBalanceDate: '2026-01-01' })!;
    expect(none.minMarker).toBeNull();
    expect(none.firstNegativeX).toBeNull();
  });
});

describe('ForecastChartComponent', () => {
  it('renders an accessible summary, the zero line, a negative area and a legend', async () => {
    await TestBed.configureTestingModule({ imports: [ForecastChartComponent] }).compileComponents();
    const fixture = TestBed.createComponent(ForecastChartComponent);
    fixture.componentRef.setInput('days', mixed);
    fixture.componentRef.setInput('from', '2026-11-14');
    fixture.componentRef.setInput('to', '2026-12-14');
    fixture.componentRef.setInput('negativePeriods', [{ from: '2026-11-24', to: '2026-12-03' }]);
    fixture.componentRef.setInput('firstNegativeDate', '2026-11-24');
    fixture.componentRef.setInput('minBalanceDate', '2026-11-24');
    fixture.componentRef.setInput('currencyCode', 'RUB');
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    const label = element.querySelector('svg')?.getAttribute('aria-label') ?? '';
    expect(label).toContain('Ступенчатый');
    expect(label).toContain('минимум -250.50 RUB');
    expect(label).toContain('первый — с 24.11.2026');
    expect(element.querySelector('.forecast-chart__zero')).not.toBeNull();
    expect(element.querySelectorAll('.forecast-chart__negative')).toHaveLength(1);
    expect(element.querySelector('.forecast-chart__first-negative')).not.toBeNull();
    expect(element.querySelector('.forecast-chart__min')).not.toBeNull();
    expect(element.querySelector('figcaption')?.textContent).toContain('Период с отрицательным остатком');
  });
});

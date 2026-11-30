import { TestBed } from '@angular/core/testing';
import { formatAmount } from '@shared/money/money';
import { forecastFixture, usd } from '../../dashboard.testing';
import { CHART_WIDTH, ForecastStepChartComponent, buildStepChartGeometry } from './forecast-step-chart.component';

describe('buildStepChartGeometry', () => {
  it('builds a step path from the server points only: horizontal holds and vertical jumps, no diagonal interpolation', () => {
    const data = forecastFixture();
    const geometry = buildStepChartGeometry(data.days, data.from, data.to, [])!;

    // 2026-11-30 → 2026-12-10 is 10 of 30 days → x = 200 of 600.
    expect(geometry.points.map((point) => point.x)).toEqual([0, 200]);
    expect(geometry.linePath).toMatch(/^M 0 [\d.]+ H 200 V [\d.]+ H 600$/);
    expect(geometry.linePath).not.toMatch(/ L /);
    expect(geometry.areaPath.startsWith(geometry.linePath)).toBe(true);
  });

  it('always keeps the zero line inside the scale and between the max and the min', () => {
    const data = forecastFixture();
    const geometry = buildStepChartGeometry(data.days, data.from, data.to, [])!;
    const [high, low] = geometry.points.map((point) => point.y);
    expect(geometry.zeroY).toBeGreaterThan(high);
    expect(geometry.zeroY).toBeLessThan(low);

    const positive = buildStepChartGeometry(
      [{ ...data.days[0], expectedBalance: usd('500') }],
      data.from,
      data.to,
      [],
    )!;
    expect(positive.zeroY).toBeGreaterThan(positive.points[0].y);
  });

  it('marks negative periods with an inclusive last day and keeps exact strings for labels', () => {
    const data = forecastFixture();
    const geometry = buildStepChartGeometry(data.days, data.from, data.to, data.negativePeriods)!;
    expect(geometry.negativeAreas).toEqual([{ x: 200, width: CHART_WIDTH - 200 }]);
    expect(geometry.maxLabel).toBe(formatAmount('1000.00'));
    expect(geometry.minLabel).toBe('-200.00');
  });

  it('returns null without points (no invented line)', () => {
    expect(buildStepChartGeometry([], '2026-11-30', '2026-12-30', [])).toBeNull();
  });
});

describe('ForecastStepChartComponent', () => {
  it('renders an accessible summary and a per-day table alternative', async () => {
    await TestBed.configureTestingModule({ imports: [ForecastStepChartComponent] }).compileComponents();
    const fixture = TestBed.createComponent(ForecastStepChartComponent);
    const data = forecastFixture();
    fixture.componentRef.setInput('days', data.days);
    fixture.componentRef.setInput('from', data.from);
    fixture.componentRef.setInput('to', data.to);
    fixture.componentRef.setInput('negativePeriods', data.negativePeriods);
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    const label = element.querySelector('svg')?.getAttribute('aria-label') ?? '';
    expect(label).toContain('минимум -200.00 USD');
    expect(label).toContain('отрицательным остатком');
    expect(element.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(element.querySelector('tbody')?.textContent).toContain('ниже нуля');
  });
});

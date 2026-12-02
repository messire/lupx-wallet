import { TestBed } from '@angular/core/testing';
import { BalanceSnapshot } from '../../../../data-access/balance-history/balance-history-api.models';
import { BalanceChartComponent, buildBalanceGeometry } from './balance-chart.component';

const snap = (date: string, amount: string): BalanceSnapshot => ({ walletId: 'w', accountId: 'w', date, balance: { amount, currencyId: 'c' } });

describe('buildBalanceGeometry', () => {
  it('returns null without snapshots (no invented line)', () => {
    expect(buildBalanceGeometry([], '2026-01-01', '2026-01-10')).toBeNull();
  });

  it('draws consecutive days as one step run and starts a new run after a missing day', () => {
    const geometry = buildBalanceGeometry(
      [snap('2026-01-01', '100'), snap('2026-01-02', '150'), snap('2026-01-05', '120'), snap('2026-01-06', '90')],
      '2026-01-01',
      '2026-01-10',
    )!;
    expect(geometry.segments).toBe(2);
    expect(geometry.linePath.match(/M /g)).toHaveLength(2);
    expect(geometry.linePath).not.toContain(' L ');
    expect(geometry.isolated).toHaveLength(0);
  });

  it('sorts by date and marks isolated days as dots', () => {
    const geometry = buildBalanceGeometry([snap('2026-01-08', '10'), snap('2026-01-01', '5')], '2026-01-01', '2026-01-10')!;
    expect(geometry.segments).toBe(2);
    expect(geometry.isolated).toHaveLength(2);
    expect(geometry.isolated[0].x).toBeLessThan(geometry.isolated[1].x);
  });

  it('keeps zero inside the scale and uses exact strings for the edges', () => {
    const geometry = buildBalanceGeometry([snap('2026-01-01', '300.00'), snap('2026-01-02', '-50.00')], '2026-01-01', '2026-01-02')!;
    expect(geometry.topLabel).toBe('300.00');
    expect(geometry.bottomLabel).toBe('-50.00');
    expect(geometry.zeroPercent).toBeGreaterThan(0);
    expect(geometry.zeroPercent).toBeLessThan(100);

    const positive = buildBalanceGeometry([snap('2026-01-01', '300.00')], '2026-01-01', '2026-01-02')!;
    expect(positive.bottomLabel).toBe('0');
  });

  it('shades the days before the accounting start date', () => {
    const geometry = buildBalanceGeometry([snap('2026-01-01', '0')], '2026-01-01', '2026-01-10', '2026-01-06')!;
    expect(geometry.beforeStart).toEqual({ x: 0, width: 500 });
    expect(buildBalanceGeometry([snap('2026-01-01', '0')], '2026-01-01', '2026-01-10', '2025-12-01')!.beforeStart).toBeNull();
  });
});

describe('BalanceChartComponent', () => {
  it('describes the actual balance (not free funds) and mentions gaps', async () => {
    await TestBed.configureTestingModule({ imports: [BalanceChartComponent] }).compileComponents();
    const fixture = TestBed.createComponent(BalanceChartComponent);
    fixture.componentRef.setInput('snapshots', [snap('2026-01-01', '100'), snap('2026-01-04', '80')]);
    fixture.componentRef.setInput('from', '2026-01-01');
    fixture.componentRef.setInput('to', '2026-01-10');
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    const label = element.querySelector('svg')?.getAttribute('aria-label') ?? '';
    expect(label).toContain('Фактический баланс');
    expect(label).toContain('пропуски');
    expect(label).not.toContain('Свободно');
    expect(element.querySelector('figcaption')?.textContent).toContain('Разрывы линии');
  });
});

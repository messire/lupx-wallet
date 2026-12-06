import { TestBed } from '@angular/core/testing';
import { AnalyticsBalanceHistoryIntent, AnalyticsBalanceHistoryViewModel } from '../../view-models/analytics-balance-history.view-model';
import { BalanceHistoryPanelComponent } from './balance-history-panel.component';

const baseVm: AnalyticsBalanceHistoryViewModel = {
  countLabel: null,
  presets: [7, 30, 90].map((days) => ({ days, label: `${days} дней`, active: days === 30 })),
  range: { from: '2026-01-01', to: '2026-01-31' },
  loading: false,
  validationError: null,
  period: null,
  loadError: null,
  chart: null,
  rows: [],
  hasMore: false,
  tableLabel: 'История баланса кошелька «Наличные»',
};

describe('BalanceHistoryPanelComponent (default renderer of analytics.balance-history)', () => {
  function create(vm: AnalyticsBalanceHistoryViewModel) {
    const fixture = TestBed.createComponent(BalanceHistoryPanelComponent);
    fixture.componentRef.setInput('vm', vm);
    const intents: AnalyticsBalanceHistoryIntent[] = [];
    fixture.componentInstance.action.subscribe((intent) => intents.push(intent));
    fixture.detectChanges();
    return { fixture, intents };
  }

  it('mirrors the owner range without echoing it back and reports field edits as `range`', () => {
    const { fixture, intents } = create(baseVm);
    expect(fixture.componentInstance.rangeForm.getRawValue()).toEqual({ from: '2026-01-01', to: '2026-01-31' });
    expect(intents).toEqual([]);

    fixture.componentInstance.rangeForm.controls.to.setValue('2026-02-28');
    expect(intents).toEqual([{ type: 'range', from: '2026-01-01', to: '2026-02-28' }]);

    fixture.componentRef.setInput('vm', { ...baseVm, range: { from: '', to: '' } });
    fixture.detectChanges();
    expect(fixture.componentInstance.rangeForm.getRawValue()).toEqual({ from: '', to: '' });
    expect(intents).toHaveLength(1);
  });

  it('reports presets, submit and «Загрузить ещё» as intents', () => {
    const { fixture, intents } = create({
      ...baseVm,
      period: { fromText: '01.01.2026', toText: '31.01.2026', presetDays: null },
      rows: [{ date: '2026-01-01', dateText: '01.01.2026', balanceText: '10.00 RUB', negative: false, beforeStart: false, noRateText: null }],
      hasMore: true,
    });
    const element = fixture.nativeElement as HTMLElement;
    (element.querySelectorAll('.segmented__item')[0] as HTMLButtonElement).click();
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    (element.querySelector('.load-more button') as HTMLButtonElement).click();
    expect(intents).toEqual([{ type: 'preset', days: 7 }, { type: 'show' }, { type: 'load-more' }]);
    expect(element.querySelector('.segmented__item[aria-pressed="true"]')?.textContent).toContain('30 дней');
  });
});

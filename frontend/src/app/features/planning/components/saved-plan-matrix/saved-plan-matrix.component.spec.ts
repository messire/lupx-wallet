import { ComponentFixture, TestBed } from '@angular/core/testing';
import { amounts, matrixFixture, matrixMonthFixture } from '../../saved/saved-plans.testing';
import { SavedPlanMatrixComponent } from './saved-plan-matrix.component';

describe('SavedPlanMatrixComponent', () => {
  let fixture: ComponentFixture<SavedPlanMatrixComponent>;

  function element(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function text(): string {
    return (element().textContent ?? '').replace(/\s+/g, ' ');
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SavedPlanMatrixComponent] }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanMatrixComponent);
    fixture.componentRef.setInput('matrix', matrixFixture());
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.detectChanges();
  });

  it('shows every month with the server amounts and the period totals', () => {
    const rows = element().querySelectorAll('tbody tr[data-month]');
    expect(rows.length).toBe(2);
    const january = element().querySelector('tr[data-month="2027-01"]')!;
    expect(january.querySelector('[data-cell="unallocated"]')!.textContent!.trim()).toBe('1 400');
    expect(january.querySelector('[data-cell="reserved"]')!.textContent!.trim()).toBe('2 200');
    expect(element().querySelector('[data-totals]')!.textContent).toContain('2 800');
    expect(text()).toContain('текущий');
    // #115: no baseline — no revision column and no revision choice.
    expect(element().querySelector('[data-cell="baseline"]')).toBeNull();
    expect(element().querySelector('[data-baseline-select]')).toBeNull();
  });

  it('shows the reconciliation with the main page and the rest for life', () => {
    expect(element().querySelector('[data-metric="matrix-free-end"]')!.textContent!.trim()).toBe('6 900');
    expect(element().querySelector('[data-metric="main-free-end"]')!.textContent!.trim()).toBe('6 900');
    expect(text()).toContain('Совпадает');
    expect(element().querySelector('[data-metric="available-to-month-end"]')!.textContent!.trim()).toBe('2 000');
  });

  it('names why the main page is not comparable: an archived plan or a legacy overlap', () => {
    const matrix = matrixFixture();
    fixture.componentRef.setInput('matrix', {
      ...matrix,
      status: 'Archived',
      mainPage: { ...matrix.mainPage, status: 'Archived', matches: null, reason: 'План в архиве — главная считает без него' },
    });
    fixture.detectChanges();
    expect(element().querySelector('[data-main-page]')!.getAttribute('data-status')).toBe('Archived');
    expect(text()).toContain('План в архиве');
    expect(text()).not.toContain('Совпадает');

    fixture.componentRef.setInput('matrix', {
      ...matrix,
      mainPage: { ...matrix.mainPage, status: 'Conflict', matches: null, reason: 'Пересекаются планы «Год» и «Зима» (2026-12)' },
    });
    fixture.detectChanges();
    expect(element().querySelector('[data-main-page]')!.getAttribute('data-status')).toBe('Conflict');
    expect(text()).toContain('Пересекаются планы');
    expect(text()).not.toContain('Совпадает');
  });

  it('opens the drill-down of a month with its sources and movements', () => {
    const toggle = [...element().querySelectorAll<HTMLButtonElement>('tr[data-month="2027-01"] button')].find((b) => b.textContent?.includes('Подробнее'))!;
    toggle.click();
    fixture.detectChanges();
    const drilldown = element().querySelector('[data-drilldown]')!;
    expect(drilldown.getAttribute('data-month')).toBe('2027-01');
    const item = drilldown.querySelector('tr[data-item="p-1"]')!;
    expect(item.querySelector('[data-cell="planned"]')!.textContent!.trim()).toBe('1 500');
    item.querySelector<HTMLButtonElement>('.item-toggle')!.click();
    fixture.detectChanges();
    expect(drilldown.querySelector('[data-details]')!.textContent).toContain('Ожидается · 2027-01-10');
  });

  it('marks a cash gap and a deficit and shows the effective assignment of the month', () => {
    const matrix = matrixFixture();
    matrix.months[1] = matrixMonthFixture({
      deficit: '300',
      closing: { cash: '-300', reserved: '0', free: '-300' },
      effectiveAssigned: '4700',
      expense: amounts({ planned: '3500', actual: '0', forecast: '3600', forecastDeviation: '100' }),
    });
    matrix.totals.firstNegativeCashDate = '2027-01-25';
    fixture.componentRef.setInput('matrix', matrix);
    fixture.detectChanges();
    const january = element().querySelector('tr[data-month="2027-01"]')!;
    expect(january.textContent!.replace(/\s/g, ' ')).toContain('4 700');
    expect(january.querySelector('[data-cell="forecast"]')!.textContent!.trim().replace(/\s/g, ' ')).toBe('3 600');
    expect(january.querySelector('[data-cell="deficit"]')!.classList).toContain('amount--negative');
    expect(january.querySelector('[data-cell="free"]')!.classList).toContain('amount--negative');
    expect(text()).toContain('с 2027-01-25');
  });

  it('names the limit an item is inside of and an unknown direction (release blocker #98)', () => {
    const matrix = matrixFixture();
    const january = matrix.months[1];
    january.items = [
      ...january.items.map((item) => ({ ...item, includedIn: { kind: 'Everyday' as const, sourceId: 'e-1' } })),
      {
        kind: 'Everyday',
        sourceId: 'e-1',
        name: 'Еда',
        direction: 'Limit',
        group: 'Everyday',
        amounts: amounts({ planned: '2000', actual: '0', remaining: '2000', forecast: '2000' }),
        effectiveAssigned: '2000',
        status: 'Ok',
        reason: null,
        details: [],
        includedIn: null,
        hasOverride: false,
        excluded: false,
        closed: false,
      },
      {
        kind: 'PlannedTransaction',
        sourceId: 'p-x',
        name: 'Плановая операция',
        direction: 'Unknown',
        group: 'Unknown',
        amounts: amounts({ planned: null, actual: '0', remaining: null, deviation: null, forecast: '0', forecastDeviation: null }),
        effectiveAssigned: null,
        status: 'Unavailable',
        reason: 'Плановая операция удалена',
        details: [],
        includedIn: null,
        hasOverride: false,
        excluded: false,
        closed: false,
      },
    ];
    fixture.componentRef.setInput('matrix', matrix);
    fixture.detectChanges();
    const toggle = [...element().querySelectorAll<HTMLButtonElement>('tr[data-month="2027-01"] button')].find((b) => b.textContent?.includes('Подробнее'))!;
    toggle.click();
    fixture.detectChanges();
    const drilldown = element().querySelector('[data-drilldown]')!;
    expect(drilldown.querySelector('tr[data-item="p-1"] [data-included-in]')!.textContent).toContain('в лимите «Еда»');
    expect(drilldown.querySelector('tr[data-item="e-1"] [data-included-in]')).toBeNull();
    expect(drilldown.querySelector('tr[data-item="p-x"]')!.textContent).toContain('направление неизвестно');
  });
});

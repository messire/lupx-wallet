import { ComponentFixture, TestBed } from '@angular/core/testing';
import { matrixFixture, matrixMonthFixture } from '../../saved/saved-plans.testing';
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
    // No baseline — no revision column.
    expect(element().querySelector('[data-cell="baseline"]')).toBeNull();
  });

  it('shows the reconciliation with the main page and the rest for life', () => {
    expect(element().querySelector('[data-metric="matrix-free-end"]')!.textContent!.trim()).toBe('6 900');
    expect(element().querySelector('[data-metric="main-free-end"]')!.textContent!.trim()).toBe('6 900');
    expect(text()).toContain('Совпадает');
    expect(element().querySelector('[data-metric="available-to-month-end"]')!.textContent!.trim()).toBe('2 000');
  });

  it('names why the main page is not comparable', () => {
    const matrix = matrixFixture();
    fixture.componentRef.setInput('matrix', {
      ...matrix,
      mainPage: { ...matrix.mainPage, status: 'NotActive', matches: null, reason: 'План не активен — главная считает без него' },
    });
    fixture.detectChanges();
    expect(text()).toContain('План не активен');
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

  it('marks a cash gap, a deficit and a baseline column when a revision is compared', () => {
    const matrix = matrixFixture({ baseline: { number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', ratesAsOfDate: '2026-12-12' } });
    matrix.months[1] = matrixMonthFixture({
      deficit: '300',
      closing: { cash: '-300', reserved: '0', free: '-300' },
      assigned: { baseline: '4000', planned: '4600', actual: '0', remaining: '4600', forecast: '4600', deviation: '600' },
    });
    matrix.totals.firstNegativeCashDate = '2027-01-25';
    fixture.componentRef.setInput('matrix', matrix);
    fixture.componentRef.setInput('revisions', [{ number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' }]);
    fixture.detectChanges();
    const january = element().querySelector('tr[data-month="2027-01"]')!;
    expect(january.querySelector('[data-cell="baseline"]')!.textContent!.trim()).toBe('4 000');
    expect(january.querySelector('[data-cell="deficit"]')!.classList).toContain('amount--negative');
    expect(january.querySelector('[data-cell="free"]')!.classList).toContain('amount--negative');
    expect(text()).toContain('с 2027-01-25');
  });

  it('emits the chosen baseline revision', () => {
    fixture.componentRef.setInput('revisions', [{ number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' }]);
    fixture.detectChanges();
    const chosen: (number | null)[] = [];
    fixture.componentInstance.revisionChange.subscribe((value) => chosen.push(value));
    const select = element().querySelector<HTMLSelectElement>('[data-baseline-select]')!;
    select.value = '1';
    select.dispatchEvent(new Event('change'));
    select.value = '';
    select.dispatchEvent(new Event('change'));
    expect(chosen).toEqual([1, null]);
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
        amounts: { baseline: null, planned: '2000', actual: '0', remaining: '2000', forecast: '2000', deviation: null },
        status: 'Ok',
        reason: null,
        details: [],
        includedIn: null,
      },
      {
        kind: 'PlannedTransaction',
        sourceId: 'p-x',
        name: 'Плановая операция',
        direction: 'Unknown',
        amounts: { baseline: null, planned: null, actual: '0', remaining: null, forecast: '0', deviation: null },
        status: 'Unavailable',
        reason: 'Плановая операция удалена',
        details: [],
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

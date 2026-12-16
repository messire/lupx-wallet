import { TestBed } from '@angular/core/testing';
import {
  TransferListRowViewModel,
  TransfersListIntent,
  TransfersListViewModel,
} from '../../../features/transfers/view-models/transfers-list.view-model';
import { SpTransfersListComponent } from './transfers-list.component';

const row = (over: Partial<TransferListRowViewModel> = {}): TransferListRowViewModel => ({
  id: 't-1',
  date: '2026-11-24',
  groupStart: true,
  sourceWalletName: 'Основная карта',
  targetWalletName: 'Наличные доллары',
  amountText: '100.00 EUR → 108.32 USD',
  rateText: '1 EUR = 1.0832 USD',
  feeText: null,
  deleted: false,
  actionsLabel: 'Действия с переводом: Основная карта → Наличные доллары, 100.00 EUR, 24.11.2026',
  ...over,
});

const vm = (over: Partial<TransfersListViewModel> = {}): TransfersListViewModel => ({
  state: 'list',
  errorMessage: null,
  rows: [row()],
  hasMore: false,
  loadingMore: false,
  ...over,
});

function render(model: TransfersListViewModel) {
  const fixture = TestBed.createComponent(SpTransfersListComponent);
  fixture.componentRef.setInput('vm', model);
  const intents: TransfersListIntent[] = [];
  fixture.componentInstance.action.subscribe((i) => intents.push(i));
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, intents };
}

describe('SpTransfersListComponent (solarpunk transfers.list)', () => {
  it('renders rows with both amounts of a conversion, the rate and the actions name', () => {
    const { el, intents } = render(vm({ rows: [row(), row({ id: 't-2', deleted: true, amountText: '5.00 USD', rateText: null })] }));
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[1].classList).toContain('is-deleted');
    expect(el.textContent).toContain('100.00 EUR');
    expect(el.textContent).toContain('108.32 USD');
    expect(el.textContent).toContain('1 EUR = 1.0832 USD');
    const more = el.querySelector<HTMLButtonElement>('button[aria-label^="Действия с переводом"]')!;
    more.click();
    expect(intents).toEqual([{ type: 'actions', transferId: 't-1' }]);
  });

  it('draws the channel scheme from the not-deleted transfers', () => {
    const { el } = render(vm());
    expect(el.querySelector('[aria-label="Схема переводов"]')).not.toBeNull();
    expect(el.querySelectorAll('.cmap__water').length).toBe(1);
  });

  it('emits retry from the error state and load-more from the list', () => {
    const error = render(vm({ state: 'error', errorMessage: 'Не удалось загрузить', rows: [] }));
    expect(error.el.textContent).toContain('Не удалось загрузить');
    error.el.querySelector<HTMLButtonElement>('button')!.click();
    expect(error.intents).toEqual([{ type: 'retry' }]);

    const list = render(vm({ hasMore: true }));
    const loadMore = [...list.el.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent?.includes('Загрузить ещё'))!;
    loadMore.click();
    expect(list.intents).toEqual([{ type: 'load-more' }]);
  });

  it('renders the loading, empty and filtered-empty states', () => {
    expect(render(vm({ state: 'loading', rows: [] })).el.querySelector('tbody tr')).toBeNull();
    expect(render(vm({ state: 'empty', rows: [] })).el.textContent?.trim().length).toBeGreaterThan(0);
    expect(render(vm({ state: 'empty-filtered', rows: [] })).el.textContent?.trim().length).toBeGreaterThan(0);
  });
});

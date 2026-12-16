import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TransfersListIntent, TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { confirmedChanges } from '../ui/motion';

/** `yyyy-mm-dd` → `dd.mm` and the year. */
function dateParts(iso: string): { dayMonth: string; year: string } {
  const [year, month, day] = iso.split('-');
  return day && month ? { dayMonth: `${day}.${month}`, year } : { dayMonth: iso, year: '' };
}

/**
 * Ronin `transfers.list`: each transfer is a line «source → brush-stroke arrow → target» with the amount (both
 * amounts and the rate for a conversion) — a movement between own wallets, never shown as an expense. Keeps the DOM
 * contract: rows `tbody tr` with `is-deleted`, «···» named by `actionsLabel` («Действия с переводом…»).
 */
@Component({
  selector: 'rn-transfers-list',
  standalone: true,
  imports: [ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  template: `
    @switch (vm().state) {
      @case ('loading') {
        <div class="rn-sheet">
          <app-loading-state label="Загрузка…">
            <app-skeleton height="44px" />
            <app-skeleton height="44px" />
            <app-skeleton height="44px" />
          </app-loading-state>
        </div>
      }
      @case ('error') {
        <app-error-state [message]="vm().errorMessage ?? ''" (retry)="emit('retry')" />
      }
      @case ('empty-filtered') {
        <app-empty-state title="По этим условиям ничего не найдено" description="Попробуйте изменить условия или нажмите «Сбросить» в фильтрах" />
      }
      @case ('empty') {
        <app-empty-state title="Переводов пока нет" description="Добавьте первый перевод, чтобы учесть перемещение между кошельками" />
      }
      @default {
        <section class="rn-sheet" aria-label="Переводы между своими кошельками">
          <p class="rn-legend note">Перевод перемещает деньги между своими кошельками — это не расход и не доход.</p>
          <div class="table-scroll" role="region" aria-label="Список переводов" tabindex="0">
            <table class="xfers">
              <thead>
                <tr>
                  <th scope="col">Дата</th>
                  <th scope="col">Откуда</th>
                  <th scope="col"><span class="visually-hidden">Направление</span></th>
                  <th scope="col">Куда</th>
                  <th scope="col" class="r">Сумма</th>
                  <th scope="col"><span class="visually-hidden">Действия</span></th>
                </tr>
              </thead>
              <tbody>
                @for (transfer of vm().rows; track transfer.id) {
                  @let date = parts(transfer.date);
                  <tr
                    [class.is-deleted]="transfer.deleted"
                    [class.is-group-start]="transfer.groupStart"
                    [class.is-inked]="inked().has(transfer.id)"
                    [class.has-meta]="!!transfer.rateText || !!transfer.feeText"
                  >
                    <td class="date-col"><span class="date">{{ date.dayMonth }}</span><span class="year">.{{ date.year }}</span></td>
                    <td class="who who--from">{{ transfer.sourceWalletName }}</td>
                    <td class="stroke-col" aria-hidden="true">
                      <svg class="stroke" viewBox="0 0 140 22" preserveAspectRatio="none" focusable="false">
                        <path d="M2 11.5C30 9.6 70 10.4 118 10.6" fill="none" stroke="currentColor" stroke-width="3.2" stroke-linecap="round" />
                        <path d="M110 4.5 124 10.8 110 17.5" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round" />
                      </svg>
                    </td>
                    <td class="who who--to"><span class="arrow-text" aria-hidden="true">→ </span>{{ transfer.targetWalletName }}</td>
                    <td class="amounts r">
                      <span class="rn-amt">{{ transfer.amountText }}</span>
                      @if (transfer.rateText; as rate) {
                        <small>{{ rate }}</small>
                      }
                      @if (transfer.feeText; as fee) {
                        <small class="transfer-fee">{{ fee }}</small>
                      }
                      @if (transfer.deleted) {
                        <span class="rn-chip rn-chip--shu">Удалён</span>
                      }
                    </td>
                    <td class="actions">
                      <button type="button" class="rn-icon-btn" [attr.aria-label]="transfer.actionsLabel" (click)="emitRow('actions', transfer.id)">
                        <span aria-hidden="true">⋯</span>
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        @if (vm().hasMore) {
          <div class="load-more">
            <app-button variant="secondary" (click)="emit('load-more')" [disabled]="vm().loadingMore" [loading]="vm().loadingMore" loadingText="Загрузка…">
              Загрузить ещё
            </app-button>
          </div>
        }
      }
    }
  `,
  styles: `
    :host {
      display: block;
    }
    .note {
      margin: 0 0 6px;
    }
    .xfers {
      width: 100%;
      border-collapse: collapse;
    }
    .xfers th {
      padding: 0 10px 6px;
      border-bottom: 1.5px solid var(--rn-ink);
      color: var(--rn-ink-3);
      font-size: 11px;
      font-weight: 600;
      letter-spacing: 0.12em;
      text-align: left;
      text-transform: uppercase;
    }
    .xfers td {
      padding: 11px 10px;
      border-bottom: 1px solid var(--rn-line);
      vertical-align: middle;
    }
    .xfers tr:last-child td {
      border-bottom: 0;
    }
    .r {
      text-align: right !important;
    }
    .date-col {
      width: 1%;
      white-space: nowrap;
    }
    .date {
      font: 600 15px/1 var(--rn-font-display);
    }
    .year {
      color: var(--rn-ink-3);
      font-size: 11px;
    }
    .who {
      font-weight: 500;
    }
    .arrow-text {
      display: none;
    }
    .stroke-col {
      width: 140px;
      color: var(--rn-ink);
    }
    .stroke {
      display: block;
      width: 100%;
      height: 22px;
    }
    .amounts {
      white-space: nowrap;
    }
    .amounts > * {
      display: block;
    }
    .amounts small {
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .amounts .rn-chip {
      display: inline-flex;
      margin-top: 4px;
    }
    .actions {
      width: 1%;
      text-align: right;
    }
    tr.is-deleted td:not(.actions) .rn-amt,
    tr.is-deleted .who {
      color: var(--rn-ink-3);
      text-decoration: line-through;
      text-decoration-color: var(--rn-shu);
      text-decoration-thickness: 1.5px;
    }
    tr.is-deleted .stroke-col {
      color: var(--rn-usu);
    }
    .load-more {
      display: flex;
      justify-content: center;
      margin: 14px 0;
    }
    @media (max-width: 899px) {
      .stroke-col {
        width: 60px;
      }
    }
    @media (max-width: 767px) {
      .table-scroll {
        overflow: visible;
      }
      .xfers thead {
        position: absolute;
        width: 1px;
        height: 1px;
        overflow: hidden;
        clip-path: inset(50%);
      }
      .xfers,
      .xfers tbody {
        display: block;
      }
      .xfers tr {
        display: grid;
        grid-template-columns: minmax(0, 1fr) auto auto;
        gap: 2px 8px;
        padding: 10px 0;
        border-bottom: 1px solid var(--rn-line);
      }
      .xfers td {
        display: block;
        padding: 0;
        border: 0;
      }
      .date-col {
        grid-column: 1 / -1;
        width: auto;
        color: var(--rn-ink-3);
      }
      .date {
        font-size: 13px;
      }
      .stroke-col {
        display: none;
      }
      .who--from {
        grid-column: 1;
      }
      .who--to {
        grid-column: 1;
      }
      .arrow-text {
        display: inline;
      }
      .amounts {
        grid-column: 2;
        grid-row: 2 / span 2;
        min-width: 0;
        white-space: normal;
      }
      .amounts .rn-amt {
        white-space: nowrap;
      }
      /* A conversion or a fee (issue #120): the amount with its rate and fee takes a line of its own under the names,
         so they keep their width (review #120 C-120-2); the rate wraps at « · ». */
      .xfers tr.has-meta .amounts {
        grid-column: 1 / 3;
        grid-row: auto;
        margin-top: 2px;
      }
      .actions {
        grid-column: 3;
        grid-row: 2 / span 2;
        width: auto;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  protected readonly parts = dateParts;
  protected readonly inked = confirmedChanges((change) => (change.kind === 'transfer' ? [change.entityId] : []));

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}

import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { TransfersListIntent, TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent } from '../ui/rpg-icon.component';
import { RPG_JOURNAL_STYLES, journalDate } from './rpg-journal.styles';

/**
 * `transfers.list` of the RPG theme — the transfer pages of the chronicle (rpg.md «Переводы — разворот книги»): ink
 * rows «откуда → куда» in blue ink — a move between own wallets, never an expense or income; a conversion shows both
 * amounts and the rate. A deleted transfer stays, struck through with a stamp. DOM contract kept: `tbody tr`
 * with `is-deleted`, «···» named by `actionsLabel` («Действия с переводом…»).
 */
@Component({
  selector: 'rpg-transfers-list',
  standalone: true,
  imports: [RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    @switch (vm().state) {
      @case ('loading') {
        <div class="rpg-vellum jpage state" role="status" aria-label="Загрузка…">
          <p class="rpg-loading__label"><rpg-icon name="flame" [size]="16" />Раскрываем летопись…</p>
          <div class="rpg-loading">
            <span class="rpg-skel" style="--h: 44px"></span>
            <span class="rpg-skel" style="--h: 44px"></span>
            <span class="rpg-skel" style="--h: 44px"></span>
          </div>
        </div>
      }
      @case ('error') {
        <div class="rpg-error" role="alert">
          <p>{{ vm().errorMessage || 'Не удалось загрузить переводы.' }}</p>
          <button type="button" class="rpg-btn rpg-btn--sm" (click)="emit('retry')"><rpg-icon name="retry" [size]="16" />Повторить</button>
        </div>
      }
      @case ('empty-filtered') {
        <div class="rpg-vellum jpage">
          <div class="rpg-empty">
            <b>По этим условиям ничего не найдено</b>
            <p>Попробуйте изменить условия или нажмите «Сбросить» в фильтрах</p>
          </div>
        </div>
      }
      @case ('empty') {
        <div class="rpg-vellum jpage">
          <div class="rpg-empty">
            <b>Переводов пока нет</b>
            <p>Добавьте первый перевод, чтобы учесть перемещение между кошельками</p>
          </div>
        </div>
      }
      @default {
        <div class="rpg-vellum jpage">
          <div class="jpage__hd">
            <h2>Переводы между кошельками</h2>
            <small>не расход и не доход — деньги остаются у вас</small>
          </div>
          <div class="scroll" role="region" aria-label="Список переводов" tabindex="0">
            <table class="transfers-table">
              <thead>
                <tr>
                  <th>Дата</th>
                  <th><span class="visually-hidden">Вид</span></th>
                  <th>Откуда → куда</th>
                  <th class="amount-col">Сумма</th>
                  <th><span class="visually-hidden">Статус</span></th>
                  <th><span class="visually-hidden">Действия</span></th>
                </tr>
              </thead>
              <tbody>
                @for (transfer of vm().rows; track transfer.id) {
                  @let date = journalDate(transfer.date);
                  <tr
                    [class.is-deleted]="transfer.deleted"
                    [class.is-group-start]="transfer.groupStart"
                    [class.is-flashing]="fx.flashes().has(transfer.id)"
                    [class.has-meta]="!!transfer.rateText || !!transfer.feeText"
                    [attr.data-day]="date.full"
                  >
                    <td class="date-col"><time [attr.datetime]="transfer.date">{{ date.day }}<small>{{ date.year }}</small></time></td>
                    <td class="ico-col" aria-hidden="true"><span class="op-ico op-ico--transfer"><rpg-icon name="swap" [size]="16" /></span></td>
                    <td class="main-col route">
                      <b><span class="wallet-col--source">{{ transfer.sourceWalletName }}</span><span class="route__arrow" aria-hidden="true"> → </span><span class="visually-hidden"> в </span><span class="wallet-col--target">{{ transfer.targetWalletName }}</span></b>
                      <small>Перевод между своими кошельками</small>
                      @if (fx.flashes().get(transfer.id); as flash) {
                        <small role="status">{{ flash.label }}</small>
                      }
                    </td>
                    <td class="amount-col">
                      <span class="amount amount--transfer">{{ transfer.amountText }}</span>
                      @if (transfer.rateText; as rate) {
                        <small class="transfer-rate">{{ rate }}</small>
                      }
                      @if (transfer.feeText; as fee) {
                        <small class="transfer-rate transfer-fee">{{ fee }}</small>
                      }
                    </td>
                    <td class="status-col">
                      @if (transfer.deleted) {
                        <span class="stamp stamp--del">Удалён</span>
                      }
                    </td>
                    <td class="actions">
                      <button type="button" class="row-btn" [attr.aria-label]="transfer.actionsLabel" (click)="emitRow('actions', transfer.id)">
                        <rpg-icon name="more" [size]="18" />
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <div class="foot">
            <span>Показано записей: {{ vm().rows.length }}</span>
            @if (vm().hasMore) {
              <button type="button" class="rpg-btn rpg-btn--ink" [disabled]="vm().loadingMore" (click)="emit('load-more')">
                {{ vm().loadingMore ? 'Загрузка…' : 'Загрузить ещё' }}
              </button>
            } @else if (vm().loadingMore) {
              <span role="status">Обновляется…</span>
            }
          </div>
        </div>
      }
    }
  `,
  styles: [
    RPG_JOURNAL_STYLES,
    `
      .route b {
        white-space: normal;
      }
      .route__arrow {
        color: var(--rpg-ink-blue);
        font-weight: 700;
      }
      @media (max-width: 899px) {
        tbody tr {
          grid-template-areas: 'day day day' 'ico main amount' 'ico status actions';
        }
        /* A conversion or a fee (issue #120): the amount with its rate and fee gets a line of its own under the route,
           so the wallet names keep their width (review #120 C-120-2); the rate wraps at « · ». */
        tbody tr.has-meta {
          grid-template-areas: 'day day day' 'ico main main' 'ico amount amount' 'ico status actions';
        }
        tbody tr.has-meta .amount-col {
          margin-top: 2px;
          white-space: normal;
        }
        tbody tr.has-meta .amount {
          white-space: nowrap;
        }
      }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgTransfersListComponent {
  protected readonly fx = inject(RpgMotionFx);
  protected readonly journalDate = journalDate;

  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  constructor() {
    this.fx.watchChanges((change) => (change.kind === 'transfer' ? [change.entityId] : []));
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}

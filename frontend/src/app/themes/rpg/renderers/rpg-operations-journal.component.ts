import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../features/operations/view-models/operations-journal.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent, RpgIconName } from '../ui/rpg-icon.component';
import { RPG_JOURNAL_STYLES, journalDate } from './rpg-journal.styles';

/**
 * `operations.journal` of the RPG theme — «Летопись» (rpg.md «Операции: пергаментная летопись»): a vellum page with
 * ink rows. A correction is a system record («Система»: history only); a transfer row is not an expense — it links to
 * «Переводы»; a deleted row stays, struck through with a «Удалена» stamp, and can be restored. DOM contract kept:
 * `tbody tr` with `is-deleted`/`is-system`/`transfer-row`, `td.type-col .row-note`, `td.actions`, «···» named by
 * `actionsLabel`, «Открыть перевод».
 */
@Component({
  selector: 'rpg-operations-journal',
  standalone: true,
  imports: [RouterLink, RpgIconComponent],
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
          <p>{{ vm().errorMessage || 'Не удалось загрузить операции.' }}</p>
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
            <b>Операций пока нет</b>
            <p>Летопись пуста. Добавьте первую операцию, чтобы начать учёт</p>
          </div>
        </div>
      }
      @default {
        <div class="rpg-vellum jpage">
          <div class="jpage__hd">
            <h2>Летопись операций</h2>
            <small>{{ vm().rows.length }} {{ recordsWord(vm().rows.length) }} на странице</small>
          </div>
          <div class="scroll" role="region" aria-label="Список операций" tabindex="0">
            <table class="operations-table">
              <thead>
                <tr>
                  <th>Дата</th>
                  <th><span class="visually-hidden">Вид</span></th>
                  <th>Операция</th>
                  <th>Кошелёк</th>
                  <th class="amount-col">Сумма</th>
                  <th><span class="visually-hidden">Статус</span></th>
                  <th><span class="visually-hidden">Действия</span></th>
                </tr>
              </thead>
              <tbody>
                @for (row of vm().rows; track row.key) {
                  @let date = journalDate(row.date);
                  <tr
                    [class.transfer-row]="row.kind === 'transfer'"
                    [class.is-deleted]="!!row.deleted"
                    [class.is-system]="row.kind === 'correction'"
                    [class.is-group-start]="row.groupStart"
                    [class.is-flashing]="fx.flashes().has(row.operationId)"
                    [attr.data-day]="date.full"
                  >
                    <td class="date-col"><time [attr.datetime]="row.date">{{ date.day }}<small>{{ date.year }}</small></time></td>
                    <td class="ico-col" aria-hidden="true">
                      <span class="op-ico" [class]="'op-ico op-ico--' + tone(row)"><rpg-icon [name]="icon(row)" [size]="16" /></span>
                    </td>
                    <td class="type-col main-col">
                      <b>{{ row.typeLabel }}</b>
                      @if (row.description; as description) {
                        <span class="row-description" [attr.title]="description">{{ description }}</span>
                      }
                      @if (row.note; as note) {
                        <span class="row-note">{{ note }}</span>
                      }
                      @if (fx.flashes().get(row.operationId); as flash) {
                        <small role="status">{{ flash.label }}</small>
                      }
                    </td>
                    <td class="wallet-col">{{ row.walletText }}</td>
                    <td class="amount-col">
                      <span
                        class="amount"
                        [class.amount--income]="row.amountDirection === 'income'"
                        [class.amount--expense]="row.amountDirection === 'expense'"
                        [class.amount--transfer]="row.kind === 'transfer'"
                        >{{ row.amountText }}</span
                      >
                      @if (row.amountCategory; as category) {
                        <small>{{ category }}</small>
                      }
                      @if (row.partsText; as parts) {
                        <span class="row-note">{{ parts }}</span>
                      }
                    </td>
                    <td class="status-col">
                      @if (row.system; as system) {
                        <span class="stamp" [attr.title]="system.title">Система</span>
                      }
                      @if (row.deleted; as deleted) {
                        <span class="stamp stamp--del" [attr.title]="deleted.title">Удалена</span>
                      }
                    </td>
                    <td class="actions">
                      @if (row.transferLink; as link) {
                        <a class="history-link" [routerLink]="[link.path]" [queryParams]="link.query">Открыть перевод</a>
                      }
                      @if (row.historyLink; as history) {
                        <a class="history-link" [routerLink]="[history.path]" [queryParams]="history.query" [attr.aria-label]="history.ariaLabel">История изменений</a>
                      }
                      @if (row.actionsLabel; as label) {
                        <button type="button" class="row-btn" [attr.aria-label]="label" (click)="emitRow('actions', row.operationId)">
                          <rpg-icon name="more" [size]="18" />
                        </button>
                      }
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
  styles: RPG_JOURNAL_STYLES,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgOperationsJournalComponent {
  protected readonly fx = inject(RpgMotionFx);
  protected readonly journalDate = journalDate;

  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  constructor() {
    this.fx.watchChanges((change) => (change.kind === 'income' || change.kind === 'expense' || change.kind === 'adjustment' ? [change.entityId] : []));
  }

  tone(row: OperationJournalRowViewModel): 'income' | 'expense' | 'neutral' | 'transfer' {
    if (row.kind === 'transfer') {
      return 'transfer';
    }
    if (row.kind === 'correction') {
      return 'neutral';
    }
    return row.amountDirection;
  }

  icon(row: OperationJournalRowViewModel): RpgIconName {
    switch (this.tone(row)) {
      case 'transfer':
        return 'swap';
      case 'income':
        return 'coins';
      case 'expense':
        return 'flame';
      default:
        return 'quill';
    }
  }

  recordsWord(count: number): string {
    const mod10 = count % 10;
    const mod100 = count % 100;
    if (mod10 === 1 && mod100 !== 11) {
      return 'запись';
    }
    return mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? 'записи' : 'записей';
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}

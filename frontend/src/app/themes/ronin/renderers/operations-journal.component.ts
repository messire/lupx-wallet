import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../features/operations/view-models/operations-journal.view-model';
import { confirmedChanges } from '../ui/motion';

/** `yyyy-mm-dd` → day.month and year parts for the Spectral date column. */
function dateParts(iso: string): { dayMonth: string; year: string } {
  const [year, month, day] = iso.split('-');
  return day && month ? { dayMonth: `${day}.${month}`, year } : { dayMonth: iso, year: '' };
}

/**
 * Ronin `operations.journal` — the chōbo ledger: an ink-ruled table with Spectral dates and ink marks of the kind
 * (income — pine dot, expense — ink ring, adjustment — dashed ring, transfer — grey square, never an expense); on
 * phones a list grouped by date. Keeps the DOM contract: rows with `is-deleted` / `is-system` / `transfer-row`,
 * `td.type-col .row-note`, links in `td.actions`, «···» named by `actionsLabel`.
 */
@Component({
  selector: 'rn-operations-journal',
  standalone: true,
  imports: [RouterLink, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  template: `
    @switch (vm().state) {
      @case ('loading') {
        <div class="rn-sheet">
          <app-loading-state label="Загрузка…">
            <app-skeleton height="40px" />
            <app-skeleton height="40px" />
            <app-skeleton height="40px" />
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
        <app-empty-state title="Операций пока нет" description="Добавьте первую операцию, чтобы начать учёт" />
      }
      @default {
        <section class="rn-sheet ledger-sheet" aria-label="Журнал операций">
          <p class="legend rn-legend" aria-hidden="true">
            <span><span class="mark mark--income"></span>доход</span>
            <span><span class="mark mark--expense"></span>расход</span>
            <span><span class="mark mark--adjust"></span>корректировка</span>
            <span><span class="mark mark--transfer"></span>перевод — не расход</span>
          </p>
          <div class="table-scroll" role="region" aria-label="Список операций" tabindex="0">
            <table class="journal">
              <thead>
                <tr>
                  <th scope="col">Дата</th>
                  <th scope="col">Тип операции</th>
                  <th scope="col">Кошелёк</th>
                  <th scope="col" class="r">Сумма</th>
                  <th scope="col"><span class="visually-hidden">Действия</span></th>
                </tr>
              </thead>
              <tbody>
                @for (row of vm().rows; track row.key) {
                  @let date = parts(row.date);
                  <tr
                    [class.transfer-row]="row.kind === 'transfer'"
                    [class.is-deleted]="!!row.deleted"
                    [class.is-system]="row.kind === 'correction'"
                    [class.is-group-start]="row.groupStart"
                    [class.is-inked]="inked().has(row.operationId)"
                  >
                    <td class="date-col">
                      <span class="date">{{ date.dayMonth }}</span><span class="year">.{{ date.year }}</span>
                    </td>
                    <td class="type-col">
                      <span class="type">
                        <span [class]="'mark mark--' + markOf(row)" aria-hidden="true"></span>
                        <span>{{ row.typeLabel }}</span>
                        @if (row.system; as system) {
                          <span class="rn-chip" [attr.title]="system.title">Система</span>
                        }
                        @if (row.deleted; as deleted) {
                          <span class="rn-chip rn-chip--shu" [attr.title]="deleted.title">Удалена</span>
                        }
                      </span>
                      @if (row.description; as description) {
                        <span class="row-description" [attr.title]="description">{{ description }}</span>
                      }
                      @if (row.note; as note) {
                        <span class="row-note">{{ note }}</span>
                      }
                    </td>
                    <td class="wallet-col">{{ row.walletText }}</td>
                    <td class="amount-col r">
                      <span
                        class="amount rn-amt"
                        [class.rn-pos]="row.amountDirection === 'income'"
                      >{{ row.amountText }}</span>
                      @if (row.amountCategory; as category) {
                        <span class="amount-category">{{ category }}</span>
                      }
                      @if (row.partsText; as parts) {
                        <span class="row-note">{{ parts }}</span>
                      }
                    </td>
                    <td class="actions">
                      @if (row.transferLink; as link) {
                        <a class="history-link" [routerLink]="[link.path]" [queryParams]="link.query">Открыть перевод</a>
                      }
                      @if (row.historyLink; as history) {
                        <a class="history-link" [routerLink]="[history.path]" [queryParams]="history.query" [attr.aria-label]="history.ariaLabel">История изменений</a>
                      }
                      @if (row.canEdit) {
                        <button type="button" class="rn-icon-btn" [attr.aria-label]="'Изменить операцию: ' + row.typeLabel + ', ' + row.date" (click)="emitRow('edit', row.operationId)">
                          <svg viewBox="0 0 24 24" width="17" height="17" aria-hidden="true" focusable="false"><path d="M5 19l1-4.2L15.5 5.3l3.2 3.2L9.2 18z" /><path d="M13.5 7.3l3.2 3.2" /></svg>
                        </button>
                      }
                      @if (row.actionsLabel; as label) {
                        <button type="button" class="rn-icon-btn" [attr.aria-label]="label" (click)="emitRow('actions', row.operationId)">
                          <span aria-hidden="true">⋯</span>
                        </button>
                      }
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
    .ledger-sheet {
      padding-top: 10px;
    }
    .legend {
      margin: 0 0 8px;
    }
    .journal {
      width: 100%;
      border-collapse: collapse;
    }
    .journal th {
      height: 34px;
      padding: 0 10px 6px;
      border-bottom: 1.5px solid var(--rn-ink);
      color: var(--rn-ink-3);
      font-size: 11px;
      font-weight: 600;
      letter-spacing: 0.12em;
      text-align: left;
      text-transform: uppercase;
      vertical-align: bottom;
    }
    .journal td {
      padding: 9px 10px;
      border-bottom: 1px solid var(--rn-line);
      vertical-align: middle;
      font-size: 13.5px;
    }
    .journal tr:last-child td {
      border-bottom: 0;
    }
    .journal .r {
      text-align: right;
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
    .type {
      display: inline-flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 4px 8px;
    }
    .mark {
      display: inline-block;
      flex: none;
      width: 9px;
      height: 9px;
      border: 1.5px solid var(--rn-ink);
      border-radius: 50%;
    }
    .mark--income {
      border-color: var(--rn-pine);
      background: var(--rn-pine);
    }
    .mark--adjust {
      border-style: dashed;
    }
    .mark--transfer {
      border-color: var(--rn-usu);
      border-radius: 1px;
      background: var(--rn-usu);
    }
    /* Issue #130: the description — a second line under the category, at most two lines (full text in title). */
    .row-description {
      display: -webkit-box;
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 2;
      overflow: hidden;
      overflow-wrap: anywhere;
      margin-top: 2px;
      max-width: 42ch;
      color: var(--rn-ink-2);
      font-size: 12px;
    }

    .row-note {
      display: block;
      margin-top: 2px;
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .wallet-col {
      color: var(--rn-ink-2);
    }
    .amount-col {
      white-space: nowrap;
    }
    .amount {
      font-size: 14px;
    }
    .amount-category {
      display: block;
      color: var(--rn-ink-3);
      font-size: 11.5px;
    }
    .actions {
      width: 1%;
      text-align: right;
      white-space: nowrap;
    }
    .rn-icon-btn svg {
      fill: none;
      stroke: currentColor;
      stroke-width: 1.7;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .history-link {
      margin-right: 6px;
      color: var(--rn-ink-2);
      font-size: 12.5px;
      text-decoration: underline;
      text-decoration-color: var(--rn-line-ui);
      text-underline-offset: 3px;
    }
    tr.is-deleted td:not(.actions) {
      color: var(--rn-ink-3);
      text-decoration: line-through;
      text-decoration-color: var(--rn-shu);
      text-decoration-thickness: 1.5px;
    }
    tr.is-deleted .rn-chip {
      text-decoration: none;
    }
    tr.is-system .type {
      font-style: italic;
    }
    .load-more {
      display: flex;
      justify-content: center;
      margin: 14px 0;
    }
    @media (max-width: 767px) {
      .ledger-sheet {
        padding: 8px 12px 6px;
      }
      .table-scroll {
        overflow: visible;
      }
      .journal thead {
        position: absolute;
        width: 1px;
        height: 1px;
        overflow: hidden;
        clip-path: inset(50%);
      }
      .journal,
      .journal tbody {
        display: block;
      }
      .journal tr {
        display: grid;
        grid-template-columns: minmax(0, 1fr) auto;
        grid-template-areas:
          'date date'
          'type amount'
          'wallet actions';
        column-gap: 10px;
        row-gap: 2px;
        padding: 9px 0;
        border-bottom: 1px solid var(--rn-line);
      }
      .journal tr td {
        display: block;
        padding: 0;
        border: 0;
      }
      /* The first row of a date carries the date as a group heading across the row. */
      .date-col {
        display: none !important;
      }
      .is-group-start .date-col {
        display: block !important;
        grid-area: date;
        width: auto;
        margin: 6px 0 4px;
        padding-bottom: 3px !important;
        border-bottom: 1.5px solid var(--rn-ink) !important;
      }
      .type-col {
        grid-area: type;
        font-weight: 500;
      }
      .amount-col {
        grid-area: amount;
      }
      .wallet-col {
        grid-area: wallet;
        font-size: 12.5px;
      }
      .actions {
        grid-area: actions;
        align-self: end;
        width: auto;
      }
      .history-link {
        display: inline-flex;
        align-items: center;
        min-height: 44px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  protected readonly parts = dateParts;
  /** Operations a confirmed write just created or changed. */
  protected readonly inked = confirmedChanges((change) =>
    change.kind === 'income' || change.kind === 'expense' || change.kind === 'adjustment' || change.kind === 'transfer' ? [change.entityId] : [],
  );

  markOf(row: OperationJournalRowViewModel): 'income' | 'expense' | 'adjust' | 'transfer' {
    if (row.kind === 'transfer') return 'transfer';
    if (row.kind === 'correction') return 'adjust';
    if (row.amountDirection === 'income') return 'income';
    if (row.amountDirection === 'expense') return 'expense';
    return 'adjust';
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}

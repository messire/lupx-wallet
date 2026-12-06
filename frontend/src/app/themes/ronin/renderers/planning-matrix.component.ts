import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { PlanningMatrixIntent, PlanningMatrixViewModel } from '../../../features/planning/view-models/planning-matrix.view-model';

/**
 * Ronin `planning.matrix` — the month ledger on a sheet: ink-ruled rows, serif month headers (the current month
 * underlined in vermilion), section titles with the diamond mark, group rows that unfold into plans; loans without a
 * date on a separate sheet. Only the ledger scrolls horizontally (sticky headers and titles). Server strings only.
 */
@Component({
  selector: 'rn-planning-matrix',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent],
  template: `
    @let m = vm();
    @switch (m.status) {
      @case ('loading') {
        <div class="rn-sheet"><app-loading-state label="Загрузка финансового плана" /></div>
      }
      @case ('error') {
        <div class="rn-sheet"><app-error-state [message]="m.errorMessage ?? 'Не удалось загрузить финансовый план.'" (retry)="action.emit({ type: 'retry' })" /></div>
      }
      @case ('empty') {
        <div class="rn-sheet"><app-empty-state title="Нет данных за период" [compact]="true" /></div>
      }
      @default {
        @if (m.staleError; as message) {
          <p class="rn-notice rn-notice--shu note" role="alert">
            <app-icon name="alert" [size]="18" />
            <span class="note__text">{{ message }}</span>
            <button type="button" class="rn-btn rn-btn--ghost" (click)="action.emit({ type: 'retry' })">Повторить</button>
          </p>
        }
        @if (m.incompleteNote; as note) {
          <p class="rn-notice note"><app-icon name="alert" [size]="18" /><span class="note__text">{{ note }}</span></p>
        }
        <section class="rn-sheet" [class.is-refreshing]="m.refreshing" aria-labelledby="rn-mx-title">
          <div class="rn-sheet__head">
            <h2 class="rn-sheet__title" id="rn-mx-title">По месяцам</h2>
            <span class="rn-sheet__alias">{{ m.currencyCaption }}</span>
            @if (m.refreshing) {
              <span class="rn-small rn-muted" role="status">Обновление…</span>
            }
            <div class="segmented modes" role="group" aria-label="Показатель">
              @for (mode of m.modes; track mode.id) {
                <button type="button" class="segmented__item" [attr.aria-pressed]="m.mode === mode.id" (click)="action.emit({ type: 'set-mode', mode: mode.id })">{{ mode.label }}</button>
              }
            </div>
          </div>
          <div class="scroll" tabindex="0" role="region" aria-label="Финансовый план по месяцам">
            <table class="ledger">
              <thead>
                <tr>
                  <th scope="col" class="title corner">Статья</th>
                  @for (column of m.columns; track column.month) {
                    <th scope="col" class="month" [class.is-current]="column.isCurrent">
                      <a class="month__link rn-serif" [routerLink]="column.calendarLink.path" [queryParams]="column.calendarLink.query">{{ column.label }}</a>
                      <span class="month__kind">{{ column.timeframeLabel }}@if (column.incomplete) {<span title="Неполные данные"> ≈</span>}</span>
                    </th>
                  }
                </tr>
              </thead>
              @for (section of m.sections; track section.key) {
                <tbody [attr.data-section]="section.key">
                  <tr class="band">
                    <th scope="rowgroup" class="title"><span class="band__t">{{ section.title }}</span></th>
                    <td [attr.colspan]="m.columns.length"></td>
                  </tr>
                  @for (row of section.rows; track row.key) {
                    <tr [class]="'row row--' + row.kind">
                      <th scope="row" class="title">
                        <span class="label">
                          @if (row.expandable) {
                            <button type="button" class="rn-icon-btn toggle" [class.is-open]="row.expanded" [attr.aria-expanded]="row.expanded" [attr.aria-label]="(row.expanded ? 'Свернуть: ' : 'Раскрыть: ') + row.label" (click)="action.emit({ type: 'toggle-row', key: row.key })">
                              <app-icon name="chevron" [size]="14" />
                            </button>
                          }
                          @if (row.link; as link) {
                            <a class="ink-link" [routerLink]="link.path" [queryParams]="link.query">{{ row.label }}</a>
                          } @else {
                            <span>{{ row.label }}</span>
                          }
                        </span>
                      </th>
                      @for (cell of row.cells; track $index) {
                        <td class="rn-amt cell" [class.rn-pos]="cell.tone === 'positive'" [class.rn-neg]="cell.tone === 'negative'" [class.rn-muted]="cell.tone === 'muted'">
                          {{ cell.text }}
                          @if (cell.note) {
                            <span class="cell__note">{{ cell.note }}</span>
                          }
                        </td>
                      }
                    </tr>
                  }
                  @if (section.key === 'expense' && m.noMovements) {
                    <tr class="row">
                      <th scope="row" class="title rn-muted">Нет движений</th>
                      <td [attr.colspan]="m.columns.length"></td>
                    </tr>
                  }
                </tbody>
              }
            </table>
          </div>
        </section>
        @if (m.undated.length > 0) {
          <section class="rn-sheet undated" aria-labelledby="rn-mx-undated">
            <div class="rn-sheet__head"><h2 class="rn-sheet__title" id="rn-mx-undated">Кредиты без даты платежа</h2></div>
            <ul class="undated__list">
              @for (item of m.undated; track item.key) {
                <li>
                  <a class="ink-link" [routerLink]="item.link.path" [queryParams]="item.link.query">{{ item.label }}</a>
                  <span class="rn-amt">{{ item.amountText }}</span>
                </li>
              }
            </ul>
          </section>
        }
      }
    }
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .note { flex-wrap: wrap; align-items: center; margin-bottom: 12px; }
    .note__text { flex: 1 1 200px; min-width: 0; }
    .is-refreshing { opacity: .75; }
    .modes { margin-left: auto; }
    .ink-link { color: var(--rn-ink); text-decoration: underline; text-decoration-color: var(--rn-line-ui); text-underline-offset: 3px; }
    .ink-link:focus-visible, .month__link:focus-visible { outline: 2px solid transparent; box-shadow: var(--rn-focus-ring); }
    .scroll { max-width: 100%; overflow-x: auto; }
    .scroll:focus-visible { outline: 2px solid transparent; box-shadow: var(--rn-focus-ring); }
    .ledger { min-width: 100%; border-collapse: separate; border-spacing: 0; font-size: 13.5px; }
    .ledger th, .ledger td { padding: 7px 10px; border-bottom: 1px solid var(--rn-line); text-align: right; white-space: nowrap; vertical-align: top; }
    .ledger thead th { position: sticky; top: 0; z-index: 2; background: var(--rn-sheet); border-bottom: 2px solid var(--rn-ink); }
    .ledger .title { position: sticky; left: 0; z-index: 1; min-width: 150px; max-width: 240px; background: var(--rn-sheet); text-align: left; white-space: normal; box-shadow: 1px 0 0 var(--rn-line); }
    .ledger thead .corner { z-index: 3; color: var(--rn-ink-3); font-size: 11px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; }
    .month { min-width: 120px; }
    .month > * { display: block; }
    .month__link { color: var(--rn-ink); font-size: 15px; text-decoration: none; }
    .month.is-current .month__link { text-decoration: underline; text-decoration-color: var(--rn-shu); text-decoration-thickness: 2px; text-underline-offset: 4px; }
    .month__kind { color: var(--rn-ink-3); font-size: 11.5px; font-weight: 400; }
    .band .title { padding-top: 14px; }
    .band__t { display: inline-flex; align-items: center; gap: 8px; font-size: 12px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; }
    .band__t::before { content: ''; width: 7px; height: 7px; background: var(--rn-shu); transform: rotate(45deg); }
    .label { display: inline-flex; align-items: center; gap: 4px; min-width: 0; overflow-wrap: anywhere; }
    .toggle { width: 28px; height: 28px; transition: transform var(--lw-motion-fast) ease-out; }
    .toggle.is-open { transform: rotate(90deg); }
    .row--detail .title, .row--subtotal .title { padding-left: 38px; color: var(--rn-ink-2); font-size: 13px; }
    .row--subtotal .title { font-style: italic; }
    .row--total th, .row--total td { border-top: 1px solid var(--rn-ink); font-weight: 700; }
    .row--balance .title { font-family: var(--rn-font-display); }
    .cell__note { display: block; margin-top: 2px; color: var(--rn-ink-3); font-size: 11.5px; font-weight: 400; }
    .undated { margin-top: 16px; }
    .undated__list { display: grid; margin: 0; padding: 0; list-style: none; }
    .undated__list li { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; padding: 6px 0; border-bottom: 1px solid var(--rn-line); }
    @media (max-width: 599px) {
      .ledger .title { min-width: 120px; max-width: 150px; }
      .month { min-width: 104px; }
      .toggle { width: 44px; height: 44px; }
      .segmented__item { min-height: 44px; }
      .modes { margin-left: 0; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninPlanningMatrixComponent {
  readonly vm = input.required<PlanningMatrixViewModel>();
  readonly action = output<PlanningMatrixIntent>();
}

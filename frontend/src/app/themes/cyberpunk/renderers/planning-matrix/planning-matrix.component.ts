import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { PlanningMatrixIntent, PlanningMatrixViewModel } from '../../../../features/planning/view-models/planning-matrix.view-model';

/**
 * Cyberpunk `planning.matrix` — «[МАТРИЦА]» of months: a HUD module with the cell mode switch in its header, mono
 * readouts in the cells, section bands as `[ТЕГ]` rows; loans without a date as a separate «[ВНЕ ГРАФИКА]» module.
 * Only the matrix scrolls horizontally (sticky month headers and row titles). Server strings only.
 */
@Component({
  selector: 'lw-cp-planning-matrix',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, IconComponent, LoadingStateComponent],
  template: `
    @let m = vm();
    @switch (m.status) {
      @case ('loading') {
        <app-loading-state label="Загрузка финансового плана">
          <div class="cp-skel"><span class="cp-skel--tall"></span><span class="cp-skel--tall"></span></div>
        </app-loading-state>
      }
      @case ('error') {
        <app-error-state [message]="m.errorMessage ?? 'Не удалось загрузить финансовый план.'" (retry)="action.emit({ type: 'retry' })" />
      }
      @case ('empty') {
        <p class="cp-flat"><b>Пусто</b><span>Нет данных за период</span></p>
      }
      @default {
        @if (m.staleError; as message) {
          <div class="cp-note cp-note--neg note" role="alert">
            <span class="cp-code">ERR</span>
            <span>{{ message }}</span>
            <button type="button" class="cp-note__retry" (click)="action.emit({ type: 'retry' })">Повторить</button>
          </div>
        }
        @if (m.incompleteNote; as note) {
          <div class="cp-note cp-note--warn note"><span class="cp-code">WARN</span><span>{{ note }}</span></div>
        }
        <section class="cp-pn mx" [class.is-refreshing]="m.refreshing" aria-labelledby="cp-mx-title">
          <header class="cp-pn-h">
            <h2 class="cp-pn-t" id="cp-mx-title"><span class="cp-tag" aria-hidden="true">Матрица</span>По месяцам</h2>
            <div class="segmented" role="group" aria-label="Показатель">
              @for (mode of m.modes; track mode.id) {
                <button type="button" class="segmented__item" [attr.aria-pressed]="m.mode === mode.id" (click)="action.emit({ type: 'set-mode', mode: mode.id })">{{ mode.label }}</button>
              }
            </div>
            <span class="cp-pn-meta">{{ m.currencyCaption }}@if (m.refreshing) {<span role="status"> · SYNC…</span>}</span>
          </header>
          <div class="scroll" tabindex="0" role="region" aria-label="Финансовый план по месяцам">
            <table class="grid">
              <thead>
                <tr>
                  <th scope="col" class="corner">Статья</th>
                  @for (column of m.columns; track column.month) {
                    <th scope="col" class="month" [class.is-current]="column.isCurrent">
                      <a class="cp-lnk" [routerLink]="column.calendarLink.path" [queryParams]="column.calendarLink.query">{{ column.label }}</a>
                      <span class="cp-code">{{ column.timeframeLabel }}@if (column.incomplete) {<span title="Неполные данные"> ≈</span>}</span>
                    </th>
                  }
                </tr>
              </thead>
              @for (section of m.sections; track section.key) {
                <tbody [attr.data-section]="section.key">
                  <tr class="band">
                    <th scope="rowgroup" class="title"><span class="cp-tag">{{ section.title }}</span></th>
                    <td [attr.colspan]="m.columns.length"></td>
                  </tr>
                  @for (row of section.rows; track row.key) {
                    <tr [class]="'row row--' + row.kind">
                      <th scope="row" class="title">
                        <span class="label">
                          @if (row.expandable) {
                            <button type="button" class="cp-ibtn toggle" [class.is-open]="row.expanded" [attr.aria-expanded]="row.expanded" [attr.aria-label]="(row.expanded ? 'Свернуть: ' : 'Раскрыть: ') + row.label" (click)="action.emit({ type: 'toggle-row', key: row.key })">
                              <app-icon name="chevron" [size]="14" />
                            </button>
                          }
                          @if (row.link; as link) {
                            <a class="cp-lnk" [routerLink]="link.path" [queryParams]="link.query">{{ row.label }}</a>
                          } @else {
                            <span>{{ row.label }}</span>
                          }
                        </span>
                      </th>
                      @for (cell of row.cells; track $index) {
                        <td class="cp-m cell" [class.is-pos]="cell.tone === 'positive'" [class.is-neg]="cell.tone === 'negative'" [class.is-muted]="cell.tone === 'muted'">
                          {{ cell.text }}
                          @if (cell.note) {
                            <span class="cp-code note-date">{{ cell.note }}</span>
                          }
                        </td>
                      }
                    </tr>
                  }
                  @if (section.key === 'expense' && m.noMovements) {
                    <tr class="row">
                      <th scope="row" class="title cp-muted">Нет движений</th>
                      <td [attr.colspan]="m.columns.length"></td>
                    </tr>
                  }
                </tbody>
              }
            </table>
          </div>
        </section>
        @if (m.undated.length > 0) {
          <section class="cp-pn undated" aria-labelledby="cp-mx-undated">
            <header class="cp-pn-h"><h2 class="cp-pn-t" id="cp-mx-undated"><span class="cp-tag" aria-hidden="true">Вне графика</span>Кредиты без даты платежа</h2></header>
            <ul class="cp-pn-b undated__list">
              @for (item of m.undated; track item.key) {
                <li>
                  <a class="cp-lnk" [routerLink]="item.link.path" [queryParams]="item.link.query">{{ item.label }}</a>
                  <span class="cp-m">{{ item.amountText }}</span>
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
    .note { margin-bottom: 10px; }
    .mx { min-width: 0; }
    .mx.is-refreshing { opacity: .75; }
    .mx .cp-pn-meta { margin-left: 0; }
    .scroll { max-width: 100%; overflow-x: auto; }
    .scroll:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: -2px; }
    .grid { min-width: 100%; border-collapse: separate; border-spacing: 0; font-size: 13px; }
    .grid th, .grid td { padding: 7px 10px; border-bottom: 1px solid var(--cp-ln); text-align: right; white-space: nowrap; vertical-align: top; }
    .grid thead th { position: sticky; top: 0; z-index: 2; background: var(--cp-bg2); border-bottom: 1px solid var(--cp-ln3); }
    .grid .title, .grid .corner { position: sticky; left: 0; z-index: 1; min-width: 150px; max-width: 240px; background: var(--cp-bg2); text-align: left; white-space: normal; box-shadow: 1px 0 0 var(--cp-ln2); }
    .grid thead .corner { z-index: 3; color: var(--lw-text-muted); font: 500 10.5px var(--cp-font-mono); letter-spacing: .08em; text-transform: uppercase; }
    .month { min-width: 120px; }
    .month a, .month .cp-code { display: block; }
    .month.is-current { box-shadow: inset 0 2px 0 var(--lw-accent); }
    .band .title { padding-top: 12px; }
    .label { display: inline-flex; align-items: center; gap: 4px; min-width: 0; overflow-wrap: anywhere; }
    .toggle { width: 26px; height: 26px; transition: transform var(--lw-motion-fast) ease-out; }
    .toggle.is-open { transform: rotate(90deg); }
    .row--detail .title { padding-left: 34px; color: var(--lw-text-secondary); font-size: 12.5px; }
    .row--total th, .row--total td { border-top: 1px solid var(--cp-ln3); font-weight: 700; }
    .row--subtotal .title { padding-left: 34px; color: var(--lw-text-muted); font-style: italic; }
    .row--balance .title { color: var(--cp-cyan); }
    .cell.is-muted { color: var(--lw-text-muted); }
    .note-date { display: block; margin-top: 2px; }
    .undated { margin-top: var(--lw-panel-gap); }
    .undated__list { display: grid; gap: 6px; margin: 0; list-style: none; }
    .undated__list li { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; }
    @media (max-width: 599px) {
      .grid .title, .grid .corner { min-width: 120px; max-width: 150px; }
      .month { min-width: 104px; }
      .toggle { width: 44px; height: 44px; }
      .segmented__item { min-height: 44px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkPlanningMatrixComponent {
  readonly vm = input.required<PlanningMatrixViewModel>();
  readonly action = output<PlanningMatrixIntent>();
}

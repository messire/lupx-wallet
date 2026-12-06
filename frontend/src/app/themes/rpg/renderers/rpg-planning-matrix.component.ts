import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlanningMatrixIntent, PlanningMatrixViewModel } from '../../../features/planning/view-models/planning-matrix.view-model';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `planning.matrix` of the RPG theme — «Свиток месяцев»: a stone ledger with gold month headers (the current month in a
 * gold frame), sections as engraved bands, group rows that unfold into plans; loans without a date as a separate tablet.
 * Only the ledger scrolls horizontally (sticky headers and titles). Server strings only.
 */
@Component({
  selector: 'rpg-planning-matrix',
  standalone: true,
  imports: [RouterLink, RpgIconComponent],
  template: `
    @let m = vm();
    @switch (m.status) {
      @case ('loading') {
        <div class="rpg-panel" role="status" aria-label="Загрузка финансового плана">
          <p class="rpg-loading__label"><rpg-icon name="flame" [size]="16" />Загрузка…</p>
          <div class="rpg-loading"><span class="rpg-skel" style="--h: 200px"></span></div>
        </div>
      }
      @case ('error') {
        <div class="rpg-error" role="alert">
          <p>{{ m.errorMessage || 'Не удалось загрузить финансовый план.' }}</p>
          <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'retry' })"><rpg-icon name="retry" [size]="16" />Повторить</button>
        </div>
      }
      @case ('empty') {
        <div class="rpg-empty"><b>Нет данных за период</b></div>
      }
      @default {
        @if (m.staleError; as message) {
          <div class="rpg-error note" role="alert">
            <p>{{ message }}</p>
            <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'retry' })"><rpg-icon name="retry" [size]="16" />Повторить</button>
          </div>
        }
        @if (m.incompleteNote; as note) {
          <p class="rpg-stale note"><rpg-icon name="alert" [size]="16" />{{ note }}</p>
        }
        <section class="rpg-panel ledger" [class.is-refreshing]="m.refreshing" aria-labelledby="rpg-mx-title">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Свиток месяцев</span>
              <h2 id="rpg-mx-title">По месяцам</h2>
            </div>
            <div class="segmented" role="group" aria-label="Показатель">
              @for (mode of m.modes; track mode.id) {
                <button type="button" class="segmented__item" [attr.aria-pressed]="m.mode === mode.id" (click)="action.emit({ type: 'set-mode', mode: mode.id })">{{ mode.label }}</button>
              }
            </div>
            <span class="rpg-muted caption">{{ m.currencyCaption }}</span>
            @if (m.refreshing) {
              <span class="rpg-muted caption" role="status">Обновление…</span>
            }
          </div>
          <div class="scroll" tabindex="0" role="region" aria-label="Финансовый план по месяцам">
            <table class="grid">
              <thead>
                <tr>
                  <th scope="col" class="title corner">Статья</th>
                  @for (column of m.columns; track column.month) {
                    <th scope="col" class="month" [class.is-current]="column.isCurrent">
                      <a class="rpg-link" [routerLink]="column.calendarLink.path" [queryParams]="column.calendarLink.query">{{ column.label }}</a>
                      <span class="month__kind">{{ column.timeframeLabel }}@if (column.incomplete) {<span title="Неполные данные"> ≈</span>}</span>
                    </th>
                  }
                </tr>
              </thead>
              @for (section of m.sections; track section.key) {
                <tbody [attr.data-section]="section.key">
                  <tr class="band">
                    <th scope="rowgroup" class="title">{{ section.title }}</th>
                    <td [attr.colspan]="m.columns.length"></td>
                  </tr>
                  @for (row of section.rows; track row.key) {
                    <tr [class]="'row row--' + row.kind">
                      <th scope="row" class="title">
                        <span class="label">
                          @if (row.expandable) {
                            <button type="button" class="toggle" [class.is-open]="row.expanded" [attr.aria-expanded]="row.expanded" [attr.aria-label]="(row.expanded ? 'Свернуть: ' : 'Раскрыть: ') + row.label" (click)="action.emit({ type: 'toggle-row', key: row.key })">
                              <rpg-icon name="chevron" [size]="14" />
                            </button>
                          }
                          @if (row.link; as link) {
                            <a class="rpg-link" [routerLink]="link.path" [queryParams]="link.query">{{ row.label }}</a>
                          } @else {
                            <span>{{ row.label }}</span>
                          }
                        </span>
                      </th>
                      @for (cell of row.cells; track $index) {
                        <td class="rpg-num cell" [class.rpg-pos]="cell.tone === 'positive'" [class.rpg-neg]="cell.tone === 'negative'" [class.rpg-muted]="cell.tone === 'muted'">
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
                      <th scope="row" class="title rpg-muted">Нет движений</th>
                      <td [attr.colspan]="m.columns.length"></td>
                    </tr>
                  }
                </tbody>
              }
            </table>
          </div>
        </section>
        @if (m.undated.length > 0) {
          <section class="rpg-panel undated" aria-labelledby="rpg-mx-undated">
            <div class="rpg-phead"><div class="rpg-phead__t"><h2 id="rpg-mx-undated">Кредиты без даты платежа</h2></div></div>
            <ul class="undated__list">
              @for (item of m.undated; track item.key) {
                <li>
                  <a class="rpg-link" [routerLink]="item.link.path" [queryParams]="item.link.query">{{ item.label }}</a>
                  <span class="rpg-num">{{ item.amountText }}</span>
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
    .note rpg-icon { color: var(--lw-warning); }
    .ledger.is-refreshing { opacity: .75; }
    .rpg-phead { flex-wrap: wrap; align-items: center; }
    .caption { font-size: 13px; }
    .scroll { max-width: 100%; overflow-x: auto; }
    .scroll:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 2px; }
    .grid { min-width: 100%; border-collapse: separate; border-spacing: 0; font-size: 14px; }
    .grid th, .grid td { padding: 7px 10px; border-bottom: 1px solid rgba(224, 182, 96, .12); text-align: right; white-space: nowrap; vertical-align: top; }
    .grid thead th { position: sticky; top: 0; z-index: 2; background: var(--rpg-panel); border-bottom: 1px solid var(--rpg-gold-d); }
    .grid .title { position: sticky; left: 0; z-index: 1; min-width: 150px; max-width: 240px; background: var(--rpg-panel); text-align: left; white-space: normal; box-shadow: 1px 0 0 var(--rpg-line); }
    .grid thead .corner { z-index: 3; font: 500 13px var(--rpg-font-display); color: var(--lw-text-muted); }
    .month { min-width: 120px; }
    .month > * { display: block; }
    .month .rpg-link { min-height: 0; font-family: var(--rpg-font-display); }
    .month.is-current { box-shadow: inset 0 0 0 1.5px var(--rpg-gold); }
    .month__kind { font-size: 12px; font-weight: 400; color: var(--lw-text-muted); }
    .band .title { padding-top: 14px; font: 700 15px var(--rpg-font-display); color: var(--rpg-gold-hi); }
    .label { display: inline-flex; align-items: center; gap: 4px; min-width: 0; overflow-wrap: anywhere; }
    .toggle {
      display: inline-grid; flex: none; place-items: center; width: 26px; height: 26px; padding: 0; border: 0; border-radius: 4px;
      background: transparent; color: var(--rpg-gold); box-shadow: inset 0 0 0 1px var(--rpg-line-2); cursor: pointer;
      transition: transform var(--lw-motion-fast) ease-out;
    }
    .toggle.is-open { transform: rotate(90deg); }
    .toggle:focus-visible { outline: 2px solid var(--lw-focus); outline-offset: 1px; }
    .row--detail .title, .row--subtotal .title { padding-left: 36px; font-size: 13px; color: var(--lw-text-secondary); }
    .row--subtotal .title { font-style: italic; }
    .row--total th, .row--total td { border-top: 1px solid var(--rpg-gold-d); font-weight: 700; }
    .row--balance .title { color: var(--rpg-mana); }
    .cell__note { display: block; margin-top: 2px; font-size: 12px; color: var(--lw-text-muted); }
    .undated { margin-top: 14px; }
    .undated__list { display: grid; gap: 6px; margin: 0; padding: 0; list-style: none; }
    .undated__list li { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; }
    @media (max-width: 599px) {
      .grid .title { min-width: 120px; max-width: 150px; }
      .month { min-width: 104px; }
      .toggle { width: 44px; height: 44px; }
      .segmented__item { min-height: 44px; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgPlanningMatrixComponent {
  readonly vm = input.required<PlanningMatrixViewModel>();
  readonly action = output<PlanningMatrixIntent>();
}

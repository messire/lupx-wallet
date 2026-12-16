import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../features/planning/view-models/planning-calendar.view-model';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `planning.calendar` of the RPG theme — «Карта дней» (rpg.md «Планирование»): month totals as small stone tiles,
 * the stone calendar (today in a gold frame, chips by kind: expense red, income green, loan blue, overdue amber) and
 * «Свиток событий» of the selected day; the list view as scroll sections. Plans are plans, not facts. DOM contract:
 * `.month__grid[role=grid]` forwards keydown, every day is a `[data-date]` button with the roving tabindex, chips
 * forward drag gestures.
 */
@Component({
  selector: 'rpg-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, RpgIconComponent],
  template: `
    <section class="totals" aria-label="Итоги месяца">
      @for (total of vm().totals; track total.currencyId) {
        <div class="tile" [class.tile--warn]="total.incomplete">
          <p class="tile__l">{{ total.label }}, {{ total.currencyCode }}</p>
          @if (total.subsetLabel) {
            <p><span class="rpg-tag rpg-tag--gold">{{ total.subsetLabel }}</span></p>
          }
          <p class="tile__v rpg-num"><span class="rpg-pos">{{ total.incomeText }}</span> <span class="rpg-neg">{{ total.expenseText }}</span></p>
          <p class="tile__h">{{ total.scopeText }}{{ total.incomplete ? ' · неполно: нет курса' : '' }}</p>
        </div>
      } @empty {
        @if (vm().totalsError; as message) {
          <div class="tile tile--warn">
            <p class="tile__l">Осталось</p>
            <p class="tile__h">{{ message }}</p>
            <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'retry-totals' })"><rpg-icon name="retry" [size]="16" />Повторить</button>
          </div>
        }
      }
      <div class="tile" [class.tile--warn]="vm().overdueCount > 0">
        <p class="tile__l">Просрочено</p>
        <p class="tile__v" [class.rpg-warn]="vm().overdueCount > 0">{{ vm().overdueCount }}</p>
        <p class="tile__h">{{ vm().overdueHint }}</p>
      </div>
      @if (vm().loanPayments; as loans) {
        <div class="tile">
          <p class="tile__l">Платежи по кредитам в месяце</p>
          <p class="tile__v">{{ loans.count }}</p>
          <p class="tile__h">Из графиков кредитов, к оплате: {{ loans.openCount }}.</p>
        </div>
      }
    </section>

    @if (vm().loansError; as message) {
      <div class="banner banner--warn" role="note">
        <rpg-icon name="alert" [size]="18" />
        <p>{{ message }}</p>
        <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'retry-loans' })">Повторить</button>
      </div>
    }
    @if (vm().overdueElsewhere.length > 0) {
      <div class="banner banner--warn" role="note">
        <rpg-icon name="alert" [size]="18" />
        <p><b>Просрочено</b> · платежи в других месяцах:</p>
        @for (entry of vm().overdueElsewhere; track entry.month) {
          <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'go-to-month', month: entry.month })">{{ entry.label }} — {{ entry.count }}</button>
        }
      </div>
    }

    @if (vm().status === 'loading') {
      <div class="rpg-panel" role="status" aria-label="Загрузка…">
        <p class="rpg-loading__label"><rpg-icon name="flame" [size]="16" />Разворачиваем карту дней…</p>
        <div class="rpg-loading">
          <span class="rpg-skel" style="--h: 56px"></span>
          <span class="rpg-skel" style="--h: 56px"></span>
          <span class="rpg-skel" style="--h: 56px"></span>
        </div>
      </div>
    } @else if (vm().status === 'error') {
      <div class="rpg-error" role="alert">
        <p>{{ vm().errorMessage || 'Не удалось загрузить месяц.' }}</p>
        <button type="button" class="rpg-btn rpg-btn--sm" (click)="action.emit({ type: 'retry' })"><rpg-icon name="retry" [size]="16" />Повторить</button>
      </div>
    } @else if (vm().view === 'month') {
      <div class="board" [class.is-refreshing]="vm().refreshing">
        <section class="rpg-panel cal" aria-label="Календарь месяца">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Карта дней</span>
              <h2>{{ vm().monthLabel }}</h2>
            </div>
            <p class="legend" aria-hidden="true">
              <span><i class="rpg-dot rpg-dot--neg"></i>Расход</span>
              <span><i class="rpg-dot rpg-dot--free"></i>Доход</span>
              <span><i class="rpg-dot rpg-dot--loan"></i>Кредит</span>
              <span><i class="rpg-dot rpg-dot--warn"></i>Просрочено</span>
            </p>
          </div>
          <div class="month__weekdays" aria-hidden="true">
            @for (weekday of vm().weekdays; track weekday) {
              <span>{{ weekday }}</span>
            }
          </div>
          <div class="month__grid" role="grid" [attr.aria-label]="vm().monthLabel" (keydown)="action.emit({ type: 'grid-keydown', event: $event })">
            @for (week of vm().weeks; track week[0].date) {
              <div class="month__week" role="row">
                @for (day of week; track day.date) {
                  <div role="gridcell" class="month__cell" [class.is-outside]="!day.inMonth">
                    <button
                      type="button"
                      class="day"
                      [attr.data-date]="day.date"
                      [attr.tabindex]="day.tabStop ? 0 : -1"
                      [class.is-today]="day.isToday"
                      [class.is-selected]="day.selected"
                      [class.is-drop-target]="day.dropTarget"
                      [class.has-events]="day.chips.length > 0"
                      [attr.aria-pressed]="day.selected"
                      [attr.aria-label]="day.ariaLabel"
                      (click)="action.emit({ type: 'select-day', date: day.date })"
                      (contextmenu)="action.emit({ type: 'day-context-menu', date: day.date, event: $event })"
                    >
                      <span class="day__n">{{ day.day }}@if (day.isToday) {<em> сегодня</em>}</span>
                      @if (day.amounts; as amounts) {
                        <span class="day__sums rpg-num" aria-hidden="true" [class.is-incomplete]="amounts.incomplete">
                          @if (amounts.incomeText) {
                            <span class="rpg-pos">{{ amounts.incomeText }}</span>
                          }
                          @if (amounts.expenseText) {
                            <span>{{ amounts.expenseText }}</span>
                          }
                        </span>
                      }
                      @if (day.chips.length > 0) {
                        <span class="day__events" aria-hidden="true">
                          @for (chip of day.chips; track chip.key) {
                            <span
                              class="chip"
                              [class.chip--income]="chip.kind === 'income'"
                              [class.chip--loan]="chip.kind === 'loan'"
                              [class.chip--attention]="chip.attention"
                              [class.chip--done]="chip.done"
                              [class.chip--draggable]="chip.draggable"
                              [style.opacity]="chip.dragging ? 0.4 : null"
                              (pointerdown)="pointer('down', chip.key, $event)"
                              (pointermove)="pointer('move', chip.key, $event)"
                              (pointerup)="pointer('up', chip.key, $event)"
                              (pointercancel)="pointer('cancel', chip.key, $event)"
                              (touchmove)="action.emit({ type: 'chip-touch-move', event: $event })"
                              (contextmenu)="action.emit({ type: 'chip-context-menu', eventKey: chip.key, event: $event })"
                              (lostpointercapture)="pointer('cancel', chip.key, $event)"
                              >{{ chip.title }}</span
                            >
                          }
                          @if (day.moreCount > 0) {
                            <span class="day__more">+{{ day.moreCount }}</span>
                          }
                        </span>
                      }
                    </button>
                  </div>
                }
              </div>
            }
          </div>
          @if (vm().drag; as dragged) {
            <div class="drag-ghost" aria-hidden="true" [style.left.px]="dragged.x + 12" [style.top.px]="dragged.y + 12">
              {{ dragged.title }}
              @if (dragged.targetText) {
                → {{ dragged.targetText }}
              }
            </div>
          }
        </section>

        <section class="rpg-panel scroll" aria-live="polite" [attr.aria-label]="vm().selectedDay ? 'События дня' : 'Выбор дня'">
          <div class="rpg-phead">
            <div class="rpg-phead__t">
              <span class="rpg-lore" aria-hidden="true">Свиток событий</span>
              <h2>{{ vm().selectedDay?.title ?? 'События дня' }}</h2>
            </div>
          </div>
          @if (vm().selectedDay; as selected) {
            @if (selected.events.length === 0) {
              <p class="rpg-muted">В этот день ничего не запланировано.</p>
            } @else {
              <ul class="events">
                @for (event of selected.events; track event.key) {
                  <ng-container *ngTemplateOutlet="eventRow; context: { $implicit: event }" />
                }
              </ul>
            }
          } @else {
            <p class="rpg-muted">День не выбран</p>
          }
        </section>
      </div>
    } @else if (vm().empty; as empty) {
      <div class="rpg-panel">
        <div class="rpg-empty">
          <b>{{ empty.title }}</b>
          @if (empty.description) {
            <p>{{ empty.description }}</p>
          }
        </div>
      </div>
    } @else {
      <div class="groups">
        @for (group of vm().dayGroups; track group.date) {
          <section class="rpg-panel group" [class.is-today]="group.isToday" [attr.aria-label]="group.title">
            <h2 class="group__t">
              {{ group.title }}
              @if (group.isToday) {
                <span class="rpg-tag rpg-tag--gold">сегодня</span>
              }
            </h2>
            <ul class="events">
              @for (event of group.events; track event.key) {
                <ng-container *ngTemplateOutlet="eventRow; context: { $implicit: event }" />
              }
            </ul>
          </section>
        }
      </div>
    }

    <ng-template #eventRow let-event>
      <li class="event" [class.event--loan]="event.kind === 'loan'">
        <span class="event__k" aria-hidden="true"><rpg-icon [name]="event.kind === 'loan' ? 'oath' : event.positive ? 'coins' : 'scroll'" [size]="16" /></span>
        <div class="event__main">
          <b>{{ event.title }}</b>
          <small>{{ event.subtitle }}</small>
          @for (note of event.notes; track $index) {
            <small>{{ note }}</small>
          }
        </div>
        <div class="event__side">
          <b class="rpg-num" [class.rpg-pos]="event.positive" [class.is-loan]="event.kind === 'loan'">{{ event.amountText }}</b>
          <span class="rpg-tag" [class]="'rpg-tag rpg-tag--' + tagTone(event.statusTone)">{{ event.statusLabel }}</span>
        </div>
        <div class="event__act">
          @if (event.actionsLabel) {
            <button type="button" class="rpg-btn rpg-btn--sm" [attr.aria-label]="event.actionsLabel" (click)="action.emit({ type: 'occurrence-actions', eventKey: event.key })">Действия</button>
          } @else if (event.loanLink; as link) {
            <a class="rpg-link" [routerLink]="link.path" [queryParams]="link.query">{{ link.label }}</a>
            @if (event.loanAmountLink; as amountLink) {
              <a class="rpg-link" [routerLink]="amountLink.path" [queryParams]="amountLink.query" data-testid="calendar-loan-change-amount">{{ amountLink.label }}</a>
            }
          }
        </div>
      </li>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
    }
    .totals {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(220px, 100%), 1fr));
      gap: 10px;
      margin-bottom: 12px;
    }
    .tile {
      padding: 9px 12px;
      border-radius: 6px;
      background: linear-gradient(180deg, #1c1b36, #141429);
      box-shadow: inset 0 0 0 1px var(--rpg-line), inset 0 1px 0 rgba(244, 213, 142, 0.1);
    }
    .tile--warn {
      box-shadow: inset 3px 0 0 var(--lw-warning), inset 0 0 0 1px rgba(244, 189, 82, 0.3);
    }
    .tile p {
      margin: 0;
    }
    .tile__l {
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .tile__v {
      display: flex;
      flex-wrap: wrap;
      gap: 2px 12px;
      font-size: 18px;
      font-weight: 700;
      white-space: normal;
    }
    .tile__h {
      font-size: 12px;
      color: var(--lw-text-muted);
    }
    .banner {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px 12px;
      margin-bottom: 12px;
      padding: 10px 14px;
      border-radius: 6px;
      color: var(--lw-text);
      background: linear-gradient(90deg, rgba(244, 189, 82, 0.16), rgba(244, 189, 82, 0.04));
      box-shadow: inset 3px 0 0 var(--lw-warning), inset 0 0 0 1px rgba(244, 189, 82, 0.3);
    }
    .banner > rpg-icon {
      color: var(--lw-warning);
    }
    .banner p {
      flex: 1 1 220px;
      margin: 0;
      font-size: 14px;
    }
    .board {
      display: grid;
      grid-template-columns: minmax(0, 1fr) minmax(280px, 360px);
      gap: 14px;
      align-items: start;
    }
    .board.is-refreshing {
      opacity: 0.75;
    }
    .rpg-phead h2 {
      font-size: 22px;
    }
    .legend {
      display: flex;
      flex-wrap: wrap;
      gap: 4px 12px;
      margin: 0;
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .legend span {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .month__weekdays,
    .month__week {
      display: grid;
      grid-template-columns: repeat(7, minmax(0, 1fr));
      gap: 4px;
    }
    .month__weekdays {
      margin-bottom: 4px;
    }
    .month__weekdays span {
      text-align: center;
      font: 500 12.5px var(--rpg-font-display);
      letter-spacing: 0.06em;
      color: var(--lw-text-muted);
    }
    .month__grid {
      display: grid;
      gap: 4px;
    }
    .month__cell {
      min-width: 0;
      display: grid;
    }
    .day {
      position: relative;
      display: flex;
      flex-direction: column;
      gap: 3px;
      min-width: 0;
      min-height: 84px;
      padding: 5px 6px;
      border: 0;
      border-radius: 4px;
      background: #15152c;
      box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.05);
      color: var(--lw-text);
      font: inherit;
      text-align: left;
      cursor: pointer;
    }
    .day:hover {
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d);
    }
    .day:focus-visible {
      outline: 2px solid var(--lw-focus);
      outline-offset: 1px;
    }
    .day.has-events {
      background: linear-gradient(180deg, #1e1d3c, #17172f);
      box-shadow: inset 0 0 0 1px rgba(224, 182, 96, 0.28);
    }
    .day.is-today {
      background: rgba(224, 182, 96, 0.07);
      box-shadow: inset 0 0 0 1.5px var(--rpg-gold);
    }
    .day.is-selected {
      box-shadow: inset 0 0 0 2px var(--rpg-gold-hi), 0 0 14px rgba(224, 182, 96, 0.25);
    }
    .day.is-drop-target {
      box-shadow: inset 0 0 0 2px var(--rpg-mana);
      background: rgba(185, 165, 255, 0.1);
    }
    .is-outside .day {
      background: transparent;
      box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.03);
    }
    .is-outside .day__n {
      color: #8a8298;
    }
    .day__n {
      font-size: 13.5px;
      font-weight: 700;
      color: var(--lw-text-secondary);
    }
    .is-today .day__n {
      color: var(--rpg-gold-hi);
    }
    .day__n em {
      font: 500 11px var(--rpg-font-display);
      font-style: normal;
      letter-spacing: 0.04em;
    }
    .day__sums {
      display: flex;
      flex-direction: column;
      min-width: 0;
      font-size: 11.5px;
      font-weight: 700;
      line-height: 1.2;
    }
    .day__sums > span {
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .day__sums.is-incomplete > span::after {
      content: '*';
      color: var(--lw-text-muted);
    }
    .day__events {
      display: grid;
      gap: 3px;
      min-width: 0;
    }
    .chip {
      display: block;
      min-width: 0;
      padding: 2px 6px;
      border-radius: 3px;
      font-size: 12px;
      line-height: 1.3;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      background: rgba(255, 140, 124, 0.1);
      box-shadow: inset 2px 0 0 var(--lw-danger);
    }
    .chip--income {
      background: rgba(123, 220, 164, 0.1);
      box-shadow: inset 2px 0 0 var(--lw-success);
    }
    .chip--loan {
      background: rgba(143, 198, 255, 0.1);
      box-shadow: inset 2px 0 0 var(--rpg-xfer);
    }
    .chip--attention {
      background: rgba(244, 189, 82, 0.16);
      box-shadow: inset 2px 0 0 var(--lw-warning), inset 0 0 0 1px rgba(244, 189, 82, 0.4);
    }
    .chip--done {
      opacity: 0.6;
      text-decoration: line-through;
    }
    .chip--draggable {
      cursor: grab;
      touch-action: none;
      -webkit-touch-callout: none;
    }
    .day__more {
      font-size: 11.5px;
      font-weight: 700;
      color: var(--rpg-gold);
    }
    .hint {
      margin: 10px 0 0;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .drag-ghost {
      position: fixed;
      z-index: 50;
      padding: 5px 9px;
      border-radius: 4px;
      font-size: 13px;
      font-weight: 700;
      color: #1d1405;
      background: var(--rpg-gold-hi);
      box-shadow: 0 6px 16px rgba(0, 0, 0, 0.5);
      pointer-events: none;
    }
    .events {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .event {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto;
      grid-template-areas: 'k main side' 'k act act';
      gap: 4px 10px;
      padding: 8px 0;
      border-bottom: 1px solid rgba(255, 255, 255, 0.05);
    }
    .event:last-child {
      border-bottom: 0;
    }
    .event__k {
      grid-area: k;
      display: grid;
      place-items: center;
      width: 32px;
      height: 32px;
      border-radius: 5px;
      color: var(--rpg-gold);
      background: #121229;
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .event--loan .event__k {
      color: var(--rpg-xfer);
    }
    .event__main {
      grid-area: main;
      min-width: 0;
    }
    .event__main b {
      display: block;
      font-size: 14.5px;
      font-weight: 500;
      overflow-wrap: anywhere;
    }
    .event__main small {
      display: block;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .event__side {
      grid-area: side;
      display: grid;
      justify-items: end;
      gap: 3px;
    }
    .event__side b {
      font-size: 14.5px;
      color: var(--lw-danger);
    }
    .event__side b.rpg-pos {
      color: var(--lw-success);
    }
    .event__side b.is-loan {
      color: var(--rpg-xfer);
    }
    .event__act {
      grid-area: act;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: flex-end;
      gap: 4px 16px;
    }
    .groups {
      display: grid;
      gap: 12px;
    }
    .group.is-today {
      box-shadow: inset 0 0 0 1.5px var(--rpg-gold), 0 10px 26px rgba(0, 0, 0, 0.35);
    }
    .group__t {
      display: flex;
      align-items: center;
      gap: 8px;
      margin: 0 0 6px;
      font: 700 17px var(--rpg-font-display);
    }
    @media (max-width: 1180px) {
      .board {
        grid-template-columns: minmax(0, 1fr);
      }
    }
    @media (max-width: 767px) {
      .day {
        min-height: 48px;
        padding: 4px;
        align-items: center;
      }
      .day__n em,
      .day__sums {
        display: none;
      }
      .day__events {
        display: flex;
        flex-wrap: wrap;
        justify-content: center;
        gap: 3px;
      }
      .chip {
        width: 7px;
        height: 7px;
        padding: 0;
        border-radius: 2px;
        font-size: 0;
        transform: rotate(45deg);
        background: var(--lw-danger);
        box-shadow: none;
      }
      .chip--income {
        background: var(--lw-success);
      }
      .chip--loan {
        background: var(--rpg-xfer);
      }
      .chip--attention {
        background: var(--lw-warning);
      }
      .day__more {
        font-size: 10px;
      }
      .rpg-phead h2 {
        font-size: 19px;
      }
      .legend {
        display: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  tagTone(tone: string): string {
    switch (tone) {
      case 'success':
        return 'gold';
      case 'danger':
        return 'neg';
      case 'warning':
        return 'warn';
      case 'accent':
        return 'mana';
      default:
        return 'plain';
    }
  }

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}

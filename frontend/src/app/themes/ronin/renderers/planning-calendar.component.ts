import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  PlanningCalendarIntent,
  PlanningCalendarViewModel,
  PlanningChipPointerPhase,
} from '../../../features/planning/view-models/planning-calendar.view-model';
import { dayOfMonth, monthShort } from '@shared/format/ru-date';

/** `yyyy-mm-dd` → day number and short month for the day seal. */
function sealOf(iso: string): { day: string; month: string } {
  return { day: dayOfMonth(iso), month: monthShort(iso) };
}

/**
 * Ronin `planning.calendar` (koyomi): month totals as an ink-ruled figure row, the month grid as a table with ink
 * lines — weekends in vermilion, events as small strips with a coloured edge (expense ink, income pine, loan payment
 * usuzumi, overdue shu) — and the selected day on a sheet beside it; the list view is an agenda with day seals.
 * Plans are plans, not facts. Keeps the DOM contract: `.month__grid[role=grid]` forwarding `keydown`, days with
 * `data-date` and the roving `tabindex`, chip gestures forwarded for drag-and-drop.
 */
@Component({
  selector: 'rn-planning-calendar',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  template: `
    <section class="figs" aria-label="Итоги месяца">
      @for (total of vm().totals; track total.currencyId) {
        <div class="fig">
          <p class="rn-eyebrow">{{ total.label }}, {{ total.currencyCode }}</p>
          @if (total.subsetLabel) {
            <p><span class="rn-chip rn-chip--solid">{{ total.subsetLabel }}</span></p>
          }
          <p class="fig__value"><span class="rn-pos">{{ total.incomeText }}</span></p>
          <p class="fig__value">{{ total.expenseText }}</p>
          <p class="fig__hint" [class.rn-neg]="total.incomplete">{{ total.scopeText }}{{ total.incomplete ? ' · неполно: нет курса' : '' }}</p>
        </div>
      } @empty {
        @if (vm().totalsError; as message) {
          <div class="fig">
            <p class="rn-eyebrow">Осталось</p>
            <p class="fig__hint">{{ message }}</p>
            <button type="button" class="rn-btn rn-btn--ghost" (click)="action.emit({ type: 'retry-totals' })">Повторить</button>
          </div>
        }
      }
      <div class="fig">
        <p class="rn-eyebrow">Просрочено</p>
        <p class="fig__value" [class.rn-neg]="vm().overdueCount > 0">{{ vm().overdueCount }}</p>
        <p class="fig__hint">{{ vm().overdueHint }}</p>
      </div>
      @if (vm().loanPayments; as loans) {
        <div class="fig">
          <p class="rn-eyebrow">Платежи по кредитам в месяце</p>
          <p class="fig__value">{{ loans.count }}</p>
          <p class="fig__hint">Из графиков кредитов, к оплате: {{ loans.openCount }}.</p>
        </div>
      }
    </section>

    @if (vm().loansError; as message) {
      <div class="rn-notice" role="note">
        <app-icon name="alert" [size]="18" />
        <p class="notice__text">{{ message }}</p>
        <button type="button" class="rn-btn rn-btn--ghost" (click)="action.emit({ type: 'retry-loans' })">Повторить</button>
      </div>
    }
    @if (vm().overdueElsewhere.length > 0) {
      <div class="rn-notice rn-notice--shu" role="note">
        <app-icon name="alert" [size]="18" />
        <p class="notice__text">Просроченные платежи в других месяцах:</p>
        @for (entry of vm().overdueElsewhere; track entry.month) {
          <button type="button" class="rn-btn rn-btn--ghost" (click)="action.emit({ type: 'go-to-month', month: entry.month })">{{ entry.label }} — {{ entry.count }}</button>
        }
      </div>
    }

    @if (vm().status === 'loading') {
      <div class="rn-sheet">
        <app-loading-state label="Загрузка…">
          <app-skeleton height="56px" />
          <app-skeleton height="56px" />
          <app-skeleton height="56px" />
        </app-loading-state>
      </div>
    } @else if (vm().status === 'error') {
      <app-error-state [message]="vm().errorMessage ?? ''" (retry)="action.emit({ type: 'retry' })" />
    } @else if (vm().view === 'month') {
      <div class="plan-layout" [class.is-refreshing]="vm().refreshing" [attr.aria-busy]="vm().refreshing">
        <section class="rn-sheet month" aria-label="Календарь месяца">
          <div class="month__head">
            <p class="month__label rn-serif">{{ vm().monthLabel }}</p>
            <p class="rn-legend" aria-hidden="true">
              <span><span class="rn-key"></span>расход</span>
              <span><span class="rn-key rn-key--pine"></span>доход</span>
              <span><span class="rn-key rn-key--usu"></span>кредит</span>
              <span><span class="rn-key rn-key--shu"></span>просрочено</span>
            </p>
          </div>
          <div class="month__weekdays" aria-hidden="true">
            @for (weekday of vm().weekdays; track weekday; let i = $index) {
              <span [class.is-weekend]="i >= 5">{{ weekday }}</span>
            }
          </div>
          <div class="month__grid" role="grid" [attr.aria-label]="vm().monthLabel" (keydown)="action.emit({ type: 'grid-keydown', event: $event })">
            @for (week of vm().weeks; track week[0].date) {
              <div class="month__week" role="row">
                @for (day of week; track day.date; let i = $index) {
                  <div role="gridcell" class="month__cell" [class.is-outside]="!day.inMonth" [class.is-weekend]="i >= 5">
                    <button
                      type="button"
                      class="day"
                      [attr.data-date]="day.date"
                      [attr.tabindex]="day.tabStop ? 0 : -1"
                      [class.is-today]="day.isToday"
                      [class.is-selected]="day.selected"
                      [class.is-drop-target]="day.dropTarget"
                      [attr.aria-pressed]="day.selected"
                      [attr.aria-label]="day.ariaLabel"
                      (click)="action.emit({ type: 'select-day', date: day.date })"
                      (contextmenu)="action.emit({ type: 'day-context-menu', date: day.date, event: $event })"
                    >
                      <span class="day__number">{{ day.day }}@if (day.isToday) {<small> сегодня</small>}</span>
                      @if (day.amounts; as amounts) {
                        <span class="day__sums rn-amt" aria-hidden="true" [class.is-incomplete]="amounts.incomplete">
                          @if (amounts.incomeText) {
                            <span class="rn-pos">{{ amounts.incomeText }}</span>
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
                              class="ev"
                              [class.ev--income]="chip.kind === 'income'"
                              [class.ev--loan]="chip.kind === 'loan'"
                              [class.ev--attention]="chip.attention"
                              [class.ev--done]="chip.done"
                              [class.ev--draggable]="chip.draggable"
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

        <section class="rn-sheet day-panel" aria-live="polite" [attr.aria-label]="vm().selectedDay ? 'События дня' : 'Выбор дня'">
          @if (vm().selectedDay; as selected) {
            <div class="rn-sheet__head">
              <h2 class="rn-sheet__title">{{ selected.title }}</h2>
            </div>
            @if (selected.events.length === 0) {
              <p class="rn-muted">В этот день ничего не запланировано.</p>
            } @else {
              <ul class="agenda">
                @for (event of selected.events; track event.key) {
                  <ng-container *ngTemplateOutlet="eventRow; context: { $implicit: event, date: selected.date }" />
                }
              </ul>
            }
          } @else {
            <div class="rn-sheet__head"><h2 class="rn-sheet__title">День</h2></div>
            <p class="rn-muted">День не выбран</p>
          }
        </section>
      </div>
    } @else if (vm().empty; as empty) {
      <app-empty-state [title]="empty.title" [description]="empty.description" />
    } @else {
      <div class="day-groups" [attr.aria-busy]="vm().refreshing">
        @for (group of vm().dayGroups; track group.date) {
          <section class="rn-sheet day-group" [class.is-today]="group.isToday" [attr.aria-label]="group.title">
            <h2 class="day-group__title rn-serif">
              {{ group.title }}
              @if (group.isToday) {
                <span class="rn-chip rn-chip--solid">сегодня</span>
              }
            </h2>
            <ul class="agenda">
              @for (event of group.events; track event.key) {
                <ng-container *ngTemplateOutlet="eventRow; context: { $implicit: event, date: group.date }" />
              }
            </ul>
          </section>
        }
      </div>
    }

    <ng-template #eventRow let-event let-date="date">
      @let seal = sealOf(date);
      <li class="event" [class.event--loan]="event.kind === 'loan'">
        <span class="rn-day-seal" [class.is-attention]="event.statusTone === 'danger'" aria-hidden="true"><b>{{ seal.day }}</b><small>{{ seal.month }}</small></span>
        <div class="event__main">
          <span class="event__title">{{ event.title }}</span>
          <span class="event__note">{{ event.subtitle }}</span>
          @for (note of event.notes; track $index) {
            <span class="event__note">{{ note }}</span>
          }
        </div>
        <div class="event__side">
          <span class="rn-amt" [class.rn-pos]="event.positive">{{ event.amountText }}</span>
          <span class="rn-chip" [class.rn-chip--shu]="event.statusTone === 'danger'" [class.rn-chip--pine]="event.statusTone === 'success'" [class.rn-chip--ochre]="event.statusTone === 'warning'">{{ event.statusLabel }}</span>
        </div>
        <div class="event__actions">
          @if (event.actionsLabel) {
            <button type="button" class="rn-btn" [attr.aria-label]="event.actionsLabel" (click)="action.emit({ type: 'occurrence-actions', eventKey: event.key })">Действия</button>
          } @else if (event.loanLink; as link) {
            <a class="rn-sheet__link" [routerLink]="link.path" [queryParams]="link.query">{{ link.label }}</a>
            @if (event.loanAmountLink; as amountLink) {
              <a class="rn-sheet__link" [routerLink]="amountLink.path" [queryParams]="amountLink.query" data-testid="calendar-loan-change-amount">{{ amountLink.label }}</a>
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
    .figs {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
      margin: 0 0 16px;
      border-top: 1px solid var(--rn-line);
      border-bottom: 1px solid var(--rn-line);
    }
    .fig {
      padding: 10px 14px;
    }
    .fig + .fig {
      border-left: 1px solid var(--rn-line);
    }
    .fig:first-child {
      padding-left: 0;
    }
    .fig p {
      margin: 0;
    }
    .fig__value {
      font: 600 20px/1.3 var(--rn-font-display);
      white-space: nowrap;
    }
    .fig__hint {
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .rn-notice {
      flex-wrap: wrap;
      align-items: center;
      margin-bottom: 14px;
    }
    .notice__text {
      margin: 0;
    }
    .plan-layout {
      display: grid;
      grid-template-columns: minmax(0, 1fr) 340px;
      gap: 20px;
      align-items: start;
    }
    .is-refreshing .month__grid {
      opacity: 0.6;
    }
    .month__head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 6px 16px;
      margin-bottom: 10px;
    }
    .month__label {
      margin: 0;
      font-size: 22px;
      font-weight: 600;
    }
    .month__head .rn-legend {
      margin: 0;
    }
    .month__weekdays,
    .month__week {
      display: grid;
      grid-template-columns: repeat(7, minmax(0, 1fr));
    }
    .month__weekdays span {
      padding: 0 8px 6px;
      border-bottom: 1.5px solid var(--rn-ink);
      color: var(--rn-ink-3);
      font-size: 11px;
      font-weight: 600;
      letter-spacing: 0.12em;
      text-transform: uppercase;
    }
    .month__cell {
      min-width: 0;
      border-right: 1px solid var(--rn-line);
      border-bottom: 1px solid var(--rn-line);
    }
    .month__cell:last-child {
      border-right: 0;
    }
    .month__cell.is-outside {
      background: repeating-linear-gradient(135deg, transparent 0 6px, var(--rn-wash) 6px 7px);
    }
    .day {
      display: flex;
      flex-direction: column;
      align-items: stretch;
      gap: 3px;
      width: 100%;
      min-height: 96px;
      padding: 6px 7px;
      border: 0;
      background: transparent;
      color: var(--rn-ink);
      font: inherit;
      text-align: left;
      cursor: pointer;
    }
    .day:hover {
      background: var(--rn-wash);
    }
    .day:focus-visible {
      /* Transparent, not none: forced-colors mode paints it, a box-shadow ring is dropped there (WCAG 2.4.7). */
      outline: 2px solid transparent;
      outline-offset: -2px;
      box-shadow: inset 0 0 0 2px var(--rn-shu);
    }
    .day__number {
      font: 600 15px/1 var(--rn-font-display);
    }
    .day__number small {
      font: 600 10.5px var(--lw-font);
      letter-spacing: 0.06em;
      text-transform: uppercase;
    }
    .is-weekend .day__number,
    .month__weekdays .is-weekend {
      color: var(--rn-shu);
    }
    .is-outside .day__number {
      color: var(--rn-ink-3);
    }
    .day.is-today {
      box-shadow: inset 0 0 0 2px var(--rn-ink);
    }
    .day.is-selected {
      background: var(--rn-paper-2);
      box-shadow: inset 0 0 0 2px var(--rn-shu);
    }
    .day.is-drop-target {
      background: var(--rn-shu-soft);
    }
    .day__sums {
      display: flex;
      flex-direction: column;
      min-width: 0;
      font-size: 11.5px;
      line-height: 1.2;
    }
    .day__sums > span {
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .day__sums.is-incomplete > span::after {
      content: '*';
      color: var(--rn-ink-3);
    }
    .day__events {
      display: grid;
      gap: 3px;
      min-width: 0;
    }
    .ev {
      display: block;
      overflow: hidden;
      padding: 2px 5px 2px 6px;
      border-left: 2.5px solid var(--rn-ink);
      background: var(--rn-wash);
      font-size: 11.5px;
      line-height: 1.25;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .ev--income {
      border-color: var(--rn-pine);
      background: var(--rn-pine-soft);
    }
    .ev--loan {
      border-color: var(--rn-usu);
      background: var(--rn-paper-2);
    }
    .ev--attention {
      border-color: var(--rn-shu);
      background: var(--rn-shu-soft);
    }
    .ev--done {
      color: var(--rn-ink-3);
      text-decoration: line-through;
    }
    .ev--draggable {
      cursor: grab;
      touch-action: none;
      -webkit-touch-callout: none;
    }
    .day__more {
      color: var(--rn-ink-3);
      font-size: 11px;
    }
    .month__foot {
      margin: 10px 0 0;
    }
    .drag-ghost {
      position: fixed;
      z-index: 50;
      padding: 4px 8px;
      border-left: 3px solid var(--rn-shu);
      background: var(--rn-sheet);
      box-shadow: 0 8px 20px -10px rgba(0, 0, 0, 0.5);
      font-size: 12px;
      pointer-events: none;
    }
    .agenda {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .event {
      display: grid;
      grid-template-columns: 42px minmax(0, 1fr) auto;
      gap: 4px 10px;
      align-items: center;
      padding: 9px 0;
      border-top: 1px solid var(--rn-line);
    }
    .event:first-child {
      border-top: 0;
    }
    .rn-day-seal {
      grid-row: span 2;
      align-self: start;
    }
    .rn-day-seal.is-attention {
      border-color: var(--rn-shu);
      background: var(--rn-shu-soft);
      color: var(--rn-shu);
    }
    .event__main {
      display: grid;
      min-width: 0;
    }
    .event__title {
      font-weight: 500;
    }
    .event__note {
      color: var(--rn-ink-3);
      font-size: 12px;
    }
    .event__side {
      display: grid;
      justify-items: end;
      gap: 4px;
    }
    .event__actions {
      grid-column: 2 / -1;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: flex-end;
      gap: 4px 16px;
    }
    /* The theme link pushes itself right (margin-left: auto): two loan actions stay together on the right (#121). */
    .event .event__actions .rn-sheet__link {
      margin-left: 0;
    }
    .day-groups {
      display: grid;
      gap: 14px;
    }
    .day-group__title {
      display: flex;
      align-items: center;
      gap: 10px;
      margin: 0 0 6px;
      font-size: 18px;
      font-weight: 600;
    }
    @media (max-width: 1239px) {
      .plan-layout {
        grid-template-columns: minmax(0, 1fr);
      }
    }
    @media (max-width: 767px) {
      .figs {
        grid-template-columns: 1fr 1fr;
      }
      .fig:nth-child(odd) {
        padding-left: 0;
        border-left: 0;
      }
      .fig:nth-child(n + 3) {
        border-top: 1px solid var(--rn-line);
      }
      .fig__value {
        font-size: 17px;
      }
      .month {
        padding: 10px 6px;
      }
      .month__weekdays span {
        padding: 0 2px 4px;
        font-size: 10px;
        letter-spacing: 0.04em;
        text-align: center;
      }
      .day {
        align-items: center;
        min-height: 48px;
        padding: 6px 2px;
      }
      .day__sums {
        display: none;
      }
      .day__number small {
        display: none;
      }
      /* On phones a day shows dots instead of strips; the selected day lists the events (agenda). */
      .day__events {
        display: flex;
        flex-wrap: wrap;
        justify-content: center;
        gap: 3px;
      }
      .ev {
        width: 7px;
        height: 7px;
        padding: 0;
        border: 0;
        border-radius: 50%;
        background: var(--rn-ink);
        font-size: 0;
      }
      .ev--income {
        background: var(--rn-pine);
      }
      .ev--loan {
        background: var(--rn-usu);
      }
      .ev--attention {
        background: var(--rn-shu);
      }
      .day__more {
        font-size: 10px;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninPlanningCalendarComponent {
  readonly vm = input.required<PlanningCalendarViewModel>();
  readonly action = output<PlanningCalendarIntent>();

  protected readonly sealOf = sealOf;

  pointer(phase: PlanningChipPointerPhase, eventKey: string, event: PointerEvent): void {
    this.action.emit({ type: 'chip-pointer', phase, eventKey, event });
  }
}

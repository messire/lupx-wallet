import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardPaymentsIntent, DashboardPaymentsViewModel } from '../../../features/dashboard/view-models/dashboard-payments.view-model';
import { dateTile } from '../ui/rpg-dates';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `dashboard.payments` of the RPG theme — «Карта дней · ближайшие события» (rpg.md «Обзор»): the total and count,
 * then events with a date tile. Planned payments are plans (not facts); overdue ones carry a «Просрочен» tag.
 */
@Component({
  selector: 'rpg-dashboard-payments',
  standalone: true,
  imports: [RouterLink, RpgIconComponent],
  template: `
    @let view = vm();
    <section class="rpg-panel" aria-labelledby="dash-payments-title">
      <div class="rpg-phead">
        <div class="rpg-phead__t">
          <span class="rpg-lore" aria-hidden="true">Карта дней · 30 дней</span>
          <h2 id="dash-payments-title">Ближайшие платежи</h2>
        </div>
        <a class="rpg-link" [routerLink]="view.links.calendar">Календарь <rpg-icon name="chevron" [size]="16" /></a>
      </div>

      @if (view.stale) {
        <p class="rpg-stale" role="status">
          @if (view.status === 'error') {
            Данные устарели: обновить не удалось.
            <button type="button" (click)="retry()">Повторить</button>
          } @else {
            Обновляется…
          }
        </p>
      }

      @switch (view.status) {
        @case ('loading') {
          <div class="rpg-loading" role="status" aria-label="Загрузка платежей…">
            <span class="rpg-skel" style="--w: 45%; --h: 26px"></span>
            <span class="rpg-skel" style="--h: 44px"></span>
            <span class="rpg-skel" style="--h: 44px"></span>
          </div>
        }
        @case ('empty') {
          <div class="rpg-empty">
            <b>Нет ожидаемых платежей на 30 дней</b>
            <a class="rpg-link" [routerLink]="view.links.calendar">Открыть календарь</a>
          </div>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="rpg-error" role="alert">
              <p>{{ view.error || 'Не удалось загрузить платежи.' }}</p>
              <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()">Повторить</button>
            </div>
          }
        }
      }

      @if (view.summary; as summary) {
        <div class="sum">
          <b class="rpg-num">{{ summary.totalText }}</b>
          <span>
            {{ summary.countText }}
            @if (summary.overdueText) {
              · <span class="rpg-neg">просрочено {{ summary.overdueText }}</span>
            }
          </span>
        </div>
        @if (summary.incomplete) {
          <p class="warn"><rpg-icon name="alert" [size]="16" /><span><span class="rpg-tag rpg-tag--warn">Сумма неполная</span> для части платежей нет курса.</span></p>
        }
        <ul class="evt">
          @for (row of view.rows; track row.key) {
            @let tile = dateTile(row.date);
            <li [class.is-overdue]="row.isOverdue">
              <span class="evt__d" aria-hidden="true"><b>{{ tile.day }}</b><small>{{ tile.month }}</small></span>
              <span class="evt__t">
                <b>{{ row.title }}</b>
                <small>
                  <span class="rpg-dot" [class.rpg-dot--loan]="row.kind === 'loan'" [class.rpg-dot--neg]="row.kind !== 'loan'"></span>
                  {{ row.kind === 'loan' ? 'Платёж по кредиту' : 'Плановый расход' }} · {{ row.dateText }}
                  @if (row.isOverdue) {
                    <span class="rpg-tag rpg-tag--neg">Просрочен</span>
                  }
                </small>
              </span>
              <span class="evt__a rpg-num" [class.is-loan]="row.kind === 'loan'">{{ row.amountText }}</span>
            </li>
          }
        </ul>
      }
    </section>
  `,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
    .sum {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      gap: 4px 10px;
      margin-bottom: 6px;
      font-size: 13px;
      color: var(--lw-text-muted);
    }
    .sum b {
      font-size: 20px;
      color: var(--lw-text);
    }
    .warn {
      display: flex;
      gap: 8px;
      align-items: center;
      margin: 4px 0 8px;
      font-size: 13px;
      color: var(--lw-text-secondary);
    }
    .warn > rpg-icon {
      color: var(--lw-warning);
    }
    .evt {
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .evt li {
      display: grid;
      grid-template-columns: 42px minmax(0, 1fr) auto;
      align-items: center;
      gap: 10px;
      padding: 7px 0;
      border-bottom: 1px solid rgba(255, 255, 255, 0.05);
    }
    .evt li:last-child {
      border-bottom: 0;
    }
    .evt li.is-overdue .evt__d {
      box-shadow: inset 0 0 0 1px var(--lw-danger);
    }
    .evt__d {
      display: grid;
      place-items: center;
      width: 40px;
      height: 40px;
      border-radius: 5px;
      line-height: 1;
      background: #121229;
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .evt__d b {
      font-size: 16px;
      color: var(--rpg-gold-hi);
    }
    .evt__d small {
      font-size: 11px;
      color: var(--lw-text-muted);
    }
    .evt__t {
      min-width: 0;
    }
    .evt__t b {
      display: block;
      font-size: 14.5px;
      font-weight: 500;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .evt__t small {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 4px 6px;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .evt__a {
      font-weight: 700;
      font-size: 14.5px;
      color: var(--lw-danger);
    }
    .evt__a.is-loan {
      color: var(--rpg-xfer);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgDashboardPaymentsComponent {
  protected readonly dateTile = dateTile;

  readonly vm = input.required<DashboardPaymentsViewModel>();
  readonly action = output<DashboardPaymentsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../features/dashboard/view-models/dashboard-funds.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `dashboard.funds` of the RPG theme — «Доска квестов» (rpg.md «Обзор»): each fund as a quest line with its trail
 * (coverage of the goal by expenses and reserve, server percent) and waypoints 25/50/75 %. `isReached` is «цель
 * достигнута расходами» — shown as a gold seal tag, not as a covered reserve.
 */
@Component({
  selector: 'rpg-dashboard-funds',
  standalone: true,
  imports: [RouterLink, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    @let view = vm();
    <section class="rpg-panel" aria-labelledby="dash-funds-title">
      <div class="rpg-phead">
        <div class="rpg-phead__t">
          <span class="rpg-lore" aria-hidden="true">Доска квестов</span>
          <h2 id="dash-funds-title">Фонды</h2>
        </div>
        <a class="rpg-link" [routerLink]="view.links.funds">Все фонды <rpg-icon name="chevron" [size]="16" /></a>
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
          <div class="rpg-loading" role="status" aria-label="Загрузка фондов…">
            <span class="rpg-skel" style="--h: 44px"></span>
            <span class="rpg-skel" style="--h: 44px"></span>
          </div>
        }
        @case ('empty') {
          <div class="rpg-empty">
            <b>Активных фондов нет</b>
            <a class="rpg-link" [routerLink]="view.links.funds">Создать фонд</a>
          </div>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="rpg-error" role="alert">
              <p>{{ view.error || 'Не удалось загрузить фонды.' }}</p>
              <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()">Повторить</button>
            </div>
          }
        }
      }

      @if (view.rows.length > 0) {
        <ul class="quests">
          @for (fund of view.rows; track fund.id) {
            @let flash = fx.flashes().get(fund.id);
            <li class="quest rpg-flash" [class.is-flashing]="!!flash">
              @if (flash) {
                <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
              }
              <span class="quest__ico"><rpg-icon [name]="fund.isReached ? 'seal' : 'banner'" [size]="18" /></span>
              <div class="quest__b">
                <div class="quest__l">
                  <b>{{ fund.name }}</b>
                  <span class="rpg-num">покрыто {{ fund.percent }}%</span>
                </div>
                <div class="rpg-trail" [class.rpg-trail--reached]="fund.isReached">
                  <span
                    class="rpg-trail__track"
                    role="progressbar"
                    aria-valuemin="0"
                    aria-valuemax="100"
                    [attr.aria-valuenow]="fund.width"
                    [attr.aria-label]="'Прогресс фонда ' + fund.name"
                    [attr.aria-valuetext]="'покрыто ' + fund.percent + '% цели: ' + fund.text"
                  >
                    <i class="rpg-trail__fill" [style.--w.%]="fund.width"></i>
                    <i class="rpg-trail__wp" style="--p: 25%"></i>
                    <i class="rpg-trail__wp" style="--p: 50%"></i>
                    <i class="rpg-trail__wp" style="--p: 75%"></i>
                  </span>
                  <span class="rpg-trail__flag" aria-hidden="true"><rpg-icon [name]="fund.isReached ? 'seal' : 'banner'" [size]="12" /></span>
                </div>
                <div class="quest__s">
                  <span>{{ fund.text }}</span>
                  @if (fund.isReached) {
                    <span class="ok"><rpg-icon name="seal" [size]="14" />Цель достигнута</span>
                  }
                </div>
                @if (fund.deficitText) {
                  <p class="deficit">Дефицит обеспечения: <b class="rpg-num">{{ fund.deficitText }}</b></p>
                }
              </div>
            </li>
          }
        </ul>
        @if (view.hasMore) {
          <a class="rpg-link" [routerLink]="view.links.funds">Все фонды <rpg-icon name="chevron" [size]="16" /></a>
        }
      }
    </section>
  `,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
    .quests {
      display: grid;
      gap: 4px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .quest {
      display: flex;
      gap: 10px;
      padding: 7px 0;
    }
    .quest + .quest {
      border-top: 1px solid rgba(255, 255, 255, 0.05);
    }
    .quest__ico {
      display: grid;
      place-items: center;
      width: 32px;
      height: 32px;
      flex: none;
      border-radius: 5px;
      color: var(--rpg-gold);
      background: #121229;
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .quest__b {
      flex: 1;
      min-width: 0;
    }
    .quest__l {
      display: flex;
      justify-content: space-between;
      gap: 10px;
      font-size: 14.5px;
    }
    .quest__l b {
      font-weight: 700;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .quest__l span {
      font-weight: 700;
      color: var(--lw-text-secondary);
    }
    .quest__s {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 2px 10px;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .ok {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      font-weight: 700;
      color: var(--rpg-gold-hi);
    }
    .deficit {
      margin: 2px 0 0;
      font-size: 12.5px;
      color: var(--lw-danger);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgDashboardFundsComponent {
  protected readonly fx = inject(RpgMotionFx);

  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  constructor() {
    this.fx.watchChanges((change) => (change.kind === 'reserve' || change.kind === 'release' || change.kind === 'fund-spending' ? [change.entityId] : []));
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

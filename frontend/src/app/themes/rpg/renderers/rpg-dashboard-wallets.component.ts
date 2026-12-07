import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent } from '../ui/rpg-icon.component';

/**
 * `dashboard.wallets` of the RPG theme — the mini inventory (rpg.md «Обзор: мини-инвентарь»): a column of small
 * item slots with the balance; free amount, primary mark and «не в общей сумме» as text. No user colours here
 * (the summary carries none). Every state of the view model.
 */
@Component({
  selector: 'rpg-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    @let view = vm();
    <section [lwContextMenuTargets]="'data-wallet-id'" (contextMenuGesture)="action.emit({ type: 'wallet-gesture', gesture: $event })" class="rpg-panel" aria-labelledby="dash-wallets-title">
      <div class="rpg-phead">
        <div class="rpg-phead__t">
          <span class="rpg-lore" aria-hidden="true">Инвентарь</span>
          <h2 id="dash-wallets-title">Кошельки</h2>
        </div>
        <a class="rpg-link" [routerLink]="view.links.wallets">Все <rpg-icon name="chevron" [size]="16" /></a>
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
          <div class="rpg-loading" role="status" aria-label="Загрузка кошельков…">
            <span class="rpg-skel" style="--h: 52px"></span>
            <span class="rpg-skel" style="--h: 52px"></span>
          </div>
        }
        @case ('no-primary') {
          <ul class="slots">
            @for (wallet of view.lookupRows; track wallet.id) {
              <li [attr.data-wallet-id]="wallet.id" tabindex="0" class="slot">
                <span class="slot__frame"><rpg-icon name="pouch" [size]="22" /></span>
                <span class="slot__b">
                  <span class="slot__n">{{ wallet.name }}</span>
                  <span class="slot__bal rpg-num" [class.rpg-neg]="wallet.negative">{{ wallet.balanceText }}</span>
                </span>
              </li>
            }
          </ul>
        }
        @case ('error') {
          @if (!view.hasData) {
            <div class="rpg-error" role="alert">
              <p>{{ view.error || 'Не удалось загрузить кошельки.' }}</p>
              <button type="button" class="rpg-btn rpg-btn--sm" (click)="retry()">Повторить</button>
            </div>
          }
        }
      }

      @if (view.hasData) {
        @if (view.rows.length === 0) {
          <div class="rpg-empty">
            <b>Нет активных кошельков</b>
            <a class="rpg-link" [routerLink]="view.links.wallets">Создать кошелёк</a>
          </div>
        } @else {
          <ul class="slots">
            @for (wallet of view.rows; track wallet.id) {
              @let flash = fx.flashes().get(wallet.id);
              <li [attr.data-wallet-id]="wallet.id" tabindex="0" class="slot rpg-flash" [class.slot--main]="wallet.isPrimary" [class.is-flashing]="!!flash">
                @if (flash) {
                  <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
                  <span class="rpg-coins" aria-hidden="true"><i style="--x: 20%; --d: 0ms"></i><i style="--x: 50%; --d: 90ms"></i><i style="--x: 75%; --d: 170ms"></i></span>
                }
                <span class="slot__frame"><rpg-icon [name]="wallet.isPrimary ? 'card' : 'pouch'" [size]="22" /></span>
                <span class="slot__b">
                  <span class="slot__n">
                    {{ wallet.name }}
                    @if (wallet.isPrimary) {
                      <span class="rpg-tag rpg-tag--gold">Основной</span>
                    }
                  </span>
                  <span class="slot__bal rpg-num" [class.rpg-neg]="wallet.negative">{{ wallet.balanceText }}</span>
                  <span class="slot__meta">
                    @if (wallet.freeText) {
                      свободно <b class="rpg-num">{{ wallet.freeText }}</b>
                    } @else {
                      {{ wallet.currencyCode }}
                    }
                    @if (!wallet.includeInTotal) {
                      · не в общей сумме
                    }
                    @if (wallet.excludedReason) {
                      · <span class="rpg-warn">нет курса</span>
                    } @else if (wallet.hasExcludedAccounts) {
                      · <span class="rpg-warn">счёт без курса не учтён</span>
                    }
                  </span>
                </span>
              </li>
            }
          </ul>
          @if (view.moreCount > 0) {
            <a class="rpg-link more" [routerLink]="view.links.wallets">Ещё {{ view.moreCount }} <rpg-icon name="chevron" [size]="16" /></a>
          }
        }
      }
    </section>
  `,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
    .slots {
      display: grid;
      gap: 6px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .slot {
      display: flex;
      align-items: center;
      gap: 10px;
      min-width: 0;
      padding: 6px 8px;
      border-radius: 6px;
      background: rgba(8, 8, 20, 0.3);
      box-shadow: inset 0 0 0 1px var(--rpg-line);
    }
    .slot--main {
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), 0 0 0 1px rgba(224, 182, 96, 0.12);
    }
    .slot__frame {
      position: relative;
      flex: none;
      display: grid;
      place-items: center;
      width: 44px;
      height: 44px;
      border-radius: 6px;
      color: var(--rpg-gold);
      background: radial-gradient(circle at 50% 40%, #2b2950, #0f0f22 75%);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), inset 0 0 0 3px #121229, inset 0 0 0 4px #2e2b4e, inset 0 4px 10px rgba(0, 0, 0, 0.6);
    }
    .slot__b {
      display: grid;
      min-width: 0;
    }
    .slot__n {
      display: flex;
      align-items: center;
      gap: 6px;
      font-size: 14px;
      color: var(--lw-text-secondary);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .slot__bal {
      font-size: 16.5px;
      font-weight: 700;
    }
    .slot__meta {
      font-size: 12.5px;
      color: var(--lw-text-muted);
      overflow-wrap: anywhere;
    }
    .slot__meta b {
      color: var(--lw-success);
    }
    .more {
      margin-top: 6px;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgDashboardWalletsComponent {
  protected readonly fx = inject(RpgMotionFx);

  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  constructor() {
    this.fx.watchChanges((change) => change.walletIds ?? []);
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}

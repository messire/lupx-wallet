import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IconName } from '@shared/ui/icon/icon.component';
import {
  WalletCardViewModel,
  WalletsListIntent,
  WalletsListViewModel,
} from '../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../features/wallets/view-models/wallet-card-gesture.directive';
import { RpgMotionFx } from '../motion/rpg-motion-fx';
import { RpgIconComponent, RpgIconName } from '../ui/rpg-icon.component';

/** Item art of a wallet icon id (own drawings; the user's choice of icon is kept, only the drawing differs). */
const ITEM_ART: Partial<Record<IconName, RpgIconName>> = {
  card: 'card',
  cash: 'coins',
  wallet: 'pouch',
  fund: 'lockchest',
  chart: 'gem',
  debt: 'scroll',
};

/**
 * `wallets.list` of the RPG theme — «Инвентарь» (rpg.md «Кошельки»): every wallet is a compact inventory row (#163) with
 * a small framed item (the user's colour as a gem with a double ring), name with tags and balance; accounts, reserve
 * and free funds are in the detail panel of the selected row. The primary one has a gold frame; archived ones are dimmed. DOM contract kept: `data-wallet-id` on the
 * card, `.wallet-card__menu` with `data-wallet-menu-trigger`; drag-to-transfer gestures are forwarded.
 */
@Component({
  selector: 'rpg-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    <!-- #163: compact inventory rows; accounts, reserve and free funds are in the detail panel of the selected row. -->
    <ul class="inv" aria-label="Кошельки" [class.is-dragging]="vm().dragging">
      @for (wallet of vm().wallets; track wallet.id) {
        @let flash = fx.flashes().get(wallet.id);
        <li
          class="slot wallet-card rpg-flash"
          [lwWalletCard]="wallet.id"
          (lwWalletCardIntent)="action.emit($event)"
          [class.slot--main]="wallet.isPrimary"
          [class.slot--arch]="wallet.isArchived"
          [class.slot--sel]="wallet.selected"
          [class.slot--draggable]="wallet.drag.draggable"
          [class.slot--source]="wallet.drag.source"
          [class.slot--drop]="wallet.drag.dropTarget"
          [class.slot--blocked]="wallet.drag.dropBlocked"
          [class.is-flashing]="!!flash"
        >
          @if (flash) {
            <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
            <span class="rpg-coins" aria-hidden="true"
              ><i style="--x: 18px; --d: 0ms"></i><i style="--x: 44px; --d: 80ms"></i><i style="--x: 64px; --d: 160ms"></i><i style="--x: 32px; --d: 240ms"></i
            ></span>
          }
          <span class="slot__frame" aria-hidden="true">
            <span class="rpg-gem" [class.rpg-gem--none]="!wallet.color" [style.--gem]="wallet.color"></span>
            <rpg-icon class="slot__art" [name]="art(wallet)" [size]="22" />
          </span>
          <div class="slot__b">
            <a
              class="wallet-card__link slot__n"
              [routerLink]="[]"
              [queryParams]="wallet.detailQueryParams"
              queryParamsHandling="merge"
              [attr.aria-current]="wallet.selected ? 'true' : null"
              >{{ wallet.name }}</a
            >
            @if (wallet.isPrimary || wallet.isArchived || !wallet.includeInTotal || wallet.editing || wallet.excludedAccountCodes.length > 0) {
              <span class="slot__tags">
                @if (wallet.isPrimary) {
                  <span class="rpg-tag rpg-tag--gold">Основной</span>
                }
                @if (wallet.isArchived) {
                  <span class="rpg-tag">Архивный</span>
                }
                @if (!wallet.includeInTotal) {
                  <span class="rpg-tag">Не входит в итог</span>
                }
                @if (wallet.excludedAccountCodes.length > 0) {
                  <span class="rpg-tag">нет курса {{ wallet.excludedAccountCodes.join(', ') }}</span>
                }
                @if (wallet.editing) {
                  <span class="rpg-tag rpg-tag--mana">Открыто для редактирования</span>
                }
              </span>
            }
          </div>
          <p class="slot__bal rpg-num" [class.rpg-neg]="wallet.balanceNegative"><span class="visually-hidden">Фактический баланс: </span>{{ wallet.balanceText }}</p>
          <div class="wallet-card__menu">
            <button
              type="button"
              class="slot__menu"
              [attr.data-wallet-menu-trigger]="wallet.id"
              [attr.aria-expanded]="wallet.menuOpen"
              aria-haspopup="true"
              [attr.aria-label]="'Действия: ' + wallet.name"
              (click)="action.emit({ type: 'menu', walletId: wallet.id })"
            >
              <rpg-icon name="more" [size]="18" />
            </button>
          </div>
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }
    .inv {
      container: rpg-inv / inline-size;
      display: flex;
      flex-direction: column;
      gap: 6px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .slot {
      position: relative;
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto auto;
      align-items: center;
      gap: 12px;
      min-width: 0;
      min-height: 52px;
      padding: 6px 6px 6px 8px;
      border-radius: 6px;
      background: linear-gradient(180deg, #1f1f3c, #17172f);
      box-shadow: inset 0 0 0 1px var(--rpg-line);
      transition: box-shadow var(--lw-motion-fast) ease-out;
    }
    .slot:hover {
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d);
    }
    .slot:has(.wallet-card__link:focus-visible) {
      outline: 2px solid var(--lw-focus);
      outline-offset: 2px;
    }
    .slot--main {
      background:
        radial-gradient(300px 80px at 0 0, rgba(224, 182, 96, 0.12), transparent 70%),
        linear-gradient(180deg, #24224a, #19193a);
    }
    .slot--sel {
      box-shadow: inset 0 0 0 2px var(--rpg-gold-hi), inset 4px 0 0 var(--rpg-gold), 0 0 14px rgba(224, 182, 96, 0.22);
    }
    .slot--arch {
      opacity: 0.8;
      filter: saturate(0.6);
    }
    .slot--draggable {
      -webkit-touch-callout: none;
    }
    .inv.is-dragging {
      cursor: grabbing;
      user-select: none;
    }
    .slot--source {
      opacity: 0.5;
    }
    .slot--drop {
      box-shadow: inset 0 0 0 2px var(--rpg-gold-hi), 0 0 22px rgba(224, 182, 96, 0.35);
    }
    .slot--blocked {
      box-shadow: inset 0 0 0 2px var(--lw-danger);
    }
    .slot__frame {
      position: relative;
      display: grid;
      place-items: center;
      width: 40px;
      height: 40px;
      border-radius: 5px;
      color: var(--rpg-gold);
      background: radial-gradient(circle at 50% 40%, #2b2950, #0f0f22 75%);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), inset 0 0 0 3px #121229, inset 0 0 0 4px #2e2b4e;
    }
    .slot--main .slot__frame {
      box-shadow: inset 0 0 0 1.5px var(--rpg-gold), inset 0 0 0 3px #121229, inset 0 0 0 4px var(--rpg-gold-d), 0 0 10px rgba(224, 182, 96, 0.2);
    }
    .slot__frame .rpg-gem {
      position: absolute;
      left: -4px;
      top: -4px;
      transform: scale(0.75);
    }
    .slot__b {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 4px 8px;
      min-width: 0;
    }
    .slot__n {
      font-size: 15px;
      font-weight: 700;
      line-height: 1.25;
      overflow-wrap: anywhere;
    }
    .wallet-card__link {
      color: var(--lw-text);
      text-decoration: none;
    }
    .wallet-card__link::after {
      content: '';
      position: absolute;
      inset: 0;
      border-radius: 6px;
    }
    .wallet-card__link:focus-visible {
      /* Transparent, not none: forced-colors mode paints it, a box-shadow ring is dropped there (WCAG 2.4.7). */
      outline: 2px solid transparent;
      outline-offset: 2px;
    }
    .slot__tags {
      display: inline-flex;
      flex-wrap: wrap;
      gap: 4px;
    }
    .slot__bal {
      margin: 0;
      font-size: 16px;
      font-weight: 700;
      text-align: right;
      white-space: nowrap;
    }
    .wallet-card__menu {
      position: relative;
      z-index: 1;
      flex: none;
    }
    .slot__menu {
      display: grid;
      place-items: center;
      width: var(--lw-control-height);
      height: var(--lw-control-height);
      border: 0;
      border-radius: 5px;
      color: var(--lw-text-secondary);
      background: transparent;
      cursor: pointer;
    }
    .slot__menu:hover,
    .slot__menu[aria-expanded='true'] {
      color: var(--rpg-gold-hi);
      background: rgba(224, 182, 96, 0.1);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d);
    }
    .slot__menu:focus-visible {
      outline: 2px solid var(--lw-focus);
      outline-offset: 1px;
    }
    @container rpg-inv (max-width: 440px) {
      .slot {
        grid-template-columns: auto minmax(0, 1fr) auto;
        grid-template-areas:
          'frame body menu'
          'frame bal menu';
        row-gap: 2px;
      }
      .slot__frame {
        grid-area: frame;
      }
      .slot__b {
        grid-area: body;
      }
      .slot__bal {
        grid-area: bal;
        text-align: left;
      }
      .wallet-card__menu {
        grid-area: menu;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgWalletsListComponent {
  protected readonly fx = inject(RpgMotionFx);

  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  constructor() {
    this.fx.watchChanges((change) => change.walletIds ?? []);
  }

  art(wallet: WalletCardViewModel): RpgIconName {
    return ITEM_ART[wallet.icon] ?? 'chest';
  }
}

import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IconName } from '@shared/ui/icon/icon.component';
import {
  WalletCardViewModel,
  WalletPointerPhase,
  WalletsListIntent,
  WalletsListViewModel,
} from '../../../features/wallets/view-models/wallets-list.view-model';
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
 * `wallets.list` of the RPG theme — «Инвентарь» (rpg.md «Кошельки»): every wallet is an inventory slot with a framed
 * item (the user's colour as a gem with a double ring, display currency), balance, the free/reserve split and
 * accounts. The primary one has a gold frame; archived ones are dimmed. DOM contract kept: `data-wallet-id` on the
 * card, `.wallet-card__menu` with `data-wallet-menu-trigger`; drag-to-transfer gestures are forwarded.
 */
@Component({
  selector: 'rpg-wallets-list',
  standalone: true,
  imports: [RouterLink, RpgIconComponent],
  providers: [RpgMotionFx],
  template: `
    <ul class="inv" aria-label="Кошельки" [class.is-dragging]="vm().dragging">
      @for (wallet of vm().wallets; track wallet.id) {
        @let flash = fx.flashes().get(wallet.id);
        <li
          class="slot wallet-card rpg-flash"
          [attr.data-wallet-id]="wallet.id"
          [class.slot--main]="wallet.isPrimary"
          [class.slot--arch]="wallet.isArchived"
          [class.slot--sel]="wallet.selected"
          [class.slot--draggable]="wallet.drag.draggable"
          [class.slot--source]="wallet.drag.source"
          [class.slot--drop]="wallet.drag.dropTarget"
          [class.slot--blocked]="wallet.drag.dropBlocked"
          [class.is-flashing]="!!flash"
          (pointerdown)="pointer('down', wallet.id, $event)"
          (pointermove)="pointer('move', wallet.id, $event)"
          (pointerup)="pointer('up', wallet.id, $event)"
          (pointercancel)="pointer('cancel', wallet.id, $event)"
          (touchmove)="action.emit({ type: 'touch-move', event: $event })"
          (contextmenu)="action.emit({ type: 'context-menu', walletId: wallet.id, event: $event })"
          (dragstart)="$event.preventDefault()"
        >
          @if (flash) {
            <span class="rpg-flash__tag" role="status">{{ flash.label }}</span>
            <span class="rpg-coins" aria-hidden="true"
              ><i style="--x: 18px; --d: 0ms"></i><i style="--x: 44px; --d: 80ms"></i><i style="--x: 64px; --d: 160ms"></i><i style="--x: 32px; --d: 240ms"></i
            ></span>
          }
          <span class="slot__frame" aria-hidden="true">
            <span class="rpg-gem" [class.rpg-gem--none]="!wallet.color" [style.--gem]="wallet.color"></span>
            <rpg-icon class="slot__art" [name]="art(wallet)" [size]="32" />
            <span class="slot__cur">{{ wallet.displayCurrencyCode }}</span>
          </span>
          <div class="slot__b">
            <div class="slot__hd">
              <h3 class="slot__n">
                <a class="wallet-card__link" [routerLink]="[]" [queryParams]="wallet.detailQueryParams" queryParamsHandling="merge">{{ wallet.name }}</a>
              </h3>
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
            </div>
            <p class="slot__type">
              {{ wallet.typeName }}@if (wallet.typeName) {<span aria-hidden="true"> · </span>}<span title="Валюта отображения"><span class="visually-hidden">валюта отображения </span><span aria-hidden="true">в </span>{{ wallet.displayCurrencyCode }}</span>
            </p>
            @if (wallet.isPrimary || wallet.isArchived || !wallet.includeInTotal || wallet.editing) {
              <p class="slot__tags">
                @if (wallet.isPrimary) {
                  <span class="rpg-tag rpg-tag--gold">Основной</span>
                }
                @if (wallet.isArchived) {
                  <span class="rpg-tag">Архивный</span>
                }
                @if (!wallet.includeInTotal) {
                  <span class="rpg-tag">Не входит в итог</span>
                }
                @if (wallet.editing) {
                  <span class="rpg-tag rpg-tag--mana">Открыто для редактирования</span>
                }
              </p>
            }
            <p class="slot__bal rpg-num" [class.rpg-neg]="wallet.balanceNegative"><span class="visually-hidden">Фактический баланс: </span>{{ wallet.balanceText }}</p>

            @if (wallet.accounts.length > 1) {
              <ul class="slot__acc" aria-label="Счета кошелька">
                @for (account of wallet.accounts; track account.id) {
                  <li [class.is-arch]="account.archived">
                    <span>{{ account.currencyCode }}@if (account.archived) {<span> · в архиве</span>}</span>
                    <b class="rpg-num" [class.rpg-neg]="account.negative">{{ account.balanceText }}</b>
                  </li>
                }
              </ul>
            }
            @if (wallet.excludedAccountCodes.length > 0) {
              <p class="slot__warn"><rpg-icon name="alert" [size]="14" />Без курса не учтены: {{ wallet.excludedAccountCodes.join(', ') }}</p>
            }

            @if (wallet.funds; as funds) {
              <dl class="slot__split">
                <div>
                  <dt>Свободно</dt>
                  <dd class="rpg-num" [class.rpg-neg]="funds.freeNegative">{{ funds.freeText }}</dd>
                </div>
                <div>
                  <dt>Резерв</dt>
                  <dd class="rpg-num rpg-mana">{{ funds.reservedText }}</dd>
                </div>
              </dl>
              @if (funds.deficitText) {
                <p class="slot__warn slot__warn--neg"><rpg-icon name="alert" [size]="14" />Дефицит обеспечения: {{ funds.deficitText }}</p>
              }
            }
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
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(320px, 100%), 1fr));
      gap: 12px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .slot {
      position: relative;
      display: flex;
      gap: 14px;
      min-width: 0;
      padding: 12px;
      border-radius: 6px;
      background: linear-gradient(180deg, #1f1f3c, #17172f);
      box-shadow: inset 0 0 0 1px var(--rpg-line), 0 4px 12px rgba(0, 0, 0, 0.25);
      transition: box-shadow var(--lw-motion-fast) ease-out;
    }
    .slot:hover {
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), 0 4px 12px rgba(0, 0, 0, 0.25);
    }
    .slot:has(.wallet-card__link:focus-visible) {
      outline: 2px solid var(--lw-focus);
      outline-offset: 2px;
    }
    .slot--main {
      background:
        radial-gradient(300px 120px at 0 0, rgba(224, 182, 96, 0.12), transparent 70%),
        linear-gradient(180deg, #24224a, #19193a);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), 0 0 0 1px rgba(224, 182, 96, 0.15), 0 6px 18px rgba(0, 0, 0, 0.3);
    }
    .slot--sel {
      box-shadow: inset 0 0 0 2px var(--rpg-gold-hi), 0 0 18px rgba(224, 182, 96, 0.25);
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
      flex: none;
      display: grid;
      place-items: center;
      width: 84px;
      height: 84px;
      border-radius: 6px;
      color: var(--rpg-gold);
      background: radial-gradient(circle at 50% 40%, #2b2950, #0f0f22 75%);
      box-shadow: inset 0 0 0 1px var(--rpg-gold-d), inset 0 0 0 4px #121229, inset 0 0 0 5px #2e2b4e, inset 0 6px 14px rgba(0, 0, 0, 0.6);
    }
    .slot--main .slot__frame {
      box-shadow: inset 0 0 0 1.5px var(--rpg-gold), inset 0 0 0 4px #121229, inset 0 0 0 5px var(--rpg-gold-d), inset 0 6px 14px rgba(0, 0, 0, 0.6), 0 0 14px rgba(224, 182, 96, 0.2);
    }
    .slot__frame .rpg-gem {
      position: absolute;
      left: 10px;
      top: 10px;
    }
    .slot__art {
      margin-top: -8px;
    }
    .slot__cur {
      position: absolute;
      bottom: 6px;
      left: 0;
      right: 0;
      text-align: center;
      font: 700 11.5px var(--lw-font);
      letter-spacing: 0.08em;
      color: var(--lw-text-secondary);
    }
    .slot__b {
      flex: 1;
      min-width: 0;
      display: flex;
      flex-direction: column;
    }
    .slot__hd {
      display: flex;
      align-items: flex-start;
      gap: 6px;
    }
    .slot__n {
      flex: 1;
      min-width: 0;
      margin: 0;
      font-size: 16px;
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
    .wallet-card__menu {
      position: relative;
      z-index: 1;
      flex: none;
      margin: -6px -6px 0 0;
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
    .slot__type {
      margin: 1px 0 0;
      font-size: 12.5px;
      color: var(--lw-text-muted);
    }
    .slot__tags {
      display: flex;
      flex-wrap: wrap;
      gap: 4px;
      margin: 5px 0 0;
    }
    .slot__bal {
      margin: 4px 0 4px;
      font-size: 22px;
      font-weight: 700;
      white-space: normal;
      overflow-wrap: anywhere;
    }
    .slot__acc {
      display: grid;
      gap: 2px;
      margin: 0 0 4px;
      padding: 4px 0;
      list-style: none;
      border-block: 1px dashed rgba(224, 182, 96, 0.15);
      font-size: 13px;
    }
    .slot__acc li {
      display: flex;
      justify-content: space-between;
      gap: 8px;
      color: var(--lw-text-secondary);
    }
    .slot__acc li.is-arch {
      color: var(--lw-text-muted);
    }
    .slot__split {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 2px 10px;
      margin: auto 0 0;
      padding-top: 6px;
      border-top: 1px solid rgba(224, 182, 96, 0.12);
      font-size: 12.5px;
    }
    .slot__split div {
      display: flex;
      gap: 5px;
    }
    .slot__split dt {
      color: var(--lw-text-muted);
    }
    .slot__split dd {
      margin: 0;
      font-weight: 700;
      color: var(--lw-success);
    }
    .slot__split dd.rpg-mana {
      color: var(--rpg-mana);
    }
    .slot__split dd.rpg-neg {
      color: var(--lw-danger);
    }
    .slot__warn {
      display: flex;
      align-items: center;
      gap: 5px;
      margin: 4px 0 0;
      font-size: 12.5px;
      color: var(--lw-warning);
    }
    .slot__warn--neg {
      color: var(--lw-danger);
    }
    @media (max-width: 767px) {
      .inv {
        gap: 8px;
      }
      .slot {
        gap: 10px;
        padding: 10px;
      }
      .slot__frame {
        width: 64px;
        height: 64px;
      }
      .slot__frame .rpg-gem {
        left: 7px;
        top: 7px;
      }
      .slot__bal {
        font-size: 19px;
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

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}

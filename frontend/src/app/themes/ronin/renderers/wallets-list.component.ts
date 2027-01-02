import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { WalletCardGestureDirective } from '../../../features/wallets/view-models/wallet-card-gesture.directive';
import { confirmedChanges } from '../ui/motion';

/**
 * Ronin `wallets.list`: wallets as tanzaku paper strips laid as compact rows (#163) — the wallet's own colour as the
 * strip edge (with an ink border, never text colour), name and chips, the balance in Spectral; accounts, free/reserve
 * and warnings are in the detail panel of the selected row. Keeps the DOM contract: `data-wallet-id` on the card, `.wallet-card__menu` with
 * `data-wallet-menu-trigger`, the card gestures forwarded for drag-to-transfer.
 */
@Component({
  selector: 'rn-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective, RouterLink],
  template: `
    <!-- #163: the tanzaku laid as compact paper rows; accounts, reserve and free funds are in the detail panel of the
         selected row. -->
    <ul class="tanzaku-row" aria-label="Кошельки" [class.is-dragging]="vm().dragging">
      @for (wallet of vm().wallets; track wallet.id) {
        <li
          class="tanzaku wallet-card"
          [lwWalletCard]="wallet.id"
          (lwWalletCardIntent)="action.emit($event)"
          [class.is-archived]="wallet.isArchived"
          [class.is-selected]="wallet.selected"
          [class.is-draggable]="wallet.drag.draggable"
          [class.is-drag-source]="wallet.drag.source"
          [class.is-drop-target]="wallet.drag.dropTarget"
          [class.is-drop-blocked]="wallet.drag.dropBlocked"
          [class.is-inked]="inked().has(wallet.id)"
        >
          <span class="tanzaku__color" [style.background]="wallet.color ?? null" aria-hidden="true"></span>
          <div class="tanzaku__t">
            <a
              class="tanzaku__link"
              [routerLink]="[]"
              [queryParams]="wallet.detailQueryParams"
              queryParamsHandling="merge"
              [attr.aria-current]="wallet.selected ? 'true' : null"
              >{{ wallet.name }}</a
            >
            @if (wallet.isPrimary || wallet.isArchived || !wallet.includeInTotal || wallet.editing || wallet.excludedAccountCodes.length > 0) {
              <span class="tanzaku__chips">
                @if (wallet.isPrimary) {
                  <span class="rn-chip rn-chip--solid">Основной</span>
                }
                @if (wallet.isArchived) {
                  <span class="rn-chip">Архивный</span>
                }
                @if (!wallet.includeInTotal) {
                  <span class="rn-chip">Не входит в итог</span>
                }
                @if (wallet.excludedAccountCodes.length > 0) {
                  <span class="rn-chip rn-chip--shu">нет курса {{ wallet.excludedAccountCodes.join(', ') }}</span>
                }
                @if (wallet.editing) {
                  <span class="rn-chip rn-chip--shu">Открыто для редактирования</span>
                }
              </span>
            }
          </div>
          <p class="tanzaku__bal" [class.rn-neg]="wallet.balanceNegative">
            <span class="visually-hidden">Фактический баланс: </span>{{ wallet.balanceText }}
          </p>
          <div class="wallet-card__menu">
            <button
              type="button"
              class="rn-icon-btn"
              [attr.data-wallet-menu-trigger]="wallet.id"
              [attr.aria-expanded]="wallet.menuOpen"
              aria-haspopup="true"
              [attr.aria-label]="'Действия: ' + wallet.name"
              (click)="action.emit({ type: 'menu', walletId: wallet.id })"
            >
              <span aria-hidden="true">⋯</span>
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
    .tanzaku-row {
      container: rn-rows / inline-size;
      display: flex;
      flex-direction: column;
      gap: 6px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .tanzaku {
      position: relative;
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto auto;
      align-items: center;
      gap: 12px;
      min-width: 0;
      min-height: 52px;
      padding: 6px 6px 6px 24px;
      border-top: 2px solid var(--rn-ink);
      background: var(--rn-sheet);
      box-shadow: 0 1px 0 var(--rn-line);
    }
    .tanzaku:has(.tanzaku__link:focus-visible) {
      box-shadow: var(--rn-focus-ring);
    }
    .tanzaku:hover {
      box-shadow: 0 1px 0 var(--rn-line), 0 0 0 1px var(--rn-ink-3);
    }
    .tanzaku__color {
      position: absolute;
      top: 0;
      bottom: 0;
      left: 0;
      width: 12px;
      /* ADR-0015 §6: a two-tone ring — ink (≥ 3:1 on the paper) outside, the sheet inside — keeps any HEX visible. */
      box-shadow: inset 0 0 0 1.5px var(--rn-ink), inset 0 0 0 3px var(--rn-sheet);
      background: repeating-linear-gradient(135deg, var(--rn-paper-2) 0 3px, var(--rn-sheet) 3px 6px);
    }
    .tanzaku__t {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 4px 8px;
      min-width: 0;
    }
    .wallet-card__menu {
      position: relative;
      z-index: 1;
      flex: none;
    }
    .tanzaku__link {
      color: var(--rn-ink);
      font: 600 16px/1.2 var(--rn-font-display);
      text-decoration: none;
      overflow-wrap: anywhere;
    }
    .tanzaku__link::after {
      content: '';
      position: absolute;
      inset: 0;
    }
    .tanzaku__link:focus-visible {
      /* Transparent, not none: forced-colors mode paints it, a box-shadow ring is dropped there (WCAG 2.4.7). */
      outline: 2px solid transparent;
      outline-offset: 2px;
    }
    .tanzaku__chips {
      display: inline-flex;
      flex-wrap: wrap;
      gap: 4px;
    }
    .tanzaku__bal {
      margin: 0;
      font: 600 17px/1.1 var(--rn-font-display);
      font-variant-numeric: tabular-nums lining-nums;
      text-align: right;
      white-space: nowrap;
    }
    .is-archived {
      border-top-style: dashed;
      border-top-color: var(--rn-line-ui);
      background: transparent;
      box-shadow: none;
    }
    .is-archived .tanzaku__link,
    .is-archived .tanzaku__bal {
      color: var(--rn-ink-2);
    }
    .is-selected {
      outline: 2px solid var(--rn-ink);
      outline-offset: -2px;
      box-shadow: inset 0 -3px 0 var(--rn-shu);
    }
    .is-draggable {
      -webkit-touch-callout: none;
    }
    .is-dragging {
      cursor: grabbing;
      user-select: none;
    }
    .is-drag-source {
      opacity: 0.5;
    }
    .is-drop-target {
      outline: 2px solid var(--rn-shu);
      outline-offset: -2px;
      background: var(--rn-shu-soft);
    }
    .is-drop-blocked {
      border-top-style: dashed;
      opacity: 0.7;
    }
    @container rn-rows (max-width: 440px) {
      .tanzaku {
        grid-template-columns: minmax(0, 1fr) auto;
        grid-template-areas:
          't menu'
          'bal menu';
        row-gap: 2px;
        padding-left: 20px;
      }
      .tanzaku__t {
        grid-area: t;
      }
      .tanzaku__bal {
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
export class RoninWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();

  /** Wallets whose balance a confirmed write just changed (transfer, operation): a brief ink wash. */
  protected readonly inked = confirmedChanges((change) => change.walletIds ?? []);
}

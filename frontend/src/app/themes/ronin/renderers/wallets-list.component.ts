import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { WalletPointerPhase, WalletsListIntent, WalletsListViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { confirmedChanges } from '../ui/motion';

/**
 * Ronin `wallets.list`: wallets as tanzaku — vertical paper strips hanging on a cord, the wallet's own colour as the
 * strip edge (with an ink border, never text colour), type and currency in small caps, the balance in Spectral and
 * free/reserve under it. Keeps the DOM contract: `data-wallet-id` on the card, `.wallet-card__menu` with
 * `data-wallet-menu-trigger`, the card gestures forwarded for drag-to-transfer.
 */
@Component({
  selector: 'rn-wallets-list',
  standalone: true,
  imports: [RouterLink, IconComponent],
  template: `
    <ul class="tanzaku-row" aria-label="Кошельки" [class.is-dragging]="vm().dragging">
      @for (wallet of vm().wallets; track wallet.id) {
        <li
          class="tanzaku wallet-card"
          [attr.data-wallet-id]="wallet.id"
          [class.is-archived]="wallet.isArchived"
          [class.is-selected]="wallet.selected"
          [class.is-draggable]="wallet.drag.draggable"
          [class.is-drag-source]="wallet.drag.source"
          [class.is-drop-target]="wallet.drag.dropTarget"
          [class.is-drop-blocked]="wallet.drag.dropBlocked"
          [class.is-inked]="inked().has(wallet.id)"
          (pointerdown)="pointer('down', wallet.id, $event)"
          (pointermove)="pointer('move', wallet.id, $event)"
          (pointerup)="pointer('up', wallet.id, $event)"
          (pointercancel)="pointer('cancel', wallet.id, $event)"
          (touchmove)="action.emit({ type: 'touch-move', event: $event })"
          (contextmenu)="action.emit({ type: 'context-menu', walletId: wallet.id, event: $event })"
          (dragstart)="$event.preventDefault()"
        >
          <span class="tanzaku__color" [style.background]="wallet.color ?? null" aria-hidden="true"></span>
          <div class="tanzaku__top">
            <p class="tanzaku__type">
              @if (wallet.typeName) {
                {{ wallet.typeName }}<span aria-hidden="true"> · </span>
              }
              <span class="visually-hidden">валюта отображения </span>{{ wallet.displayCurrencyCode }}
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
          </div>
          <h3 class="tanzaku__name">
            <a class="tanzaku__link" [routerLink]="[]" [queryParams]="wallet.detailQueryParams" queryParamsHandling="merge">{{ wallet.name }}</a>
          </h3>
          <p class="tanzaku__chips">
            @if (wallet.isPrimary) {
              <span class="rn-chip rn-chip--solid">Основной</span>
            }
            @if (wallet.isArchived) {
              <span class="rn-chip">Архивный</span>
            }
            @if (!wallet.includeInTotal) {
              <span class="rn-chip">Не входит в итог</span>
            }
            @if (wallet.editing) {
              <span class="rn-chip rn-chip--shu">Открыто для редактирования</span>
            }
          </p>

          <p class="tanzaku__bal" [class.rn-neg]="wallet.balanceNegative">
            <span class="visually-hidden">Фактический баланс: </span>{{ wallet.balanceText }}
          </p>

          @if (wallet.accounts.length > 1) {
            <ul class="tanzaku__accounts" aria-label="Счета кошелька">
              @for (account of wallet.accounts; track account.id) {
                <li [class.is-archived]="account.archived">
                  <span>{{ account.currencyCode }}@if (account.archived) {<span> · в архиве</span>}</span>
                  <span class="rn-amt" [class.rn-neg]="account.negative">{{ account.balanceText }}</span>
                </li>
              }
            </ul>
          }
          @if (wallet.excludedAccountCodes.length > 0) {
            <p class="tanzaku__warn"><app-icon name="alert" [size]="14" />Без курса не учтены: {{ wallet.excludedAccountCodes.join(', ') }}</p>
          }

          @if (wallet.funds; as funds) {
            <dl class="tanzaku__split">
              <div>
                <dt><span class="rn-key" aria-hidden="true"></span>Свободно</dt>
                <dd class="rn-amt" [class.rn-neg]="funds.freeNegative">{{ funds.freeText }}</dd>
              </div>
              <div>
                <dt><span class="rn-key rn-key--usu" aria-hidden="true"></span>Резерв</dt>
                <dd class="rn-amt">{{ funds.reservedText }}</dd>
              </div>
            </dl>
            @if (funds.deficitText) {
              <p class="tanzaku__warn"><app-icon name="alert" [size]="14" />Дефицит обеспечения: {{ funds.deficitText }}</p>
            }
          }
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }
    .tanzaku-row {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(236px, 100%), 1fr));
      gap: 26px 16px;
      margin: 0;
      padding: 14px 0 0;
      list-style: none;
    }
    .tanzaku {
      position: relative;
      display: flex;
      flex-direction: column;
      gap: 6px;
      min-width: 0;
      min-height: 220px;
      padding: 14px 12px 14px 24px;
      border-top: 2px solid var(--rn-ink);
      background: var(--rn-sheet);
      box-shadow: 0 1px 0 var(--rn-line), 0 14px 22px -22px rgba(28, 26, 23, 0.6);
      container-type: inline-size;
    }
    /* The hanging cord. */
    .tanzaku::before {
      content: '';
      position: absolute;
      top: -13px;
      left: 50%;
      width: 1px;
      height: 11px;
      background: var(--rn-ink-3);
    }
    .tanzaku:has(.tanzaku__link:focus-visible) {
      box-shadow: var(--rn-focus-ring);
    }
    .tanzaku:hover {
      box-shadow: 0 1px 0 var(--rn-line), 0 0 0 1px var(--rn-ink-3), 0 14px 22px -22px rgba(28, 26, 23, 0.6);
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
    .tanzaku__top {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: 6px;
    }
    .tanzaku__type {
      margin: 6px 0 0;
      color: var(--rn-ink-3);
      font-size: 11px;
      font-weight: 600;
      letter-spacing: 0.12em;
      text-transform: uppercase;
      overflow-wrap: break-word;
      hyphens: auto;
    }
    @media (max-width: 479px) {
      .tanzaku__type {
        letter-spacing: 0.06em;
      }
    }
    .wallet-card__menu {
      position: relative;
      z-index: 1;
      flex: none;
      margin: -6px -6px 0 0;
    }
    .tanzaku__name {
      margin: 0;
      font: 600 19px/1.2 var(--rn-font-display);
      overflow-wrap: anywhere;
    }
    .tanzaku__link {
      color: var(--rn-ink);
      text-decoration: none;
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
      display: flex;
      flex-wrap: wrap;
      gap: 4px;
      margin: 0;
    }
    .tanzaku__chips:empty {
      display: none;
    }
    .tanzaku__bal {
      margin: auto 0 0;
      padding-top: 10px;
      font: 600 25px/1.1 var(--rn-font-display);
      font-variant-numeric: tabular-nums lining-nums;
      overflow-wrap: anywhere;
    }
    @container (max-width: 230px) {
      .tanzaku__bal {
        font-size: 21px;
      }
    }
    .tanzaku__accounts {
      display: grid;
      gap: 2px;
      margin: 0;
      padding: 0;
      list-style: none;
      font-size: 12.5px;
    }
    .tanzaku__accounts li {
      display: flex;
      justify-content: space-between;
      gap: 8px;
    }
    .tanzaku__accounts li > span:first-child {
      color: var(--rn-ink-3);
      font-weight: 600;
    }
    .tanzaku__accounts li.is-archived .rn-amt {
      color: var(--rn-ink-3);
    }
    .tanzaku__split {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 4px 10px;
      margin: 4px 0 0;
      padding-top: 8px;
      border-top: 1px solid var(--rn-line);
      font-size: 12px;
    }
    .tanzaku__split dt {
      display: flex;
      align-items: center;
      gap: 5px;
      color: var(--rn-ink-3);
    }
    .tanzaku__split .rn-key {
      width: 10px;
    }
    .tanzaku__split dd {
      margin: 2px 0 0;
      font-size: 13px;
      overflow-wrap: anywhere;
      white-space: normal;
    }
    .tanzaku__warn {
      display: flex;
      align-items: center;
      gap: 6px;
      margin: 0;
      color: var(--rn-shu);
      font-size: 12px;
      font-weight: 500;
    }
    .is-archived {
      border-top-style: dashed;
      border-top-color: var(--rn-line-ui);
      background: transparent;
      box-shadow: none;
    }
    .is-archived .tanzaku__name,
    .is-archived .tanzaku__bal {
      color: var(--rn-ink-2);
    }
    .is-selected {
      outline: 2px solid var(--rn-ink);
      outline-offset: 3px;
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
      outline-offset: 3px;
      background: var(--rn-shu-soft);
    }
    .is-drop-blocked {
      border-top-style: dashed;
      opacity: 0.7;
    }
    @media (max-width: 767px) {
      .tanzaku-row {
        grid-template-columns: repeat(2, minmax(0, 1fr));
        gap: 22px 12px;
      }
      .tanzaku {
        min-height: 0;
        padding: 10px 8px 12px 18px;
      }
      .tanzaku__name {
        font-size: 16px;
      }
      .tanzaku__bal {
        font-size: 19px;
      }
      .tanzaku__split {
        grid-template-columns: 1fr;
      }
    }
    @media (max-width: 359px) {
      .tanzaku-row {
        grid-template-columns: 1fr;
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

  pointer(phase: WalletPointerPhase, walletId: string, event: PointerEvent): void {
    this.action.emit({ type: 'pointer', phase, walletId, event });
  }
}

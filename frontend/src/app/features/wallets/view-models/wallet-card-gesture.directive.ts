import { Directive, ElementRef, inject, input, output } from '@angular/core';
import { WalletPointerPhase, WalletsListIntent } from './wallets-list.view-model';

/**
 * Attribute that marks a wallet card of slot `wallets.list` for the owner's hit test (drop target lookup by
 * `elementFromPoint`, issue #128). Theme-neutral on purpose: the owner never relies on a renderer's own classes.
 */
export const WALLET_CARD_ATTRIBUTE = 'data-wallet-card';

/**
 * The one gesture → intent contract of a wallet card (slot `wallets.list`, UC-16 drag-to-transfer, #65 context menu),
 * shared by the default renderer and every theme renderer — a renderer puts it on the card element and forwards the
 * intents as its `action`:
 *
 * ```html
 * <li class="…" [lwWalletCard]="wallet.id" (lwWalletCardIntent)="action.emit($event)">…</li>
 * ```
 *
 * It sets `data-wallet-id` and `data-wallet-card` on the card and forwards, as raw events (the owner decides what they
 * mean): `pointerdown/move/up/cancel` → `pointer`; `lostpointercapture` of the card itself → `pointer` `cancel` (the
 * capture a drag took on the card was lost without a `pointerup`; the loss of a child's capture — the implicit capture
 * of a touch pointer by the link under the finger, moved to the card when the drag starts — bubbles here and is not
 * a cancel); `touchmove` → `touch-move`; `contextmenu` → `context-menu`. It also stops the
 * browser's native drag of the card's link or image (`dragstart`): a native drag would take over the pointer
 * (`pointercancel`) and drag a URL instead of the card. Nothing else is prevented here — scrolling, taps and the
 * context menu stay with the owner.
 */
@Directive({
  selector: '[lwWalletCard]',
  standalone: true,
  host: {
    '[attr.data-wallet-id]': 'walletId()',
    '[attr.data-wallet-card]': '""',
    '(pointerdown)': 'pointer("down", $event)',
    '(pointermove)': 'pointer("move", $event)',
    '(pointerup)': 'pointer("up", $event)',
    '(pointercancel)': 'pointer("cancel", $event)',
    '(lostpointercapture)': 'lostCapture($event)',
    '(touchmove)': 'touchMove($event)',
    '(contextmenu)': 'contextMenu($event)',
    '(dragstart)': '$event.preventDefault()',
  },
})
export class WalletCardGestureDirective {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  /** Id of the wallet of this card. */
  readonly walletId = input.required<string>({ alias: 'lwWalletCard' });
  readonly intent = output<WalletsListIntent>({ alias: 'lwWalletCardIntent' });

  protected pointer(phase: WalletPointerPhase, event: PointerEvent): void {
    this.intent.emit({ type: 'pointer', phase, walletId: this.walletId(), event });
  }

  protected lostCapture(event: PointerEvent): void {
    if (event.target === this.host.nativeElement) {
      this.pointer('cancel', event);
    }
  }

  protected touchMove(event: TouchEvent): void {
    this.intent.emit({ type: 'touch-move', event });
  }

  protected contextMenu(event: MouseEvent): void {
    this.intent.emit({ type: 'context-menu', walletId: this.walletId(), event });
  }
}

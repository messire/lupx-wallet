import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { RendererLoader } from '../core/theme/theme-definition';
import { WalletsListComponent } from '../features/wallets/components/wallets-list/wallets-list.component';
import {
  WALLET_CARD_ATTRIBUTE,
  WalletCardGestureDirective,
} from '../features/wallets/view-models/wallet-card-gesture.directive';
import { WalletsListViewModel } from '../features/wallets/view-models/wallets-list.view-model';
import { THEME_DEFINITIONS } from './index';
import { SLOT_FIXTURES } from './renderer-fixtures.testing';

/**
 * Issue #128 — one gesture → intent contract of the wallet card (UC-16 drag-to-transfer, #65 context menu) in every
 * renderer of slot `wallets.list` (the default one of Indigo Glass and the 7 theme renderers): each card carries the
 * shared `WalletCardGestureDirective` (`data-wallet-id` + the drop-target marker), forwards every pointer phase, the
 * touch move and the context menu of its own wallet, stops only the native drag, and leaves the click of its link
 * alone (a tap opens the wallet).
 */
type Loader = () => Promise<Type<unknown>>;

const renderers: { theme: string; load: Loader }[] = [
  { theme: 'default (indigo-glass)', load: () => Promise.resolve(WalletsListComponent) },
  ...THEME_DEFINITIONS.filter((definition) => 'wallets.list' in definition.renderers).map(
    (definition) => ({
      theme: definition.id,
      load: (definition.renderers as Record<string, RendererLoader>)['wallets.list'] as Loader,
    }),
  ),
];

const pointer = (type: string, pointerType = 'mouse') =>
  new PointerEvent(type, {
    bubbles: true,
    cancelable: true,
    pointerId: 7,
    pointerType,
    button: 0,
    clientX: 5,
    clientY: 5,
  });

describe('wallet card gesture contract of the wallets.list renderers (#128)', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideRouter([])] }));

  it('covers the default renderer and every theme', () => {
    expect(renderers.length).toBe(THEME_DEFINITIONS.length);
  });

  for (const { theme, load } of renderers) {
    it(`${theme}: every card has the shared directive, its wallet id and the drop-target marker`, async () => {
      const vm = SLOT_FIXTURES['wallets.list'][0].vm as WalletsListViewModel;
      const view = TestBed.createComponent(await load());
      view.componentRef.setInput('vm', vm);
      view.detectChanges();
      const directives = view.debugElement.queryAll(By.directive(WalletCardGestureDirective));
      expect(directives.map((debug) => debug.nativeElement.getAttribute('data-wallet-id'))).toEqual(
        vm.wallets.map((wallet) => wallet.id),
      );
      for (const debug of directives) {
        expect((debug.nativeElement as HTMLElement).hasAttribute(WALLET_CARD_ATTRIBUTE)).toBe(true);
      }
      // No second, renderer-owned card element with the same id (the owner's hit test must find exactly the card).
      expect((view.nativeElement as HTMLElement).querySelectorAll('[data-wallet-id]').length).toBe(
        vm.wallets.length,
      );
      view.destroy();
    });

    it(`${theme}: forwards pointer phases, touch move and context menu of the card's wallet; click untouched`, async () => {
      const vm = SLOT_FIXTURES['wallets.list'][0].vm as WalletsListViewModel;
      const view = TestBed.createComponent(await load());
      const actions: { type: string; [key: string]: unknown }[] = [];
      view.componentRef.setInput('vm', vm);
      (
        view.componentInstance as { action: { subscribe(fn: (value: never) => void): void } }
      ).action.subscribe((value) => actions.push(value));
      view.detectChanges();
      const el = view.nativeElement as HTMLElement;

      for (const wallet of vm.wallets) {
        const card = el.querySelector<HTMLElement>(
          `[${WALLET_CARD_ATTRIBUTE}][data-wallet-id="${wallet.id}"]`,
        )!;
        // From inside the card, where a real pointer lands (its name link), as from the card itself.
        const inner = card.querySelector<HTMLElement>('a') ?? card;
        actions.length = 0;
        for (const type of ['pointerdown', 'pointermove', 'pointerup', 'pointercancel']) {
          inner.dispatchEvent(pointer(type));
        }
        expect(
          actions
            .filter((action) => action.type === 'pointer')
            .map((action) => [action['phase'], action['walletId']]),
        ).toEqual([
          ['down', wallet.id],
          ['move', wallet.id],
          ['up', wallet.id],
          ['cancel', wallet.id],
        ]);

        actions.length = 0;
        // A child losing its (implicit, touch) capture is no cancel; the card losing its own capture is.
        inner.dispatchEvent(pointer('lostpointercapture', 'touch'));
        if (inner !== card) {
          expect(actions).toEqual([]);
        }
        card.dispatchEvent(pointer('lostpointercapture', 'touch'));
        expect(actions.at(-1)).toMatchObject({
          type: 'pointer',
          phase: 'cancel',
          walletId: wallet.id,
        });

        actions.length = 0;
        inner.dispatchEvent(new Event('touchmove', { bubbles: true, cancelable: true }));
        inner.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
        expect(actions.map((action) => action.type)).toEqual(['touch-move', 'context-menu']);
        expect(actions[1]['walletId']).toBe(wallet.id);

        const dragStart = new Event('dragstart', { bubbles: true, cancelable: true });
        inner.dispatchEvent(dragStart);
        expect(dragStart.defaultPrevented).toBe(true);

        // The card's own click still opens the wallet (its link navigates to `?wallet=<id>`).
        const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
        (card.querySelector<HTMLAnchorElement>('a[href*="wallet="]') ??
          card.querySelector<HTMLAnchorElement>('a'))!.click();
        expect(navigate).toHaveBeenCalled();
        expect(String(navigate.mock.calls[0][0])).toContain(
          `wallet=${wallet.detailQueryParams['wallet']}`,
        );
        navigate.mockRestore();
      }
      view.destroy();
    });
  }
});
